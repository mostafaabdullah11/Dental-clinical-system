using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using Xunit;

namespace Clinic.IntegrationTests.Platform;

/// <summary>
/// F5.13 / F5.14 / F5.16, DEPLOYMENT_ARCHITECTURE.md §2.2 "Compose lint" and §2.10 #9: the production compose file keeps the
/// frozen secret separation and container hardening; only `web` publishes ports; Dockerfiles pin base images by digest and run
/// non-root; the Caddyfile hides readiness / Swagger, sets the security headers and logs no query strings or headers.
/// </summary>
public sealed partial class DeploymentConfigLintTests
{
    private static readonly string Root = MigrationSafetyTests.RepositoryRoot();

    private static YamlMappingNode Compose(string file)
    {
        using var reader = new StreamReader(Path.Combine(Root, "deploy", "compose", file));
        var stream = new YamlStream();
        stream.Load(new MergingParser(new Parser(reader)));
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    private static YamlMappingNode Services(YamlMappingNode compose) => (YamlMappingNode)compose["services"];

    private static HashSet<string> List(YamlMappingNode service, string key) =>
        service.Children.TryGetValue(key, out var node) && node is YamlSequenceNode seq
            ? seq.Children.Select(c => c.ToString()).ToHashSet(StringComparer.Ordinal) : [];

    [Fact]
    public void Production_compose_keeps_secret_separation_and_hardening()
    {
        var services = Services(Compose("docker-compose.prod.yml"));
        var expected = new Dictionary<string, string[]>
        {
            ["web"] = [],
            ["api"] = ["app_db_conn", "dp_cert", "dp_cert_password"],
            ["worker"] = ["worker_db_conn"],
            ["migrator"] = ["migrator_db_conn"],
            ["backup"] = ["backup_db_conn", "backup_upload_credentials", "backup_public_keys", "backup_heartbeat_url"],
        };
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), services.Children.Keys.Select(k => k.ToString()).Order(StringComparer.Ordinal));

        foreach (var (name, secrets) in expected)
        {
            var service = (YamlMappingNode)services[name];
            Assert.Equal(secrets.Order(StringComparer.Ordinal), List(service, "secrets").Order(StringComparer.Ordinal));
            Assert.Equal("true", service["read_only"].ToString());
            Assert.Contains("no-new-privileges:true", List(service, "security_opt"));
            Assert.Equal(["ALL"], List(service, "cap_drop"));
            Assert.False(service.Children.ContainsKey("privileged"), name);
            Assert.DoesNotContain(List(service, "volumes"), v => v.Contains("docker.sock", StringComparison.Ordinal));
            Assert.Matches(@"^\$\{CLINIC_[A-Z]+_IMAGE:\?", service["image"].ToString()); // digests come from deploy.sh
            Assert.Equal(name == "web" ? ["NET_BIND_SERVICE"] : [], List(service, "cap_add"));
            Assert.Equal(name == "web", service.Children.ContainsKey("ports"));
            Assert.Equal(name is "migrator" or "backup", service.Children.ContainsKey("profiles"));
            if (service.Children.TryGetValue("environment", out var env))
            {
                foreach (var pair in ((YamlMappingNode)env).Children)
                {
                    Assert.DoesNotMatch("(?i)password=|secret=|BEGIN (RSA|PRIVATE)|AGE-SECRET-KEY", pair.Value.ToString());
                }
            }
        }

        Assert.Equal(["443:443", "443:443/udp", "80:80"], List((YamlMappingNode)services["web"], "ports").Order(StringComparer.Ordinal));
        foreach (var name in new[] { "api", "worker" })
        {
            var test = ((YamlSequenceNode)((YamlMappingNode)((YamlMappingNode)services[name])["healthcheck"])["test"]).Children.Select(c => c.ToString());
            Assert.Contains("--healthcheck", test);
        }
    }

    // An optional --platform=$BUILDPLATFORM (build stages run natively; the images are multi-arch) precedes the pinned image.
    [GeneratedRegex(@"^FROM\s+(?:--platform=\S+\s+)?(\S+)", RegexOptions.Multiline)]
    private static partial Regex From();

    [Fact]
    public void Dockerfiles_pin_digests_run_non_root_and_carry_no_secret()
    {
        var files = Directory.GetFiles(Path.Combine(Root, "deploy", "docker"), "Dockerfile.*");
        Assert.Equal(4, files.Length);
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Assert.All(From().Matches(text), m => Assert.Matches(@"@sha256:[0-9a-f]{64}$", m.Groups[1].Value));
            var finalStage = text[text.LastIndexOf("\nFROM ", StringComparison.Ordinal)..];
            var user = Regex.Matches(finalStage, @"^USER\s+(\S+)", RegexOptions.Multiline).Last().Groups[1].Value;
            Assert.DoesNotMatch("^(0|root)$", user);
            Assert.DoesNotMatch(@"(?im)^(ARG|ENV)\s+\S*(PASSWORD|SECRET|TOKEN|PRIVATE)\S*\s*=", text);
            Assert.DoesNotMatch(@"(?im)^COPY\s+.*(secrets|\.env|\.pfx|\.key)\b", text);
        }

        var ignore = File.ReadAllText(Path.Combine(Root, ".dockerignore"));
        foreach (var entry in new[] { "**/bin", "**/obj", "**/node_modules", ".env", "deploy/local/secrets", ".git" })
        {
            Assert.Contains(entry, ignore);
        }
    }

    [Fact] // production 2026-11-30: the plain chiseled runtime has no ICU / tzdata → FindSystemTimeZoneById("Africa/Cairo") threw
    public void Backend_runtime_image_ships_icu_and_tzdata()
    {
        var text = File.ReadAllText(Path.Combine(Root, "deploy", "docker", "Dockerfile.backend"));
        var finalFrom = From().Matches(text).Last().Groups[1].Value;
        Assert.StartsWith("mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra@sha256:", finalFrom);
        Assert.DoesNotMatch(@"(?im)^ENV\s.*GLOBALIZATION_INVARIANT\s*=\s*(1|true)", text);
    }

    [Fact] // §2.8: actions pinned by commit SHA, least-privilege token, no secrets reachable from pull requests
    public void Workflows_pin_actions_by_sha_and_use_least_privilege()
    {
        var files = Directory.GetFiles(Path.Combine(Root, ".github", "workflows"), "*.yml");
        Assert.Equal(["ci.yml", "deploy-production.yml", "nightly.yml", "release.yml"], files.Select(Path.GetFileName).Order(StringComparer.Ordinal));
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            using (var reader = new StringReader(text))
            {
                var stream = new YamlStream();
                stream.Load(reader);
                var root = (YamlMappingNode)stream.Documents[0].RootNode;
                Assert.True(root.Children.ContainsKey("permissions"), $"{Path.GetFileName(file)} lacks top-level permissions");
            }

            Assert.DoesNotContain("pull_request_target", text);
            foreach (Match use in Regex.Matches(text, @"uses:\s*([^\s#]+)"))
            {
                var action = use.Groups[1].Value;
                Assert.True(action.StartsWith("./", StringComparison.Ordinal) || Regex.IsMatch(action, @"@[0-9a-f]{40}$"), $"{Path.GetFileName(file)}: {action}");
            }

            Assert.DoesNotMatch(@"docker run [^\n]*(zaproxy|trivy)[^@\n]*:[a-z]+\s", text); // container images used by workflows are digest-pinned
        }

        var ci = File.ReadAllText(Path.Combine(Root, ".github", "workflows", "ci.yml"));
        Assert.DoesNotContain("secrets.", ci); // the PR pipeline never touches a secret (forks get none)
        var production = File.ReadAllText(Path.Combine(Root, ".github", "workflows", "deploy-production.yml"));
        Assert.Contains("environment: production", production);
        Assert.Contains("group: deploy-production", production);
        Assert.DoesNotContain("build-push-action", production); // production never rebuilds
    }

    [Fact] // nightly #29: Caddy publishes SHA-512 checksums; `sha256sum -c` found "no properly formatted checksum lines"
    public void Nightly_caddy_download_is_pinned_and_verified_with_sha512()
    {
        var nightly = File.ReadAllText(Path.Combine(Root, ".github", "workflows", "nightly.yml")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = nightly.IndexOf("- name: Caddy (", StringComparison.Ordinal);
        Assert.True(start >= 0, "the nightly E2E job downloads Caddy");
        var end = nightly.IndexOf("\n      - name:", start + 1, StringComparison.Ordinal);
        var step = nightly[start..end];

        Assert.Matches(@"CADDY_VERSION: ""2\.10\.2""", step); // the pinned release
        Assert.Matches(@"CADDY_LINUX_AMD64_SHA512: ""[0-9a-f]{128}""", step); // the pinned digest, 512 bits
        Assert.Contains("set -Eeuo pipefail", step);
        Assert.Contains("sha512sum --check --strict -", step);
        Assert.Contains(@"[[ ""${published}"" == ""${CADDY_LINUX_AMD64_SHA512}"" ]]", step); // and equal to the release's own line
        Assert.DoesNotContain("sha256sum", step);
        Assert.DoesNotContain("|| true", step);
        Assert.DoesNotContain("continue-on-error", step);
    }

    [Fact] // nightly #29: "Access to the path '/run/secrets/migrator_db_conn' is denied" — Compose bind-mounts file secrets as-is
    public void Local_secret_files_are_readable_by_exactly_the_container_that_mounts_them()
    {
        // Service → image user, from the local build (which Dockerfile) and that Dockerfile's final USER.
        var local = Services(Compose("docker-compose.local.yml"));
        int UserOf(string service)
        {
            var dockerfile = ((YamlMappingNode)((YamlMappingNode)local[service])["build"])["dockerfile"].ToString();
            var text = File.ReadAllText(Path.Combine(Root, dockerfile));
            return int.Parse(Regex.Matches(text[text.LastIndexOf("\nFROM ", StringComparison.Ordinal)..], @"^USER\s+(\d+)", RegexOptions.Multiline).Last().Groups[1].Value);
        }

        // Secret → file name and → the one service that mounts it (the frozen separation above).
        var prod = Compose("docker-compose.prod.yml");
        var files = ((YamlMappingNode)prod["secrets"]).Children.ToDictionary(
            p => p.Key.ToString(), p => Path.GetFileName(((YamlMappingNode)p.Value)["file"].ToString()), StringComparer.Ordinal);
        var expected = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (service, node) in Services(prod).Children)
        {
            foreach (var secret in List((YamlMappingNode)node, "secrets"))
            {
                expected.Add(files[secret], UserOf(service.ToString())); // Add: a secret mounted by two services fails here
            }
        }

        var grant = File.ReadAllText(Path.Combine(Root, "deploy", "local", "grant-secret-access.sh"));
        var uids = Regex.Matches(grant, @"^([A-Z_]+_UID)=(\d+)", RegexOptions.Multiline).ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value));
        var granted = Regex.Matches(grant, @"\[([^\]]+)\]=\$([A-Z_]+_UID)").ToDictionary(m => m.Groups[1].Value, m => uids[m.Groups[2].Value]);
        foreach (var (file, uid) in expected)
        {
            Assert.True(granted.TryGetValue(file, out var actual) && actual == uid, $"{file} must be readable by UID {uid}");
        }

        // The only extra grants: the restore drill's test recovery keys, read by the backup image's user.
        Assert.Equal(["test-recovery-1.agekey", "test-recovery-2.agekey"], granted.Keys.Except(expected.Keys).Order(StringComparer.Ordinal));
        Assert.All(granted.Where(g => g.Key.StartsWith("test-recovery-", StringComparison.Ordinal)), g => Assert.Equal(UserOf("backup"), g.Value));

        // Least privilege: owner-only mode plus one named-user ACL; nothing in deploy/local loosens permissions.
        Assert.Contains("chmod 0600", grant);
        Assert.Contains(@"setfacl --modify ""u:${READER[$name]}:r""", grant);
        foreach (var script in Directory.GetFiles(Path.Combine(Root, "deploy", "local"), "*.sh"))
        {
            Assert.DoesNotMatch(@"chmod\s+(-R\s+)?(0?7[0-7][0-7]|0?[0-7][0-7][4-7]|[augo]*\+r|a\+|o\+)", File.ReadAllText(script));
        }

        Assert.Contains("grant-secret-access.sh", File.ReadAllText(Path.Combine(Root, "deploy", "local", "generate-secrets.sh")));
        Assert.Contains("grant-secret-access.sh", File.ReadAllText(Path.Combine(Root, "deploy", "local", "run-compose-smoke.sh")));
        Assert.Contains("install -yq age acl", File.ReadAllText(Path.Combine(Root, ".github", "workflows", "nightly.yml")));
    }

    [Fact] // found behind nightly #29's migrator failure by a local run of the full compose smoke
    public void Compose_smoke_and_backup_image_avoid_the_latent_failures()
    {
        var smoke = File.ReadAllText(Path.Combine(Root, "deploy", "local", "run-compose-smoke.sh"));
        // `… | grep -q` under `set -o pipefail`: grep exits at its match, the writer dies of SIGPIPE (141) and the smoke stops silently.
        Assert.DoesNotMatch(@"\|\s*grep\s+-[a-zA-Z]*q", smoke);
        // Plain HTTP is published on the local stack's own port, not on the HTTPS port smoke.sh would derive.
        var web = (YamlMappingNode)Services(Compose("docker-compose.local.yml"))["web"];
        Assert.Contains("127.0.0.1:8080:80", List(web, "ports"));
        Assert.Contains("SMOKE_HTTP_BASE=http://localhost:8080 bash deploy/scripts/smoke.sh https://localhost:8443", smoke);

        var backup = File.ReadAllText(Path.Combine(Root, "deploy", "docker", "Dockerfile.backup"));
        // BuildKit gives implicitly created parents of `COPY --chmod` the same mode (0444 = untraversable): create them first.
        var sqlDir = backup.IndexOf("install -d -o root -g root -m 0755 /opt/clinic-backup/sql", StringComparison.Ordinal);
        Assert.True(sqlDir >= 0 && sqlDir < backup.IndexOf("COPY --chmod=0444", StringComparison.Ordinal), "the SQL directory exists before the COPY");
        // The backup_state volume takes its mount point's owner on creation: it must belong to the backup image's user.
        var service = (YamlMappingNode)Services(Compose("docker-compose.prod.yml"))["backup"];
        Assert.Contains("backup_state:/var/lib/clinic-backup", List(service, "volumes"));
        Assert.Contains("install -d -o 70 -g 70 -m 0700 /var/lib/clinic-backup", backup);
        Assert.Matches(@"(?m)^USER 70\s*$", backup);
    }

    [Fact]
    public void Caddyfile_hides_internal_routes_sets_headers_and_scrubs_access_logs()
    {
        var caddy = File.ReadAllText(Path.Combine(Root, "deploy", "caddy", "Caddyfile"));
        Assert.Matches(@"@internal path /health/ready", caddy);
        Assert.Contains("respond @internal 404", caddy);
        Assert.Matches(@"@hidden path [^\n]*/openapi[^\n]*/swagger[^\n]*/hangfire", caddy);
        Assert.Contains("handle /api/*", caddy);
        Assert.Contains("handle /health/live", caddy);
        Assert.Contains("try_files {path} /index.html", caddy);
        Assert.Contains("max_size 1MB", caddy);
        foreach (var header in new[] { "Strict-Transport-Security", "X-Content-Type-Options \"nosniff\"", "Referrer-Policy \"no-referrer\"",
                     "Permissions-Policy", "frame-ancestors 'none'", "script-src 'self'", "object-src 'none'" })
        {
            Assert.Contains(header, caddy);
        }

        Assert.Contains("header @notAssets Cache-Control \"no-store\"", caddy);
        Assert.Contains("immutable", caddy);
        Assert.Contains("request>headers delete", caddy);
        Assert.Contains("request>uri regexp", caddy);
        Assert.Contains(@"\?.*$", caddy);
    }
}
