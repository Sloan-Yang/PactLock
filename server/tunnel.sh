#!/usr/bin/env bash
# This optional command is deliberately separate from installation.
set -euo pipefail
umask 077
cd "$(dirname "$0")"
root=$(pwd -P)
[[ $EUID != 0 && $root =~ ^/[A-Za-z0-9_./-]+$ && -f config/api.env && -f services/pactlock-api.service ]] || exit 1
unit=pactlock-tunnel.service
old=$(systemctl --user show "$unit" -p FragmentPath --value)
[[ -z $old || $(realpath "$old") = "$root/services/$unit" ]] || { echo 'Existing unrelated tunnel unit.'; exit 1; }
set_proxy(){
  if grep -qx "PACT_CLOUDFLARED=$1" config/api.env; then return; fi
  sed -i "s/^PACT_CLOUDFLARED=.*/PACT_CLOUDFLARED=$1/" config/api.env
  systemctl --user restart pactlock-api.service
}
if [[ ${1:-} = stop ]]; then
  if [[ -n $old ]]; then systemctl --user disable --now "$unit"; fi
  set_proxy 0
  echo "Local tunnel connector disabled. Remove the remote route in Cloudflare if it is no longer required."
  exit 0
fi
if [[ ${1:-} != --school-approved ]]; then
  echo "Public routing is OFF by default. Obtain network permission before running with --school-approved." >&2
  exit 2
fi
# UDP can be available during startup and time out later on a campus link.
# Validate the transport before substituting it into the systemd command.
transport=${PACT_TUNNEL_PROTOCOL:-http2}
case "$transport" in
  http2|quic|auto) ;;
  *) echo 'Expected PACT_TUNNEL_PROTOCOL=http2, quic or auto.' >&2; exit 2 ;;
esac
bin="$root/runtime/cloudflared"
token="$root/config/tunnel.token"
[[ -s "$token" && -f "$token" && ! -L "$token" && $(stat -c %u "$token") = "$EUID" ]] ||
  { echo 'Put the private tunnel token in config/tunnel.token first.' >&2; exit 1; }
chmod 600 "$token"
# Only after approval and token provisioning. A pre-verified operator-managed
# binary is also supported. The normal server installer never runs this block.
if [[ ! -e $bin && ! -L $bin ]]; then
  version=2026.12.2
  expected=758796d8fdea3c095a6899865e50a7a80b99d12d63a6e0e881ac14dcb1da51c2
  tmp=$(mktemp "$root/runtime/.cloudflared.XXXXXXXX")
  trap 'rm -f -- "$tmp"' EXIT
  source="$root/cache/cloudflared-linux-amd64-$version"
  if [[ -f $source ]]; then
    cp "$source" "$tmp"
  else
    curl -fsSL --proto '=https' --proto-redir '=https' --retry 3 --connect-timeout 15 --max-time 240 \
      "https://github.com/cloudflare/cloudflared/releases/download/$version/cloudflared-linux-amd64" -o "$tmp"
  fi
  printf '%s  %s\n' "$expected" "$tmp" | sha256sum -c -
  chmod 700 "$tmp"
  mv "$tmp" "$bin"
fi
[[ -x "$bin" && -f "$bin" && ! -L "$bin" && $(stat -c %u "$bin") = "$EUID" ]] ||
  { echo 'Expected a verified cloudflared executable owned by the service user.' >&2; exit 1; }
"$bin" tunnel run --help | grep -- '--token-file' >/dev/null || { echo "Upgrade cloudflared for --token-file support."; exit 1; }
curl -fsS --noproxy '*' --max-time 5 http://127.0.0.1:18761/healthz >/dev/null
runner="$bin"
if [[ $transport == http2 ]]; then
  guard="$root/deploy/tunnel_guard.py"
  [[ -f $guard && ! -L $guard && $(stat -c %u "$guard") = "$EUID" ]] ||
    { echo 'Missing trusted deploy/tunnel_guard.py.' >&2; exit 1; }
  runner="/usr/bin/python3 -I -B $guard $bin"
fi
cat > "services/$unit" <<UNIT
[Unit]
Description=PactLock authorized Cloudflare Tunnel
Wants=pactlock-api.service
After=pactlock-api.service
[Service]
WorkingDirectory=$root
ExecStart=$runner tunnel --no-autoupdate --protocol $transport run --token-file $token
KillMode=mixed
TimeoutStopSec=40
UMask=0077
Restart=on-failure
RestartSec=10
NoNewPrivileges=true
StandardOutput=append:$root/logs/tunnel.log
StandardError=inherit
[Install]
WantedBy=default.target
UNIT
systemctl --user link "$root/services/$unit"
systemctl --user daemon-reload
set_proxy 1
systemctl --user enable "$unit"
systemctl --user restart "$unit"
systemctl --user is-active --quiet "$unit"
echo "Connector started. Verify HTTPS and WebSocket traffic at the authorized hostname."
