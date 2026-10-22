#!/usr/bin/env bash
set -Eeuo pipefail
cd -- "$(dirname -- "$(readlink -f -- "$0")")"
if [[ $EUID -ne 0 ]]; then
    echo 'Run this installer as root on the Ubuntu VPS.' >&2
    exit 1
fi
if ! command -v python3 >/dev/null; then
    echo 'Ubuntu python3 is required.' >&2
    exit 1
fi
exec python3 ./configure.py install --package "$PWD" "$@"
