#!/bin/sh
set -eu
root=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
case "$(uname -s)" in
    Darwin) data="$HOME/Library/Application Support/ScreenLingo" ;;
    Linux) data="${XDG_DATA_HOME:-$HOME/.local/share}/ScreenLingo" ;;
    *) echo "Requires macOS or Linux" >&2; exit 1 ;;
esac
model=${1:-opus}
case "$model" in opus|m2m100|all) ;; *) echo "Usage: sh setup-local.sh [opus|m2m100|all]" >&2; exit 2 ;; esac
mkdir -p "$data"
if [ ! -x "$data/.venv/bin/python" ]; then
    "${PYTHON:-python3.12}" -m venv "$data/.venv"
fi
"$data/.venv/bin/python" -m pip install -r "$root/requirements-local.txt"
"$data/.venv/bin/python" "$root/local/install_model.py" --directory "$data/models" --model "$model"
