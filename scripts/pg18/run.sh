#!/usr/bin/env bash
# pg_dump and pg_restore of PostgreSQL 18 from the official postgres:18 image, for the backup tests on a machine without the client tools.
# Use: export JUNOTES_TEST_PGDUMP="$PWD/scripts/pg18/pg_dump" JUNOTES_TEST_PGRESTORE="$PWD/scripts/pg18/pg_restore" (the README, "Tests").
# The container sees the host network (the test database listens on 127.0.0.1), the temp folder and the current folder, runs as the caller, and gets the PG* variables.
set -euo pipefail
tool=$1; shift
case "$tool" in pg_dump|pg_restore) ;; *) echo "run.sh: pg_dump or pg_restore" >&2; exit 2 ;; esac
tmp=${TMPDIR:-/tmp}
envs=(); while IFS='=' read -r name _; do envs+=(-e "$name"); done < <(env | grep -E '^PG[A-Z_]*=' || true)
exec docker run --rm -i --network host --label agent.chat="${AGENT_CHAT:-school-notes-tests}" -u "$(id -u):$(id -g)" "${envs[@]}" \
  -v "$tmp:$tmp" -v "$PWD:$PWD" -w "$PWD" postgres:18 "$tool" "$@"
