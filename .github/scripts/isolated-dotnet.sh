#!/usr/bin/env bash
set -euo pipefail

# A fresh network namespace has no external interfaces or routes. Fail closed if
# isolation cannot be established; only loopback is enabled for local tests.
sudo unshare --net -- bash -euc '
  ip link set lo up
  if [ -n "$(ip route show)" ] || [ -n "$(ip -6 route show)" ]; then
    echo "Unexpected network route in isolated test namespace" >&2
    exit 1
  fi
  exec runuser -u "$SUDO_USER" -- dotnet "$@"
' bash "$@"
