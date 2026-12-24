#!/bin/sh
# One-time setup: Whisper and its model (about 1.6 GB, from Hugging Face), then the app.
set -e
cd "$(dirname "$0")"
command -v claude >/dev/null || [ -x "$HOME/.local/bin/claude" ] || {
  echo "Claude Code is needed first: https://code.claude.com"; exit 1; }
[ -d .venv ] || python3 -m venv .venv
.venv/bin/python -m pip install -q -r requirements.txt
.venv/bin/python -c 'from huggingface_hub import snapshot_download; snapshot_download("mlx-community/whisper-large-v3-turbo")'
[ -f words.txt ] || cp words.example.txt words.txt
./build.sh
echo "Done. Start it with: open Otag.app"
