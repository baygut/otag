#!/bin/bash
# Installs Otag into Applications, and updates it. Shows what it is doing all the time; the details of every step go to setup.log.
#   ./setup.sh           with colours and progress
#   ./setup.sh --plain   one line for each step, also when the output is not a terminal
cd "$(dirname "$0")" || exit 1
root=$PWD log=$PWD/setup.log
# The speech files live here and not next to the app. The app goes where all apps are.
speech="$HOME/Library/Application Support/Otag/speech"
apps=/Applications
: > "$log"

# --- Language: Turkish when the Mac's languages include it, or OTAG_LANG=tr|en.
case "${OTAG_LANG:-$(defaults read -g AppleLanguages 2>/dev/null | tr -d ' \n"')}" in tr*|*,tr*|*\(tr*) tr=1 ;; *) tr= ;; esac
t() { if [ -n "$tr" ]; then printf '%s' "$1"; else printf '%s' "$2"; fi; }

# --- Looks. Written for the bash 3.2 that comes with macOS.
fancy=1
[ -t 1 ] && [ "${TERM:-dumb}" != dumb ] && [ "$1" != --plain ] || fancy=
if [ -n "$fancy" ]; then
  O=$'\e[38;2;255;106;31m' P=$'\e[38;2;255;180;138m' G=$'\e[38;2;127;212;168m' R=$'\e[38;2;255;120;100m' D=$'\e[38;5;245m' B=$'\e[1m' N=$'\e[0m'
else O= P= G= R= D= B= N=; fi
cols=$(tput cols 2>/dev/null || echo 80)
frames=(⠋ ⠙ ⠹ ⠸ ⠼ ⠴ ⠦ ⠧ ⠇ ⠏)
child=

[ -n "$fancy" ] && [ -t 0 ] && keys=$(stty -g) && stty -echoctl
leave() { [ -n "$fancy" ] && printf '\e[?25h'; [ -n "$keys" ] && stty "$keys"; }
stopped() {
  [ -n "$child" ] && kill "$child" 2>/dev/null
  printf '\n\n  %s\n\n' "$(t "Durduruldu. Yeniden ./setup.sh yazınca kaldığı yerden devam eder." "Stopped. Run ./setup.sh again and it goes on from here.")"
  leave; exit 130
}
trap stopped INT TERM
trap leave EXIT

header() {
  echo
  if [ -z "$fancy" ] || [ "$cols" -lt 66 ] || [ ! -f Brand/logo.txt ]; then
    printf '  %sotag%s  %s\n\n' "$O$B" "$N" "$(t "sesle çalışan Mac asistanı" "a voice assistant for your Mac")"
    return
  fi
  local i=0 line side
  while IFS= read -r line; do
    side=
    case $i in
      5) side="$O$B"'o t a g'"$N" ;;
      7) side=$(t "Konuş, Mac'in yapsın." "Say it, and your Mac does it.") ;;
      9) side="$D$(t "Kurulum birkaç dakika sürer." "Setup takes a few minutes.")$N" ;;
      10) side="$D$(t "İstediğin an Ctrl+C ile durabilirsin." "Press Ctrl+C to stop at any time.")$N" ;;
    esac
    printf '  %s   %s\n' "$line" "$side"
    i=$((i + 1))
  done < Brand/logo.txt
  echo
}

clock() { if [ "$1" -lt 60 ]; then printf '%d %s' "$1" "$(t sn s)"; else printf '%d:%02d' $(($1 / 60)) $(($1 % 60)); fi; }
megabytes() { du -smL "$@" 2>/dev/null | awk '{s += $1} END {print s + 0}'; }

# bar DONE TOTAL
bar() {
  local width=22 full i out=
  full=$(($1 * width / ($2 > 0 ? $2 : 1))); [ "$full" -gt "$width" ] && full=$width
  for ((i = 0; i < width; i++)); do if [ "$i" -lt "$full" ]; then out="${out}━"; else [ "$i" -eq "$full" ] && out="${out}${N}${D}"; out="${out}━"; fi; done
  printf '%s%s%s' "$O" "$out" "$N"
}

names=("$(t "Mac uygun mu" "Checking your Mac")" "$(t "Python ortamı" "Python environment")" "$(t "Ses tanıma paketleri" "Speech packages")" "$(t "Ses modeli" "Speech model")" "$(t "Otag derlenip kuruluyor" "Building and installing Otag")")
total=${#names[@]} number=0

# All steps are on the screen from the start; the cursor rests below them.
list() { local n; [ -n "$fancy" ] && for n in "${names[@]}"; do printf '  %s○ %s%s\n' "$D" "$n" "$N"; done; }
# put TEXT: writes the line of the step that is running
put() { local up=$((total - number)); printf '\e[%dA\r\e[K  %s\e[%dB\r' "$up" "$1" "$up"; }

# done_step DETAIL
done_step() {
  if [ -n "$fancy" ]; then put "${G}✓$N ${names[$number]}  $D$1$N"; else printf '[%d/%d] %s: %s\n' $((number + 1)) "$total" "${names[$number]}" "$1"; fi
  number=$((number + 1))
}

# step PROGRESS COMMAND...   PROGRESS is a function that prints how far it is, or "" for none
step() {
  local name=${names[$number]} progress=$1 i=0 code detail=
  shift
  start=$SECONDS first=
  echo "=== $name" >> "$log"
  [ -z "$fancy" ] && printf '[%d/%d] %s...\n' $((number + 1)) "$total" "$name"
  "$@" >> "$log" 2>&1 < /dev/null &
  child=$!
  [ -n "$fancy" ] && printf '\e[?25l'
  while kill -0 "$child" 2>/dev/null; do
    if [ -n "$fancy" ]; then
      [ $((i % 8)) -eq 0 ] && [ -n "$progress" ] && { now=$($progress size); [ -n "$first" ] || first=$now; detail="$($progress)  "; }
      put "$O${frames[$((i % 10))]}$N $B$name$N  $detail$D$(clock $((SECONDS - start)))$N"
    fi
    i=$((i + 1)); sleep 0.12
  done
  wait "$child"; code=$?; child=
  if [ "$code" -eq 0 ]; then done_step "$(clock $((SECONDS - start)))"; return; fi
  failed "$(hint)"
}

# What the end of the log says, in words that help.
hint() {
  if tail -40 "$log" | grep -qiE 'could not resolve|connection|timed out|network|ssl|certificate|max retries|proxy|no matching distribution|offline'; then t "İnternet ya da VPN sorunu gibi duruyor. Bağlantını kontrol edip yeniden dene." "This looks like the internet or a VPN. Check your connection and try again."
  elif tail -40 "$log" | grep -qiE 'no space left'; then t "Diskte yer kalmamış. Yer açıp yeniden dene." "The disk is full. Make some room and try again."
  elif tail -40 "$log" | grep -qiE 'license|xcode-select|sdk'; then t "Apple'ın geliştirici araçlarında sorun var. Şunu çalıştırıp yeniden dene: xcode-select --install" "Something is wrong with Apple's developer tools. Run this and try again: xcode-select --install"
  else t "Yeniden denemek çoğu zaman yeter: ./setup.sh" "Trying again often helps: ./setup.sh"; fi
}

# failed WHAT-TO-DO
failed() {
  if [ -n "$fancy" ]; then put "${R}✗ ${names[$number]}$N"; else printf '[%d/%d] %s: %s\n' $((number + 1)) "$total" "${names[$number]}" "$(t "olmadı" "failed")"; fi
  printf '\n  %s\n' "$1"
  if [ -s "$log" ] && [ "$(grep -vc '^===' "$log")" -gt 0 ]; then
    printf '\n%s' "$D"; grep -v '^===' "$log" | tail -5 | cut -c1-$((cols > 12 ? cols - 8 : 72)) | sed 's/^/    /'
    printf '%s\n    %s %s\n' "$N" "$(t "Ayrıntı:" "Details:")" "$log"
  fi
  echo; exit 1
}

# --- What it needs
check() {
  local version free who
  [ "$(uname -m)" = arm64 ] || failed "$(t "Otag, Apple çipli (M1 ve sonrası) bir Mac ister." "Otag needs a Mac with Apple silicon (M1 or later).")"
  version=$(sw_vers -productVersion)
  [ "${version%%.*}" -ge 26 ] || failed "$(t "macOS 26 ya da üstü gerekli, sende $version var. Sistem Ayarları > Genel > Yazılım Güncelleme." "macOS 26 or later is needed; this is $version. System Settings > General > Software Update.")"
  xcode-select -p > /dev/null 2>&1 && xcrun --find swiftc > /dev/null 2>&1 || failed "$(t "Apple'ın komut satırı araçları eksik. Şunu çalıştır, açılan pencereden kur, sonra yeniden dene: xcode-select --install" "Apple's command line tools are missing. Run this, install them in the window that opens, then try again: xcode-select --install")"
  if command -v claude > /dev/null || [ -x "$HOME/.local/bin/claude" ]; then who=Claude; fi
  if command -v codex > /dev/null || [ -x /Applications/ChatGPT.app/Contents/Resources/codex-cli/bin/codex ]; then who="${who:+$who, }ChatGPT"; fi
  [ -n "$who" ] || failed "$(t "Bunlardan biri gerekli, girişi yapılmış olarak. Claude aboneliğin varsa Claude Code: https://code.claude.com  ChatGPT aboneliğin varsa Codex: https://learn.chatgpt.com/docs/codex/cli, sonra codex login" "One of these is needed, signed in. With a Claude subscription Claude Code: https://code.claude.com  With a ChatGPT subscription Codex: https://learn.chatgpt.com/docs/codex/cli, then codex login")"
  free=$(df -g . | awk 'NR == 2 {print $4}')
  [ "$free" -ge 4 ] || failed "$(t "En az 4 GB boş yer gerekli, sende $free GB var." "At least 4 GB of free space is needed; there are $free GB.")"
  done_step "macOS $version, $who"
}

# --- The speech model
model=mlx-community/whisper-large-v3-turbo size=1540
cache=${HF_HUB_CACHE:-${HF_HOME:-$HOME/.cache/huggingface}/hub}/models--mlx-community--whisper-large-v3-turbo
have_model() { [ -n "$(find -L "$cache/snapshots" -name weights.safetensors -size +1500M 2>/dev/null | head -1)" ]; }
# left DONE TOTAL: "1:20 kaldı", once there is something to judge by
left() {
  local spent=$((SECONDS - start)) got=$(($1 - ${first:-$1}))
  [ "$spent" -ge 6 ] && [ "$got" -ge 10 ] && [ "$1" -lt "$2" ] && printf ', %s' "$(t "$(clock $((($2 - $1) * spent / got))) kaldı" "$(clock $((($2 - $1) * spent / got))) left")"
}
model_progress() {
  local now; now=$(megabytes "$cache/blobs"); [ "$now" -gt "$size" ] && now=$size
  if [ -n "$1" ]; then echo "$now"; else printf '%s %s%d / %d MB%s' "$(bar "$now" "$size")" "$D" "$now" "$size" "$(left "$now" "$size")"; fi
}
# Without Hugging Face's own faster way, which writes where nobody can see how far it is.
get_model() { HF_HUB_DISABLE_XET=1 HF_HUB_DISABLE_PROGRESS_BARS=1 "$speech/.venv/bin/python" -c "from huggingface_hub import snapshot_download; snapshot_download('$model')"; }

packages_progress() {
  local now; now=$(megabytes "$speech/.venv"); [ "$now" -gt 760 ] && now=760
  if [ -n "$1" ]; then echo "$now"; else printf '%s %s%d / 760 MB' "$(bar "$now" 760)" "$D" "$now"; fi
}
have_packages() { "$speech/.venv/bin/python" -c 'import importlib.util as u, sys; sys.exit(not (u.find_spec("mlx_whisper") and u.find_spec("huggingface_hub")))' 2>/dev/null; }

# --- The app
is_otag() { [ "$(defaults read "$1/Contents/Info" CFBundleIdentifier 2>/dev/null)" = app.otag.desktop ]; }
# Not everybody may write to /Applications, and another app of that name is not ours to replace.
[ -w "$apps" ] && { [ ! -e "$apps/Otag.app" ] || is_otag "$apps/Otag.app"; } || apps=$HOME/Applications
install_app() {
  local made; made=$(mktemp -d) || return
  # The old one stays until the new one is complete.
  ./build.sh "$made" && mkdir -p "$apps" && rm -rf "$apps/.Otag.new" && ditto "$made/Otag.app" "$apps/.Otag.new" &&
    rm -rf "$apps/Otag.app" && mv "$apps/.Otag.new" "$apps/Otag.app" || return
  # Earlier setups left the app here. Two of them would be confusing.
  rm -rf "$made" "$root/Otag.app"
}
is_open() { pgrep -xU "$UID" Otag > /dev/null; }

# --- Go
ready=$(t "zaten hazır" "already there")
header
list
check
mkdir -p "$speech"
# From earlier setups, which kept these in this folder.
[ -d .venv ] && [ ! -e "$speech/.venv" ] && mv .venv "$speech/.venv"
[ -f words.txt ] && [ ! -e "$speech/words.txt" ] && mv words.txt "$speech/words.txt"
[ -f "$speech/words.txt" ] || cp words.example.txt "$speech/words.txt"
cp whisper_server.py "$speech/"
if [ -x "$speech/.venv/bin/python" ]; then done_step "$ready"; else step "" python3 -m venv "$speech/.venv"; fi
if have_packages; then done_step "$ready"; else step packages_progress "$speech/.venv/bin/python" -m pip install --disable-pip-version-check -r requirements.txt; fi
if have_model; then done_step "$ready"; else step model_progress get_model; fi
step "" install_app

# --- What comes next
line=$(printf '─%.0s' $(seq 1 58))
cat <<END

  $O$line$N
  $B$(t "Otag hazır, Uygulamalar klasöründe." "Otag is ready, in your Applications folder.")$N

  $(t "İlk açılışta macOS iki izin ister:" "At the first start macOS asks for two permissions:")
    ${P}•$N $(t "Erişilebilirlik: ekrandaki düğmeleri görüp tıklamak için" "Accessibility: to see and press the buttons on your screen")
    ${P}•$N $(t "Mikrofon: seni duymak için" "Microphone: to hear you")

  $(t "Sonra şunu söyle:" "Then say:") $P$(t "\"Safari'yi aç\"" "\"Open Safari\"")$N
  $(t "Küreye tıklayınca susar, tekrar tıklayınca dinler." "Click the orb to pause, click it again to go on.")
  $O$line$N

END
if [ -n "$fancy" ] && [ -t 0 ]; then
  is_open && printf '  %s\n' "$(t "Otag şu an açık: kapanıp yeni haliyle açılacak, süren işleri durur." "Otag is open now: it will close and open again as the new one, and its running jobs stop.")"
  printf '  %s ' "$(t "Şimdi açmak için Enter'a bas, sonra açmak için Ctrl+C." "Press Enter to open it now, or Ctrl+C to open it later.")"
  trap 'echo; exit 0' INT
  read -r _ || exit 0
  pkill -xU "$UID" Otag
  for ((i = 0; i < 50; i++)); do is_open || break; sleep 0.1; done
  open "$apps/Otag.app"
elif is_open; then printf '  %s\n\n' "$(t "Otag şu an açık. Yeni hali için kapatıp yeniden aç." "Otag is open now. Quit it and open it again to get the new one.")"
else printf '  %s\n\n' "$(t "Açmak için: open -a Otag" "To open it: open -a Otag")"; fi
