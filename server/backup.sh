#!/usr/bin/env bash
# A database backup contains device identifiers and encrypted messages. Keep it private.
set -euo pipefail
umask 077
cd "$(dirname "$0")"
root=$(pwd -P)
pg="$root/runtime/pg17/usr/lib"
export LD_LIBRARY_PATH="$pg/x86_64-linux-gnu"
bin="$pg/postgresql/17/bin"
mkdir -p backups
file="backups/pactlock-$(date -u +%Y%m%dT%H%M%SZ)-$$.dump"
trap 'rm -f -- "$file.part"' EXIT
"$bin/pg_dump" -h "$root/run" --format=custom --no-acl --no-owner -f "$file.part" pactlock
"$bin/pg_restore" --list "$file.part" >/dev/null
mv "$file.part" "$file"
echo "Verified backup $root/$file"
