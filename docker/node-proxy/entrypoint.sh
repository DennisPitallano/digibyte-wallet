#!/bin/sh
# Join the tailnet in userspace mode (Railway containers have no TUN device),
# then run Caddy with its upstream traffic sent through tailscaled's SOCKS5 proxy (1055).
# The HTTP proxy (1056) is only used by the startup probe below.
set -eu

: "${TS_AUTHKEY:?TS_AUTHKEY is required (use a reusable, ephemeral, tagged key)}"
: "${UPSTREAM:?UPSTREAM is required: one or more tailnet address:port, space separated, e.g. 100.101.102.103:5260 100.64.145.94:5260}"

mkdir -p /var/lib/tailscale /var/run/tailscale

tailscaled \
  --tun=userspace-networking \
  --statedir=/var/lib/tailscale \
  --socket=/var/run/tailscale/tailscaled.sock \
  --socks5-server=127.0.0.1:1055 \
  --outbound-http-proxy-listen=127.0.0.1:1056 &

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

# Startup probe (informational, never fatal): does each home NodeApi answer through the tailnet?
# A working node shows "HTTP/1.1 200" and "Server: Kestrel"; the body's "status" says ok or syncing.
for up in $UPSTREAM; do
  echo "node-proxy: probing http://$up/api/health through the tailnet"
  http_proxy=http://127.0.0.1:1056 wget -S -q -O - -T 10 "http://$up/api/health" 2>&1 \
    | grep -iE '^ *(HTTP/|Server:|Location:)|wget:|"status":"[a-z]+"' \
    | sed -e 's/.*\("status":"[a-z]*"\).*/\1/' -e "s|^ *|node-proxy: probe $up: |" || true
done

# One local listener per node for the Caddyfile to import (see the Caddyfile for why).
: > /etc/caddy/nodes.caddy
NODE_LISTENERS=""
n=0
for up in $UPSTREAM; do
  n=$((n + 1))
  port=$((15000 + n))
  cat >> /etc/caddy/nodes.caddy <<EOF
# node $n: $up
:$port {
	bind 127.0.0.1
	reverse_proxy $up {
		transport http {
			network_proxy url socks5://127.0.0.1:1055
			dial_timeout 5s
			response_header_timeout 60s
		}
	}
}
EOF
  NODE_LISTENERS="$NODE_LISTENERS 127.0.0.1:$port"
done
export NODE_LISTENERS="${NODE_LISTENERS# }"
echo "node-proxy: $n node(s), in order: $UPSTREAM"

exec caddy run --config /etc/caddy/Caddyfile --adapter caddyfile
