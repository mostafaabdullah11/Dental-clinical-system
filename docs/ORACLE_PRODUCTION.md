# Oracle Cloud production — runbook (single VM, Always Free)

Implementation-phase operations document (not part of the frozen baseline). It describes the deployment that actually serves the
clinic since 2026-11-30 and its honest limits. The frozen `DEPLOYMENT_ARCHITECTURE.md` (managed PostgreSQL + PITR, GHCR digests via
`deploy.sh`) remains the target design; this VM is the Owner's chosen interim hosting.

## Topology

| Item | Value |
|---|---|
| Server | Oracle Ampere A1 (linux/arm64), 2 OCPU / 12 GB, Ubuntu 24.04, region me-jeddah-1, `ubuntu@158.101.232.116` |
| URL | `https://158-101-232-116.sslip.io/` (Caddy, Let's Encrypt, certificate in volume `dawood-caddy-https-data`) |
| Compose file | `deploy/compose/docker-compose.oracle.yml` (project `dawood`), checkout in `/home/ubuntu/dawood-clinic` |
| Settings | `/opt/clinic/env/dawood.env` (non-secret: domain, ACME e-mail, image references) — template `deploy/oracle/dawood.env.example` |
| Secrets | `/opt/clinic/secrets/*` root-owned, ACL read for the one container UID that mounts each; never in git, images or env |
| Containers | `dawood-postgres` (PostgreSQL 18, volume `dawood-postgres-data`, network `dawood-db-net` = internal, no ports), `dawood-api`, `dawood-worker`, `dawood-web` (only published ports: 80, 443 tcp/udp) |
| Restart | `unless-stopped` on all four; health checks on postgres, api, worker; web starts after api is healthy |

The volumes and networks are `external`: Compose never creates or deletes them, so `up`, `down` and image changes keep the data.

## Everyday commands (on the server)

```bash
sudo dawood-ctl status                # containers + health, image references, last backup age, TLS expiry
cd /home/ubuntu/dawood-clinic && git pull --ff-only     # (or fetch a bundle) — a clean checkout of the release commit
sudo dawood-ctl build backend         # native arm64 build of HEAD → dawood/clinic-backend:sha-<commit>, previous kept for rollback
sudo dawood-ctl migrate               # only when the release adds EF migrations (runs as clinic_migrator)
sudo dawood-ctl up                    # recreate changed containers, wait for health, read-only smoke (deploy/scripts/smoke.sh)
sudo dawood-ctl rollback backend      # previous backend image + up (the database is never downgraded)
```

`dawood-ctl` is installed from `deploy/oracle/dawood-ctl.sh` (`sudo install -m 750 … /usr/local/sbin/dawood-ctl`).

## Backend runtime image

`deploy/docker/Dockerfile.backend` uses `aspnet:10.0-noble-chiseled-extra` (ICU + tzdata, still shell-less and non-root). The plain
`chiseled` image is globalization-invariant and has no zoneinfo, so `TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo")` threw:
dashboards and the Daily Sheet failed, and worker jobs J1–J3 failed on every run. `DeploymentConfigLintTests.Backend_runtime_image_ships_icu_and_tzdata`
keeps it that way. Once `release.yml` has published a GHCR image for a commit, `DAWOOD_BACKEND_IMAGE` may point to that digest instead
of a local build.

## Backups and recovery — what exists and what does not

- **Nightly** (`dawood-oracle-backup.timer`, 23:00 UTC = 01:00 Cairo): logical `pg_dump` with financial integrity checks
  (`clinic-backup` image), age-encrypted to two recovery recipients, uploaded to Object Storage bucket `dawood-clinic-backups`
  (instance principal), downloaded again and compared byte-for-byte; the Data Protection certificate and its password are uploaded
  age-encrypted as well. Script under version control: `deploy/oracle/dawood-oracle-backup.sh`; units in `deploy/oracle/systemd/`.
- **Failure detection**: a failed run leaves `/var/lib/dawood/backup-FAILED`, triggers `dawood-backup-failed.service` (error-priority
  journal entry) and is reported by `dawood-ctl status` (also when the last backup is older than 26 h). For an e-mail / phone
  alert without paid services, create a free heartbeat check (e.g. healthchecks.io, period 1 day, grace 2 h) and store its ping URL in
  `/opt/clinic/secrets/backup_heartbeat_url` (root 600): the script pings it on success and `<url>/fail` on failure, and the
  service e-mails when a ping is missing. Not configured by default (it is a third-party account the Owner must own).
- **Restore drill**: passed 2026-11-30 (87 manifest items, 11 integrity checks, 40 guard triggers, 245 role grants, ledger delete
  protections). Private recovery keys are NOT on the server (offline copies held by the Owner).
- **Limits (be honest about these)**:
  - **RPO up to 24 hours.** A nightly logical dump is not point-in-time recovery: work entered between the last backup and a disk /
    VM loss is gone. The frozen design's PITR (RPO 5 min) is **not** met. Closing the gap needs WAL archiving (e.g. `wal-g` /
    `pgBackRest` to the same bucket) — a separate, tested change.
  - **RTO is manual**: a new VM, Docker, the secrets, restore of the dump and the certificate (about 1–2 hours by an operator who
    has the recovery keys).
  - Single VM, single availability domain: no high availability. Always Free A1 instances can be reclaimed when idle; the clinic's
    daily use keeps it active, but backups are the safety net.
  - The local copies in `/opt/clinic/backup-local` live on the same disk — they are a convenience, not a backup.

## Network exposure (verified 2026-11-30)

Listening on the host: 22 (sshd), 80 / 443 (Caddy via docker-proxy). PostgreSQL publishes no port and sits on an `internal` network.
The OCI security list should allow 22 only from the Owner's address(es); 80/443 from anywhere. Change SSH rules only from the OCI
console with a working session open, and keep the old rule until the new one is proven.
