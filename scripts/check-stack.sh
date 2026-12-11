#!/usr/bin/env bash
# Checks the store entry (store/install.json) by the rules base applies to an app's Compose file (OPS-01, OPS-02), plus what the store needs:
# no published port, the app on Caddy's network "proxy", the database only on the stack's own network, no secret and no shared sync token,
# the data volume and the user the Dockerfile runs as (1654 = "app" of the .NET image).
# Usage: scripts/check-stack.sh            (server.yml runs it on every push; release.yml before an image is built)
set -euo pipefail
cd "$(dirname "$0")/.."
j=store/install.json
fail=0
bad() { echo "$1: $2" >&2; fail=1; }
[ -f "$j" ] || { echo "OPS-01: $j is missing" >&2; exit 1; }
f="$(mktemp)"; trap 'rm -f "$f"' EXIT
jq -r .compose "$j" > "$f"
service() { awk -v s="  $1:" '$0 == s { on = 1; next } on && (/^  [a-z0-9_-]+:$/ || /^[a-z]/) { on = 0 } on' "$f"; }
top() { awk -v s="$1:" '$0 == s { on = 1; next } on && /^[a-z]/ { on = 0 } on' "$f"; }

[ "$(jq -r .image "$j")" = "ghcr.io/juloc/school-notes" ] || bad OPS-05 "the image is not ghcr.io/juloc/school-notes"
[ "$(jq -r .service "$j")" = "school-notes" ] || bad OPS-01 "the service is not school-notes"
! jq -r .image "$j" | grep -q ':' || bad OPS-05 "the image has a tag: the store adds the version"
grep -q 'image: {{image}}' "$f" || bad OPS-05 "the app service does not use {{image}}"
! grep -nE '\$\{|\$[A-Za-z_]|env_file' "$f" >/dev/null || bad OPS-02 "variables or an env file"
! grep -nE '^\s+(security_opt|cap_drop|cap_add|read_only|tmpfs|healthcheck|user|entrypoint|command):' "$f" >/dev/null \
  || bad OPS-02 "not minimal: user, rights, health check and start command belong in the image"
[ "$(top volumes | grep -cE '^  [a-z0-9_-]+:$')" -le 2 ] || bad OPS-01 "more than two volumes (data and db)"
! grep -qE '^\s+ports:' "$f" || bad OPS-01 "a service publishes a port"
service school-notes | grep -qE '^\s+- proxy$' || bad OPS-01 "the app is not on Caddy's network proxy"
service school-notes | grep -qE '^\s+- default$' || bad OPS-01 "the app is not on the stack's own network"
! service db | grep -qE 'proxy' || bad OPS-01 "the database is on Caddy's network"
top networks | grep -A1 -E '^  proxy:$' | grep -qE '^\s+external: true$' || bad OPS-01 "proxy is not external"
grep -qE '^\s+BASE_DB: Host=db;' "$f" || bad OPS-02 "the app gets no BASE_DB to the db service"
! grep -qE 'ConnectionStrings__|Sync__Token|PASSWORD=|Password=' "$f" || bad SEC "a secret, the old connection name or a shared sync token stands in the entry"
grep -qE '^\s+image: postgres:18\.[0-9]+$' "$f" || bad OPS-01 "the database is not a pinned postgres:18.x"
[ "$(jq -r .data_volume "$j")" = "data" ] || bad OPS-01 "data_volume is not data"
user_id="$(jq -r .data_user "$j")"
[ "$user_id" = "1654" ] || bad OPS-01 "data_user is $user_id, the .NET image's app user is 1654"
grep -qE '^USER app$' Dockerfile || bad OPS-01 "the Dockerfile does not run as USER app"
# every folder the app writes (Dockerfile ENV) lies under /data
for d in $(sed -n "s,^\s*[A-Za-z_]*\(Directory\|Home\|BASE_DATA\)=\(/[^ ]*\).*,\2,p" Dockerfile | tr -d '\\'); do
  case "$d" in /data/*) ;; *) bad OPS-01 "$d lies outside the data volume" ;; esac
done
[ "$fail" = 0 ] && echo "store entry ok"
exit "$fail"
