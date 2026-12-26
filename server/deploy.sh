#!/usr/bin/env bash
# Usage: bash server/deploy.sh SSH_ALIAS [DESTINATION]
set -euo pipefail
cd "$(dirname "$0")"
host=${1:?Pass a trusted SSH host alias}
client=${PACT_SSH:-ssh}
[[ $host != -* && $host =~ ^[A-Za-z0-9_.@-]+$ ]] || { echo "Invalid SSH alias." >&2; exit 2; }
remote=("$client" -T -o BatchMode=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=15 "$host")
dest=${2:-}
if [[ -z $dest ]]; then
  dest=$("${remote[@]}" 'printf %s "$HOME/Workspace/PactLock"')
fi
[[ $dest =~ ^/home/[A-Za-z0-9_.-]+/[A-Za-z0-9_./-]+$ && $dest != *..* && $dest != */ ]] ||
  { echo "Select a dedicated directory below the user's home." >&2; exit 2; }
files=(install.sh deploy.sh backup.sh tunnel.sh requirements.txt requirements.in requirements-test.txt pytest.ini deploy pactlock tests)
if [[ -e README.md ]]; then files+=(README.md); fi
if [[ -d cache ]]; then files+=(cache); fi
# Send only source files and optional verified dependency caches. Never copy local
# records, database files, credentials, .venv, systemd links or a .git directory.
tar --exclude='__pycache__' --exclude='.pytest_cache' --exclude='*.pyc' -cf - "${files[@]}" |
  "${remote[@]}" "set -eu; umask 077; mkdir -p '$dest'; cd '$dest'; test \"\$(pwd -P)\" = '$dest'; test \"\$(stat -c %u .)\" = \"\$(id -u)\"; tar -xf -; bash install.sh"
