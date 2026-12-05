#!/bin/sh
# Join the tailnet in userspace mode (Railway containers have no TUN device),
# then run Caddy with its upstream traffic sent through tailscaled's HTTP proxy.
set -eu

: "${TS_AUTHKEY:?TS_AUTHKEY is required (use a reusable, ephemeral, tagged key)}"
: "${UPSTREAM:?UPSTREAM is required, e.g. 100.101.102.103:5260}"

mkdir -p /var/lib/tailscale /var/run/tailscale

tailscaled \
  --tun=userspace-networking \
  --statedir=/var/lib/tailscale \
  --socket=/var/run/tailscale/tailscaled.sock \
  --outbound-http-proxy-listen=127.0.0.1:1055 &

# Wait for the daemon socket before logging in.
i=0
until [ -S /var/run/tailscale/tailscaled.sock ]; do
  i=$((i + 1))
  [ "$i" -gt 50 ] && { echo "tailscaled did not start" >&2; exit 1; }
  sleep 0.2
done

tailscale --socket=/var/run/tailscale/tailscaled.sock up \
  --authkey="$TS_AUTHKEY" \
  --hostname="${TS_HOSTNAME:-railway-node-proxy}" \
  --accept-dns=false

# Startup probe (informational, never fatal): does the home NodeApi answer through the tailnet?
# A working path shows "HTTP/1.1 200" and "Server: Kestrel"; anything else is logged for diagnosis.
echo "node-proxy: probing http://$UPSTREAM/api/health through the tailnet"
http_proxy=http://127.0.0.1:1055 wget -S -q -O /dev/null -T 10 "http://$UPSTREAM/api/health" 2>&1 \
  | grep -iE '^ *(HTTP/|Server:|Location:)|wget:' | sed 's/^ */node-proxy: probe: /' || true

# Caddy sets its upstream proxy explicitly in the Caddyfile (network_proxy), not via HTTP_PROXY.
exec caddy run --config /etc/caddy/Caddyfile --adapter caddyfile
