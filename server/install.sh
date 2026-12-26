#!/usr/bin/env bash
# User-owned installation. Does not touch /etc, the system Postgres or firewall.
set -euo pipefail
umask 077
cd "$(dirname "$0")"
root=$(pwd -P)
owner=$(id -un)
[[ $EUID != 0 && $owner =~ ^[a-z_][a-z0-9_-]*$ && $root =~ ^/[A-Za-z0-9_./-]+$ && $root != "$HOME" ]] ||
  { echo "Use a dedicated directory under an ordinary Linux account." >&2; exit 1; }
[[ $(stat -c %u .) = "$EUID" && $(uname -m) = x86_64 ]] || { echo 'Expected an owned x86_64 installation directory.' >&2; exit 1; }
. /etc/os-release
[[ $ID = ubuntu && ( $VERSION_CODENAME = jammy || $VERSION_CODENAME = noble ) ]] ||
  { echo "Bundled runtime supports Ubuntu 22.04/24.04 x86_64." >&2; exit 1; }
systemctl --user show-environment >/dev/null
chmod 700 .
mkdir -p cache data logs run services runtime config
exec 9>run/install.lock
flock -n 9 || { echo "Installation already running."; exit 1; }
for service in pactlock-postgres pactlock-api; do
  old=$(systemctl --user show "$service.service" -p FragmentPath --value)
  [[ -z $old || $(realpath "$old") = "$root/services/$service.service" ]] ||
    { echo "Existing unrelated service $service, aborting."; exit 1; }
done
# Verify all PGDG packages before extracting any executable into this directory.
pgroot="$root/runtime/pg17"
if [[ ! -f $pgroot/.installed ]] || ! cmp -s "$pgroot/.installed" "deploy/$VERSION_CODENAME.packages"; then
  if systemctl --user is-active --quiet pactlock-postgres.service; then
    echo 'Back up and stop the existing database before upgrading Postgres.' >&2
    exit 1
  fi
  while read -r checksum rel; do
    f="cache/$(basename "$rel")"
    if [[ ! -s "$f" ]]; then
      curl -fsSL --retry 3 "https://apt.postgresql.org/pub/repos/apt/$rel" -o "$f.part"
      mv "$f.part" "$f"
    fi
    printf '%s  %s\n' "$checksum" "$f" | sha256sum -c -
  done < "deploy/$VERSION_CODENAME.packages"
  while read -r _ rel; do
    dpkg-deb -x "cache/$(basename "$rel")" "$pgroot"
  done < "deploy/$VERSION_CODENAME.packages"
  cp "deploy/$VERSION_CODENAME.packages" "$pgroot/.installed"
fi
export PIP_DISABLE_PIP_VERSION_CHECK=1
if [[ ! -x .venv/bin/python ]]; then /usr/bin/python3 -m venv .venv; fi
args=()
if [[ -d cache/wheelhouse ]]; then args=(--no-index --find-links="$root/cache/wheelhouse"); fi
.venv/bin/python -m pip install --no-cache-dir --only-binary=:all: --no-deps --require-hashes \
  "${args[@]}" -r requirements.txt > logs/install.log
.venv/bin/python -m pip check
.venv/bin/python -c 'import fastapi, uvicorn, psycopg, websockets, cryptography, pactlock.main'
export LD_LIBRARY_PATH="$pgroot/usr/lib/x86_64-linux-gnu"
bin="$pgroot/usr/lib/postgresql/17/bin"
pgdata="$root/data/postgres"
"$bin/postgres" --version
if [[ ! -e data/postgres/PG_VERSION ]]; then
  "$bin/initdb" -D "$pgdata" --no-locale --encoding=UTF8 --auth-local=peer --auth-host=reject > logs/initdb.log
  printf "local pactlock pactlock_api peer map=pactlock\nlocal all %s peer\nlocal all all reject\n" "$owner" > "$pgdata/pg_hba.conf"
  printf "pactlock %s pactlock_api\n" "$owner" > "$pgdata/pg_ident.conf"
  cat >> "$pgdata/postgresql.conf" <<PG
listen_addresses = ''
unix_socket_directories = '$root/run'
unix_socket_permissions = 0700
shared_buffers = '32MB'
max_connections = 30
max_wal_size = '256MB'
jit = off
logging_collector = on
log_directory = '$root/logs'
log_filename = 'postgres-%a.log'
log_truncate_on_rotation = on
log_rotation_age = 1440
log_min_error_statement = panic
log_parameter_max_length_on_error = 0
PG
fi
[[ $(cat data/postgres/PG_VERSION) = 17 ]] || { echo "Wrong data version. Kept original cluster."; exit 1; }
if [[ ! -f config/api.env ]]; then
  printf 'PACT_CLOUDFLARED=0\n' > config/api.env
fi
cat > services/pactlock-postgres.service <<UNIT
[Unit]
Description=PactLock private PostgreSQL
[Service]
Type=simple
UMask=0077
Environment=LD_LIBRARY_PATH=$LD_LIBRARY_PATH
WorkingDirectory=$root
ExecStart=$bin/postgres -D $pgdata
StandardOutput=append:$root/logs/postgres-start.log
StandardError=inherit
Restart=on-failure
RestartSec=5
KillSignal=SIGINT
KillMode=mixed
TimeoutStopSec=90
NoNewPrivileges=true
[Install]
WantedBy=default.target
UNIT
cat > services/pactlock-api.service <<UNIT
[Unit]
Description=PactLock encrypted mailbox
After=pactlock-postgres.service
Wants=pactlock-postgres.service
[Service]
Type=simple
UMask=0077
WorkingDirectory=$root
EnvironmentFile=$root/config/api.env
Environment="PACT_DATABASE_URL=host=$root/run dbname=pactlock user=pactlock_api"
Environment=PYTHONDONTWRITEBYTECODE=1
ExecStart=$root/.venv/bin/python -m uvicorn pactlock.main:app --host 127.0.0.1 --port 18761 --no-proxy-headers --no-access-log --workers 1 --ws-max-size 1024 --ws-ping-interval 20 --ws-ping-timeout 20 --limit-concurrency 256
StandardOutput=append:$root/logs/api.log
StandardError=inherit
Restart=on-failure
RestartSec=5
NoNewPrivileges=true
[Install]
WantedBy=default.target
UNIT
for service in pactlock-postgres pactlock-api; do
  systemctl --user link "$root/services/$service.service"
done
systemctl --user daemon-reload
systemctl --user enable pactlock-postgres.service pactlock-api.service
systemctl --user start pactlock-postgres.service
for _ in {1..30}; do
  if "$bin/pg_isready" -q -h "$root/run" -d postgres; then break; fi
  sleep 1
done
"$bin/psql" -X -v ON_ERROR_STOP=1 -h "$root/run" -d postgres <<'SQL'
SELECT 'CREATE ROLE pactlock_api LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE' WHERE NOT EXISTS
(SELECT 1 FROM pg_roles WHERE rolname='pactlock_api') \gexec
SELECT 'CREATE DATABASE pactlock OWNER pactlock_api' WHERE NOT EXISTS
(SELECT 1 FROM pg_database WHERE datname='pactlock') \gexec
SQL
systemctl --user restart pactlock-api.service
for _ in {1..30}; do
  if curl --noproxy '*' -fs --max-time 3 http://127.0.0.1:18761/healthz | grep -q '"protocol":2'; then
    echo 'PactLock is ready at http://127.0.0.1:18761 (local only).'
    if [[ $(loginctl show-user "$owner" -p Linger --value) != yes ]]; then
      echo 'Ask an administrator to enable user lingering if this service must outlive SSH sessions.'
    fi
    exit 0
  fi
  sleep 1
done
echo 'Startup failed. Inspect logs/api.log and logs/postgres-start.log.' >&2
exit 1
