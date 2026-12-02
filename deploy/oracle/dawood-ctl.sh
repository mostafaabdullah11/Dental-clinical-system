#!/usr/bin/env bash
# Operations entry point for the Oracle single-VM production stack (deploy/compose/docker-compose.oracle.yml).
# Installed as /usr/local/sbin/dawood-ctl; run with sudo on the server. Never prints a secret.
#
#   dawood-ctl build backend|web|migrator   build <image> natively (linux/arm64) from the CLEAN checkout in $DAWOOD_REPO at HEAD,
#                                           tag dawood/clinic-<image>:sha-<commit> and record it in the env file
#                                           (the previous reference is kept as DAWOOD_<IMAGE>_IMAGE_PREVIOUS for rollback)
#   dawood-ctl migrate                      apply pending EF migrations with clinic_migrator (only when a release adds some)
#   dawood-ctl up                           start / update every service, wait until all are healthy, run the read-only smoke
#   dawood-ctl rollback backend|web         swap <image> back to its _PREVIOUS reference and run `up`
#   dawood-ctl status                       services, health, image references, last backup, TLS expiry
#
# Data safety: the PostgreSQL volume, the Caddy certificate volumes and both networks are `external` in the compose file —
# nothing here creates, recreates or deletes them. `up` recreates only containers whose configuration or image changed.
set -Eeuo pipefail
umask 027

DAWOOD_REPO="${DAWOOD_REPO:-/home/ubuntu/dawood-clinic}"
ENV_FILE="${DAWOOD_ENV_FILE:-/opt/clinic/env/dawood.env}"
COMPOSE_FILE="${DAWOOD_REPO}/deploy/compose/docker-compose.oracle.yml"
LOG_DIR=/opt/clinic/releases

log() { printf '%s dawood-ctl: %s\n' "$(date -u +%H:%M:%SZ)" "$*"; }
die() { log "ABORT: $*"; exit 1; }
dc()  { docker compose -f "${COMPOSE_FILE}" --env-file "${ENV_FILE}" "$@"; }
[[ $EUID -eq 0 ]] || die "run with sudo"
[[ -f "${ENV_FILE}" ]] || die "missing ${ENV_FILE} (copy deploy/oracle/dawood.env.example)"
exec 9>/run/lock/dawood-ctl.lock
flock -n 9 || die "another dawood-ctl run is active"
mkdir -p "${LOG_DIR}"

env_get() { sed -n "s/^$1=//p" "${ENV_FILE}" | tail -n1; }
env_set() { # key value — replace or append, atomically
  local tmp; tmp="$(mktemp "${ENV_FILE}.XXXX")"
  grep -v "^$1=" "${ENV_FILE}" > "${tmp}" || true
  printf '%s=%s\n' "$1" "$2" >> "${tmp}"
  chmod 640 "${tmp}"; mv "${tmp}" "${ENV_FILE}"
}

wait_healthy() {
  local i s all
  for i in $(seq 1 60); do
    all=1
    for s in dawood-postgres dawood-api dawood-worker; do
      [[ "$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{end}}' "$s" 2>/dev/null)" == healthy ]] || all=0
    done
    [[ "$(docker inspect -f '{{.State.Running}}' dawood-web 2>/dev/null)" == true ]] || all=0
    [[ $all -eq 1 ]] && return 0
    sleep 5
  done
  return 1
}

smoke() {
  local i base="https://$(env_get DAWOOD_DOMAIN)"
  # A freshly recreated Caddy needs a few seconds before it serves: wait for /health/live before the smoke (deploy 2026-12-02).
  for i in $(seq 1 30); do
    [[ "$(curl -s -m 5 -o /dev/null -w '%{http_code}' "${base}/health/live")" == 200 ]] && break
    sleep 2
  done
  bash "${DAWOOD_REPO}/deploy/scripts/smoke.sh" "${base}" || return 1
  docker logs --since 10m dawood-worker 2>&1 | grep -q 'Clinic worker started with jobs J1-.*J2-.*J3-.*J4-.*J5-.*J7-' \
    || docker logs dawood-worker 2>&1 | grep -q 'Clinic worker started with jobs J1-.*J2-.*J3-.*J4-.*J5-.*J7-' \
    || { log "worker did not register every recurring job"; return 1; }
}

cmd="${1:-status}"
case "${cmd}" in
  build)
    what="${2:?build backend|web|migrator}"
    [[ "${what}" =~ ^(backend|web|migrator)$ ]] || die "unknown image ${what}"
    cd "${DAWOOD_REPO}"
    [[ -z "$(git status --porcelain --untracked-files=no)" ]] || die "the checkout has local changes — build only committed code"
    sha="$(git rev-parse HEAD)"
    ref="dawood/clinic-${what}:sha-${sha}"
    log "building ${ref} (linux/$(uname -m))"
    DOCKER_BUILDKIT=1 docker build --pull -f "deploy/docker/Dockerfile.${what}" -t "${ref}" \
      --label "org.opencontainers.image.revision=${sha}" . >"${LOG_DIR}/build-${what}-${sha:0:12}.log" 2>&1 \
      || die "build failed — see ${LOG_DIR}/build-${what}-${sha:0:12}.log"
    key="DAWOOD_${what^^}_IMAGE"
    current="$(env_get "${key}")"
    [[ "${current}" != "${ref}" && -n "${current}" ]] && env_set "${key}_PREVIOUS" "${current}"
    env_set "${key}" "${ref}"
    log "built ${ref}; ${key} updated (run: dawood-ctl up)"
    ;;
  migrate)
    dc --profile migrate run --rm migrator || die "migrator failed; the running application was not changed"
    log "migrations applied"
    ;;
  up)
    dc config -q || die "compose configuration invalid"
    dc up -d --remove-orphans postgres api worker web
    wait_healthy || { dc ps; die "services did not become healthy within 5 minutes (rollback: dawood-ctl rollback backend)"; }
    smoke || die "smoke failed (rollback: dawood-ctl rollback backend)"
    printf '%s backend=%s web=%s\n' "$(date -u +%FT%TZ)" "$(env_get DAWOOD_BACKEND_IMAGE)" "$(env_get DAWOOD_WEB_IMAGE)" >> "${LOG_DIR}/releases.log"
    log "all services healthy, smoke PASS"
    ;;
  rollback)
    what="${2:?rollback backend|web}"; key="DAWOOD_${what^^}_IMAGE"
    prev="$(env_get "${key}_PREVIOUS")"; [[ -n "${prev}" ]] || die "no ${key}_PREVIOUS recorded"
    cur="$(env_get "${key}")"; env_set "${key}" "${prev}"; env_set "${key}_PREVIOUS" "${cur}"
    log "${key} -> ${prev}"; exec "$0" up
    ;;
  status)
    docker ps -a --filter name=dawood- --format 'table {{.Names}}\t{{.Status}}\t{{.Image}}'
    grep -E '^DAWOOD_[A-Z]+_IMAGE=' "${ENV_FILE}" || true
    last="$(ls -1t /opt/clinic/backup-local/*.integrity.txt 2>/dev/null | head -n1 || true)"
    if [[ -n "${last}" ]]; then
      age_h=$(( ( $(date +%s) - $(stat -c %Y "${last}") ) / 3600 ))
      log "last local backup: $(basename "${last}") (${age_h} h ago)"; [[ ${age_h} -le 26 ]] || log "WARNING: last backup older than 26 h"
    else log "WARNING: no local backup found"; fi
    systemctl is-failed --quiet dawood-oracle-backup.service && log "WARNING: last backup run FAILED (journalctl -u dawood-oracle-backup)"
    systemctl list-timers dawood-oracle-backup.timer --no-pager | sed -n 2p
    exp="$(echo | timeout 10 openssl s_client -connect 127.0.0.1:443 -servername "$(env_get DAWOOD_DOMAIN)" 2>/dev/null | openssl x509 -noout -enddate 2>/dev/null || true)"
    log "TLS certificate ${exp:-not readable}"
    ;;
  *) die "unknown command ${cmd}" ;;
esac
