#!/usr/bin/env bash
# Nightly encrypted off-site backup for the Oracle single-VM production (installed as /usr/local/sbin/dawood-oracle-backup,
# started by dawood-oracle-backup.timer at 23:00 UTC). Logical pg_dump + integrity checks (clinic-backup image) → age with the
# two recovery recipients → Oracle Object Storage (instance principal) → download-and-compare. Also the Data Protection
# certificate + password, age-encrypted. RPO = 24 h: this is NOT point-in-time recovery (docs/ORACLE_PRODUCTION.md).
# Status: /var/lib/dawood/backup-last-success (UTC stamp) and /var/lib/dawood/backup-FAILED (present after a failed run, removed
# by the next success); systemd OnFailure= logs at priority err. Optional push alert: a heartbeat URL (e.g. a free
# healthchecks.io check) in /opt/clinic/secrets/backup_heartbeat_url — pinged on success, "<url>/fail" on failure.
set -Eeuo pipefail
umask 077
exec 9>/run/lock/dawood-oracle-backup.lock
flock -n 9 || { echo 'Another backup is already running'; exit 1; }

STATE=/var/lib/dawood
HEARTBEAT_FILE=/opt/clinic/secrets/backup_heartbeat_url
mkdir -p "$STATE"
heartbeat() { # $1 = "" (success) or "/fail"
  [[ -s "$HEARTBEAT_FILE" ]] || return 0
  curl -fsS -m 15 --retry 3 -o /dev/null "$(tr -d '\r\n' < "$HEARTBEAT_FILE")$1" || echo 'heartbeat ping failed'
}

OCI=/home/ubuntu/bin/oci
IMAGE=ghcr.io/mostafaabdullah11/clinic-backup:sha-9d558ba9294358ab0ab47deb340c315c31e10d59
BUCKET=dawood-clinic-backups
NAMESPACE=axa45hfexind
REGION=me-jeddah-1
OUT=/opt/clinic/backup-local
RECEIPTS=/opt/clinic/secrets/backup_public_keys
mkdir -p "$OUT"
marker=$(mktemp)
work=$(mktemp -d)
finish() {
  local rc=$?
  rm -f "$marker"; rm -rf "$work"
  if [[ $rc -ne 0 ]]; then date -u +%FT%TZ > "$STATE/backup-FAILED"; heartbeat /fail; echo "BACKUP FAILED (exit $rc)"; fi
}
trap finish EXIT

upload_verify() {
  local file="$1" key="$2" dest
  dest="$work/$(basename "$file").downloaded"
  "$OCI" os object put --auth instance_principal --region "$REGION" \
    --namespace "$NAMESPACE" --bucket-name "$BUCKET" \
    --name "$key" --file "$file" --no-multipart >/dev/null
  "$OCI" os object get --auth instance_principal --region "$REGION" \
    --namespace "$NAMESPACE" --bucket-name "$BUCKET" \
    --name "$key" --file "$dest" >/dev/null
  cmp -s "$file" "$dest" || { echo "OFFSITE VERIFY FAILED: $key"; return 1; }
  echo "Verified offsite: $key"
}

# Production DB is accessed READ-ONLY by clinic_backup; no app containers are changed.
docker run --rm --name dawood-nightly-backup \
  --network dawood-db-net --user 70:70 --read-only \
  --cap-drop ALL --security-opt no-new-privileges \
  --tmpfs /tmp:rw,nosuid,nodev,size=2g,mode=1777 \
  --mount type=bind,src=/opt/clinic/secrets/backup_db_conn,dst=/run/secrets/backup_db_conn,readonly \
  --mount type=bind,src=/opt/clinic/secrets/backup_public_keys,dst=/run/secrets/backup_public_keys,readonly \
  --mount type=bind,src="$OUT",dst=/tmp/clinic-backup-out \
  --mount type=volume,src=dawood-backup-state,dst=/var/lib/clinic-backup \
  -e BACKUP_DB_CONN_FILE=/run/secrets/backup_db_conn \
  -e BACKUP_RECIPIENTS_FILE=/run/secrets/backup_public_keys \
  "$IMAGE"

integrity=$(find "$OUT" -maxdepth 1 -type f -name 'clinic-*.integrity.txt' -newer "$marker" -print -quit)
[[ -n "$integrity" ]] || { echo 'Could not identify this run backup'; exit 1; }
base="${integrity%.integrity.txt}"
for ext in dump.age manifest.tsv.age integrity.txt; do
  f="${base}.${ext}"
  [[ -s "$f" ]] || { echo "Missing backup artifact: ${ext}"; exit 1; }
  upload_verify "$f" "backups/$(basename "$f")"
done

# Preserve the application data-protection certificate and its password encrypted off-server.
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
for secret in dp_cert.pfx dp_cert_password; do
  out="$work/${stamp}-${secret}.age"
  age -R "$RECEIPTS" -o "$out" "/opt/clinic/secrets/${secret}"
  upload_verify "$out" "recovery/$(basename "$out")"
done

echo 'AUTOMATIC BACKUP + CERTIFICATE OFFSITE: OK'
date -u +%FT%TZ > "$STATE/backup-last-success"
rm -f "$STATE/backup-FAILED"
heartbeat ""
