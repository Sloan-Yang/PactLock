#!/usr/bin/env bash
# The DMG does not include a database. This is an isolated server for testing only.
set -euo pipefail
for dir in /opt/homebrew/opt/postgresql@{17,18,16}/bin /usr/local/opt/postgresql@{17,18,16}/bin; do
  if [[ -x $dir/initdb && -x $dir/pg_ctl ]]; then
    echo "PACT_PGBIN=$dir" >> "${GITHUB_ENV:?}"
    exit 0
  fi
done
# Avoid building Homebrew's full ICU and OpenSSL dependency trees on clean runners.
version=17.12
sha=9cf136a703d8ee2f83465c43be4e9e8e7930c82b0bfba13be7e2537be769ac55
prefix="${RUNNER_TEMP:?}/pact-test-postgres-$version"
if [[ ! -x "$prefix/bin/initdb" || ! -x "$prefix/bin/pg_ctl" ]]; then
  work=$(mktemp -d "$RUNNER_TEMP/pgbuild.XXXXXXXX")
  trap 'rm -rf "$work"' EXIT
  cd "$work"
  archive="postgresql-$version.tar.bz2"
  curl -fsSL --retry 3 "https://ftp.postgresql.org/pub/source/v$version/$archive" -o "$archive"
  printf '%s  %s\n' "$sha" "$archive" | shasum -a 256 -c -
  tar xjf "$archive"
  cd "postgresql-$version"
  CFLAGS='-O0 -g0' ./configure --quiet --prefix="$prefix" --without-icu --without-readline --without-zlib
  make -s -j"$(sysctl -n hw.ncpu)"
  make -s install
fi
"$prefix/bin/postgres" --version
echo "PACT_PGBIN=$prefix/bin" >> "${GITHUB_ENV:?}"
