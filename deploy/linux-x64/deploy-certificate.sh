#!/usr/bin/env bash
set -Eeuo pipefail
exec python3 /opt/roblox-trends/current/tools/configure.py certificate --lineage "${RENEWED_LINEAGE:-/etc/letsencrypt/live/roblox-trends-ip}"
