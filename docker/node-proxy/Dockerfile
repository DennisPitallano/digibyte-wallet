# Railway proxy for a self-hosted node API
#
# Serves nodeapi.dgbwallet.app on Railway and forwards every request over a private
# Tailscale network to a NodeApi running on an operator's own machine. The home
# machine opens no ports to the internet; only this container is public.
#
# Build context: repo root. Runbook: docs/HOME_NODE.md

FROM caddy:2-alpine

# tailscaled/tailscale are static Go binaries, so they run on Alpine as-is.
COPY --from=docker.io/tailscale/tailscale:stable /usr/local/bin/tailscaled /usr/local/bin/tailscale /usr/local/bin/

COPY docker/node-proxy/Caddyfile /etc/caddy/Caddyfile
COPY docker/node-proxy/entrypoint.sh /usr/local/bin/node-proxy-entrypoint.sh
RUN chmod +x /usr/local/bin/node-proxy-entrypoint.sh

ENTRYPOINT ["/usr/local/bin/node-proxy-entrypoint.sh"]
