#!/usr/bin/env bash
# Lets each container's non-root user read ONLY the secret files mounted into it (local production-like stack and the CI
# "compose-smoke" job). Docker Compose bind-mounts `file:` secrets as they are on the host — the long-syntax uid / gid / mode
# are ignored outside Swarm — so a 0600 file owned by whoever generated it is unreadable inside the container: the migrator
# (UID 1654) failed with "Access to the path '/run/secrets/migrator_db_conn' is denied", and api / worker / backup would too.
# Least privilege: every file stays mode 0600 (no group / world bits, never 777, no root needed); one POSIX ACL entry adds
# read for exactly the UID of the container that mounts it. Which container mounts which secret is fixed by
# deploy/compose/docker-compose.prod.yml (checked by DeploymentConfigLintTests); the UIDs come from the Dockerfiles' USER.
# Idempotent. On a non-Linux host (Docker Desktop on Windows / macOS shares files into its VM without the host's owner and
# mode) there is nothing to grant and the script says so; on Linux a missing `setfacl` is an error, never a silent skip.
#   bash deploy/local/grant-secret-access.sh [secrets-dir]      (default: deploy/local/secrets)
set -Eeuo pipefail
S="${1:-$(cd "$(dirname "$0")" && pwd)/secrets}"

APP_UID=1654    # deploy/docker/Dockerfile.backend and Dockerfile.migrator: USER 1654 (the .NET chiseled `app` user)
BACKUP_UID=70   # deploy/docker/Dockerfile.backup: USER 70 (the postgres image's unprivileged `postgres` user)
declare -A READER=(
  [app_db_conn]=$APP_UID [dp_cert.pfx]=$APP_UID [dp_cert_password]=$APP_UID   # api
  [worker_db_conn]=$APP_UID                                                     # worker
  [migrator_db_conn]=$APP_UID                                                   # migrator
  [backup_db_conn]=$BACKUP_UID [backup_upload_credentials]=$BACKUP_UID          # backup
  [backup_public_keys]=$BACKUP_UID [backup_heartbeat_url]=$BACKUP_UID
  [test-recovery-1.agekey]=$BACKUP_UID [test-recovery-2.agekey]=$BACKUP_UID      # local restore drill (run-compose-smoke.sh)
)
# postgres_admin_password needs no entry: the postgres image's entrypoint reads POSTGRES_PASSWORD_FILE as root before it
# drops to the postgres user.

[[ -d "$S" ]] || { echo "no secrets directory at ${S} (run deploy/local/generate-secrets.sh)" >&2; exit 1; }
if [[ "$(uname -s)" != Linux ]]; then
  echo "Not a Linux host: Docker Desktop does not apply host file ownership to bind mounts; no ACLs needed."
  exit 0
fi
command -v setfacl >/dev/null || { echo "setfacl is required (apt-get install acl)" >&2; exit 1; }

for name in "${!READER[@]}"; do
  f="${S}/${name}"
  [[ -f "$f" ]] || { echo "missing secret file ${name}" >&2; exit 1; }
  chmod 0600 "$f"
  setfacl --remove-all "$f"
  setfacl --modify "u:${READER[$name]}:r" "$f"
done
echo "Secret files: 0600 + read for the consuming container's UID only (${#READER[@]} files)."
