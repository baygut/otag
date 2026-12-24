#!/bin/sh
# One-time setup: Whisper and its model (about 1.6 GB, from Hugging Face), then the app.
set -e
cd "$(dirname "$0")"
# One of the two is enough. Which one is used can be changed in Otag's settings.
command -v claude >/dev/null || [ -x "$HOME/.local/bin/claude" ] || command -v codex >/dev/null ||
  [ -x /Applications/ChatGPT.app/Contents/Resources/codex-cli/bin/codex ] || {
  echo "One of these is needed first, signed in:"
  echo "  with a Claude subscription:  Claude Code, https://code.claude.com"
  echo "  with a ChatGPT subscription: Codex, https://learn.chatgpt.com/docs/codex/cli, then: codex login"
  exit 1; }
[ -d .venv ] || python3 -m venv .venv
.venv/bin/python -m pip install -q -r requirements.txt
.venv/bin/python -c 'from huggingface_hub import snapshot_download; snapshot_download("mlx-community/whisper-large-v3-turbo")'
[ -f words.txt ] || cp words.example.txt words.txt
./build.sh
echo "Done. Start it with: open Otag.app"
