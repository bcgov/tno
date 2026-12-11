#!/bin/bash
# MMI Live Ingest - installer and control panel for the Mac Mini capture station.
#
# Double-click this file in Finder (or run: bash "Install MMI Live Ingest.command").
# The first run installs everything and asks for the configuration. Later runs show the status and
# offer to reconfigure, restart, stop or uninstall.
#
# Everything is installed for the current user; no administrator password is needed:
#   ~/Library/Application Support/MMI Live Ingest   FFmpeg, the capture script, the configuration
#   ~/Library/Logs/MMI Live Ingest                  the capture log
#   ~/Library/LaunchAgents/ca.bcgov.mmi.live-ingest.plist  keeps the capture running
#
# Written for the macOS system Bash (3.2).
set -u

PACKAGE_VERSION="@PACKAGE_VERSION@"
# SHA-256 of the bundled FFmpeg binaries, written by build-package.sh.
SHA_ARM64="@SHA_ARM64@"
SHA_X86_64="@SHA_X86_64@"
# The FFmpeg builds are signed with this Apple Developer ID team (Martin Riedl).
FFMPEG_TEAM_ID="KU3N25YGLU"

LABEL="ca.bcgov.mmi.live-ingest"
PACKAGE_DIR="$(cd "$(dirname "$0")" && pwd)"
APP_DIR="$HOME/Library/Application Support/MMI Live Ingest"
BIN_DIR="$APP_DIR/bin"
CONFIG="$APP_DIR/live-ingest.conf"
LOG_DIR="$HOME/Library/Logs/MMI Live Ingest"
LOG="$LOG_DIR/live-ingest.log"
PLIST="$HOME/Library/LaunchAgents/$LABEL.plist"
# The capture runs inside this small app so macOS can ask for, and remember, microphone access.
# A background job that is not an app (bash, caffeinate) is silently given silence instead.
CAPTURE_APP="$APP_DIR/MMI Live Ingest.app"
DOMAIN="gui/$(id -u)"

# The ingest endpoint of each environment.
URL_PROD="https://tno.apps.silver.devops.gov.bc.ca/api/live/ingest"
URL_TEST="https://tno-test.apps.silver.devops.gov.bc.ca/api/live/ingest"
URL_DEV="https://tno-dev.apps.silver.devops.gov.bc.ca/api/live/ingest"

bold() { printf '\033[1m%s\033[0m\n' "$*"; }
info() { printf '  %s\n' "$*"; }
ok() { printf '  \033[32m✓\033[0m %s\n' "$*"; }
warn() { printf '  \033[33m!\033[0m %s\n' "$*"; }
fail() { printf '  \033[31m✗\033[0m %s\n' "$*"; }
pause_exit() {
  echo
  read -r -p "Press Return to close this window." _ || true
  exit "${1:-0}"
}

# ---------------------------------------------------------------------------------------------
# Checks

check_mac() {
  if [ "$(uname -s)" != "Darwin" ]; then
    fail "This installer is for macOS."
    pause_exit 1
  fi
  if [ "$(id -u)" = "0" ]; then
    fail "Do not run this as root (sudo). Run it as the user the Mac Mini logs in with."
    pause_exit 1
  fi
  local version major
  version=$(sw_vers -productVersion)
  major=${version%%.*}
  if [ "$major" -lt 12 ]; then
    fail "macOS $version is too old. The bundled FFmpeg needs macOS 12 (Monterey) or later."
    pause_exit 1
  fi
  case "$(uname -m)" in
    arm64)
      ARCH=arm64
      EXPECTED_SHA=$SHA_ARM64
      ;;
    x86_64)
      # Under Rosetta, uname -m reports x86_64 on Apple Silicon; prefer the native build there.
      if [ "$(sysctl -in hw.optional.arm64 2>/dev/null)" = "1" ]; then
        ARCH=arm64
        EXPECTED_SHA=$SHA_ARM64
      else
        ARCH=x86_64
        EXPECTED_SHA=$SHA_X86_64
      fi
      ;;
    *)
      fail "Unsupported processor: $(uname -m)."
      pause_exit 1
      ;;
  esac
  ok "macOS $version on $([ "$ARCH" = arm64 ] && echo 'Apple Silicon' || echo 'Intel')"
}

# ---------------------------------------------------------------------------------------------
# Install files

install_files() {
  bold "Installing FFmpeg and the capture script"
  local source="$PACKAGE_DIR/ffmpeg/$ARCH/ffmpeg"
  if [ ! -f "$source" ]; then
    fail "The package is incomplete: ffmpeg/$ARCH/ffmpeg is missing."
    pause_exit 1
  fi
  mkdir -p "$BIN_DIR" "$LOG_DIR" || pause_exit 1
  chmod 700 "$APP_DIR"
  if ! cp "$source" "$BIN_DIR/ffmpeg.new" || ! cp "$PACKAGE_DIR/live-ingest.sh" "$APP_DIR/live-ingest.sh"; then
    fail "Could not copy the files to $APP_DIR."
    pause_exit 1
  fi

  local actual
  actual=$(shasum -a 256 "$BIN_DIR/ffmpeg.new" | awk '{print $1}')
  if [ "$actual" != "$EXPECTED_SHA" ]; then
    rm -f "$BIN_DIR/ffmpeg.new"
    fail "FFmpeg does not match the expected checksum; the package may be damaged or altered."
    pause_exit 1
  fi
  # A downloaded package is quarantined; the binary is checked above and by its signature below.
  xattr -d com.apple.quarantine "$BIN_DIR/ffmpeg.new" 2>/dev/null || true
  xattr -d com.apple.quarantine "$APP_DIR/live-ingest.sh" 2>/dev/null || true
  chmod 755 "$BIN_DIR/ffmpeg.new" "$APP_DIR/live-ingest.sh"
  if ! codesign --verify --strict "$BIN_DIR/ffmpeg.new" 2>/dev/null; then
    rm -f "$BIN_DIR/ffmpeg.new"
    fail "FFmpeg's code signature is not valid."
    pause_exit 1
  fi
  if ! codesign -dv "$BIN_DIR/ffmpeg.new" 2>&1 | grep -q "TeamIdentifier=$FFMPEG_TEAM_ID"; then
    rm -f "$BIN_DIR/ffmpeg.new"
    fail "FFmpeg is not signed by the expected developer."
    pause_exit 1
  fi
  mv -f "$BIN_DIR/ffmpeg.new" "$BIN_DIR/ffmpeg"
  ok "FFmpeg $("$BIN_DIR/ffmpeg" -hide_banner -version | head -1 | awk '{print $3}') (checksum and signature verified)"
  ok "Installed in $APP_DIR"
}

# ---------------------------------------------------------------------------------------------
# Configuration

# config_value <name> - a value from the existing configuration file.
config_value() {
  [ -f "$CONFIG" ] && grep -E "^$1=" "$CONFIG" | tail -1 | cut -d= -f2-
}

# check_key <url> <key> - prints the HTTP status of a test playlist upload (204 accepted, 401
# rejected). The server checks the key and ignores the playlist, so no audio is sent to an event.
# The key goes in a header file so it never appears in the process list.
check_key() {
  local headers status
  headers=$(mktemp)
  chmod 600 "$headers"
  printf 'X-Live-Ingest-Key: %s\n' "$2" >"$headers"
  status=$(printf '#EXTM3U\n' | curl -s -o /dev/null -w '%{http_code}' --max-time 20 -X PUT \
    -H @"$headers" -H 'Content-Type: application/vnd.apple.mpegurl' --data-binary @- "$1/playlist.m3u8")
  rm -f "$headers"
  echo "$status"
}

choose_url() {
  local current choice
  current=$(config_value LIVE_INGEST_URL)
  echo
  bold "Which MMI environment does this Mac send audio to?"
  info "1) Production   $URL_PROD"
  info "2) Test         $URL_TEST"
  info "3) Development  $URL_DEV"
  info "4) Another address"
  [ -n "$current" ] && info "Return) keep the current one: $current"
  while true; do
    read -r -p "  Choose 1-4: " choice
    case "$choice" in
      1) INGEST_URL=$URL_PROD; return ;;
      2) INGEST_URL=$URL_TEST; return ;;
      3) INGEST_URL=$URL_DEV; return ;;
      4)
        read -r -p "  Ingest address (https://<host>/api/live/ingest): " INGEST_URL
        INGEST_URL=${INGEST_URL%/}
        case "$INGEST_URL" in
          https://*/api/live/ingest) return ;;
          *) warn "It must start with https:// and end with /api/live/ingest." ;;
        esac
        ;;
      "")
        if [ -n "$current" ]; then
          INGEST_URL=$current
          return
        fi
        ;;
    esac
  done
}

choose_key() {
  local current status
  current=$(config_value LIVE_INGEST_KEY)
  echo
  bold "Ingest key"
  info "An MMI administrator creates it in the Editor: Content Configuration > Live Sources."
  info "It is shown once when the live source is created (or replaced). Paste it here;"
  info "nothing is shown while you type or paste."
  while true; do
    if [ -n "$current" ]; then
      read -r -s -p "  Ingest key (Return keeps the current key): " INGEST_KEY
    else
      read -r -s -p "  Ingest key: " INGEST_KEY
    fi
    echo
    [ -z "$INGEST_KEY" ] && INGEST_KEY=$current
    INGEST_KEY=$(printf '%s' "$INGEST_KEY" | tr -d '[:space:]')
    if [ -z "$INGEST_KEY" ]; then
      warn "The key is required."
      continue
    fi
    status=$(check_key "$INGEST_URL" "$INGEST_KEY")
    case "$status" in
      2??)
        ok "The server accepted the key."
        return
        ;;
      401 | 403)
        fail "The server rejected the key, or its live source is disabled. Check it and try again."
        current=""
        ;;
      000)
        warn "Could not reach $INGEST_URL (no network, firewall or proxy)."
        read -r -p "  Keep this key anyway? [y/N] " status
        case "$status" in [Yy]*) return ;; esac
        ;;
      *)
        warn "The server answered HTTP $status."
        read -r -p "  Keep this key anyway? [y/N] " status
        case "$status" in [Yy]*) return ;; esac
        ;;
    esac
  done
}

# Lists the avfoundation audio inputs as "index<TAB>name" lines. A line looks like
#   [AVFoundation indev @ 0x...] [0] USB Audio  [uid:AppleUSBAudioEngine:...] [serial:...]
# so the index is the first "[N]" after FFmpeg's prefix (a device's uid can contain "] [" too),
# and the uid details are dropped from the name.
list_audio_devices() {
  "$BIN_DIR/ffmpeg" -hide_banner -f avfoundation -list_devices true -i "" 2>&1 |
    awk '/AVFoundation audio devices/ {audio=1; next}
      audio && match($0, /\] \[[0-9]+\] /) {
        rest=substr($0, RSTART+3); idx=rest; sub(/\].*$/, "", idx)
        name=rest; sub(/^[0-9]+\] /, "", name); sub(/ +\[uid:.*$/, "", name)
        print idx "\t" name }'
}

choose_device() {
  local current devices choice name
  current=$(config_value AUDIO_DEVICE)
  echo
  bold "Audio input"
  info "Connect the feed (mixer or line out) to the Mac before choosing."
  devices=$(list_audio_devices)
  if [ -z "$devices" ]; then
    fail "macOS reports no audio inputs. Connect a USB audio interface and run this again."
    pause_exit 1
  fi
  printf '%s\n' "$devices" | while IFS="$(printf '\t')" read -r idx name; do info "$idx) $name"; done
  [ -n "$current" ] && info "Return) keep the current input: $current"
  while true; do
    read -r -p "  Choose an input: " choice
    if [ -z "$choice" ] && [ -n "$current" ]; then choice=$current; fi
    name=$(printf '%s\n' "$devices" | awk -F'\t' -v i="$choice" '$1==i {print $2}')
    if [ -n "$name" ]; then
      AUDIO_DEVICE=$choice
      ok "Using input $choice: $name"
      return
    fi
    warn "Choose one of the numbers listed."
  done
}

# Records a few seconds from the chosen input. The first time, macOS asks for microphone access.
test_audio() {
  local output volume
  echo
  bold "Testing the audio input (5 seconds)"
  info "If macOS asks to allow microphone access, click Allow."
  output=$("$BIN_DIR/ffmpeg" -hide_banner -nostats -f avfoundation -i ":$AUDIO_DEVICE" -t 5 \
    -af volumedetect -f null - 2>&1)
  volume=$(printf '%s\n' "$output" | awk -F': ' '/mean_volume/ {print $2}' | tail -1)
  if [ -z "$volume" ]; then
    fail "Could not record from the input."
    printf '%s\n' "$output" | tail -3 | sed 's/^/    /'
    info "Check System Settings > Privacy & Security > Microphone and allow Terminal, then run this again."
    return 1
  fi
  case "$volume" in
    -inf* | -9[0-9]* | -1[0-9][0-9]*)
      warn "The input is silent (average $volume). Check the cable and the mixer output."
      ;;
    *) ok "Audio received (average level $volume)." ;;
  esac
  return 0
}

write_config() {
  local tmp
  tmp=$(mktemp)
  chmod 600 "$tmp"
  cat >"$tmp" <<EOF
# MMI Live Ingest configuration, written by the installer on $(date '+%Y-%m-%d %H:%M').
# Run the installer again to change it. Keep this file private: it holds the ingest key.
LIVE_INGEST_URL=$INGEST_URL
LIVE_INGEST_KEY=$INGEST_KEY
AUDIO_DEVICE=$AUDIO_DEVICE
SEGMENT_SECONDS=2
EOF
  mv -f "$tmp" "$CONFIG"
  ok "Configuration saved."
}

# Checks that the bundled FFmpeg (not just curl) can open an HTTPS connection to MMI: they use
# different TLS libraries and certificate stores. Uses the same certificate bundle as
# live-ingest.sh. The health endpoint is not media, so FFmpeg reports invalid data once connected;
# a TLS or network failure is reported differently.
check_ffmpeg_https() {
  local health output cert=""
  health="${INGEST_URL%/live/ingest}/health"
  [ -f /etc/ssl/cert.pem ] && cert=/etc/ssl/cert.pem
  output=$(SSL_CERT_FILE="${SSL_CERT_FILE:-$cert}" "$BIN_DIR/ffmpeg" -hide_banner -v error \
    -rw_timeout 20000000 -i "$health" -f null - 2>&1)
  if printf '%s\n' "$output" | grep -qiE 'certificate|ssl|tls|handshake'; then
    fail "FFmpeg cannot make a secure connection to MMI:"
    printf '%s\n' "$output" | head -3 | sed 's/^/    /'
    return 1
  fi
  if printf '%s\n' "$output" | grep -qiE 'connection refused|timed out|resolve|unreachable|network is'; then
    fail "FFmpeg cannot reach MMI (network, proxy or firewall):"
    printf '%s\n' "$output" | head -3 | sed 's/^/    /'
    return 1
  fi
  ok "FFmpeg can connect securely to MMI."
}

configure() {
  choose_url
  check_ffmpeg_https || {
    read -r -p "  Continue anyway? [y/N] " answer
    case "$answer" in [Yy]*) ;; *) pause_exit 1 ;; esac
  }
  choose_key
  choose_device
  test_audio || {
    read -r -p "  Continue anyway? [y/N] " answer
    case "$answer" in [Yy]*) ;; *) pause_exit 1 ;; esac
  }
  write_config
}

# ---------------------------------------------------------------------------------------------
# The capture app

# Builds "MMI Live Ingest.app": an AppleScript applet that runs the capture script. macOS asks once
# whether it may use the microphone and remembers the answer; it then appears in System Settings >
# Privacy & Security > Microphone. Rebuilding it (an update) may make macOS ask again.
create_app() {
  local script plist command
  # Single-quoted paths for the shell; the paths never contain a single quote under ~/Library.
  command="/usr/bin/caffeinate -i /usr/bin/env LIVE_INGEST_CONFIG='$CONFIG' PATH='$BIN_DIR:/usr/bin:/bin'"
  command="$command /bin/bash '$APP_DIR/live-ingest.sh' >> '$LOG' 2>&1"
  script=$(mktemp)
  printf 'do shell script "%s"\n' "$command" >"$script"
  rm -rf "$CAPTURE_APP"
  if ! osacompile -o "$CAPTURE_APP" "$script"; then
    rm -f "$script"
    fail "Could not build the capture app (osacompile)."
    pause_exit 1
  fi
  rm -f "$script"
  plist="$CAPTURE_APP/Contents/Info.plist"
  plutil -replace CFBundleIdentifier -string "$LABEL" "$plist"
  plutil -replace CFBundleName -string "MMI Live Ingest" "$plist"
  plutil -replace NSMicrophoneUsageDescription -string \
    "MMI Live Ingest sends this Mac's audio input to MMI Live Events." "$plist"
  # A background app: no Dock icon or menu bar.
  plutil -replace LSUIElement -bool true "$plist"
  codesign --force --deep --sign - "$CAPTURE_APP" 2>/dev/null || {
    fail "Could not sign the capture app."
    pause_exit 1
  }
  ok "Built $CAPTURE_APP"
}

# ---------------------------------------------------------------------------------------------
# launchd agent
# (live-ingest.sh runs ffmpeg by name through PATH, so its command line is "ffmpeg -hide_banner ...")

write_agent() {
  mkdir -p "$HOME/Library/LaunchAgents"
  cat >"$PLIST" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<!-- MMI Live Ingest: written by the installer ($PACKAGE_VERSION). Keeps the capture running. -->
<plist version="1.0">
  <dict>
    <key>Label</key>
    <string>$LABEL</string>
    <key>ProgramArguments</key>
    <array>
      <!-- The app runs the capture script under caffeinate, which keeps the Mac from idle-sleeping. -->
      <string>$CAPTURE_APP/Contents/MacOS/applet</string>
    </array>
    <key>EnvironmentVariables</key>
    <dict>
      <key>LIVE_INGEST_CONFIG</key>
      <string>$CONFIG</string>
      <key>PATH</key>
      <string>$BIN_DIR:/usr/bin:/bin</string>
    </dict>
    <key>RunAtLoad</key>
    <true/>
    <key>KeepAlive</key>
    <true/>
    <key>ThrottleInterval</key>
    <integer>10</integer>
    <key>ProcessType</key>
    <string>Interactive</string>
    <key>StandardOutPath</key>
    <string>$LOG</string>
    <key>StandardErrorPath</key>
    <string>$LOG</string>
  </dict>
</plist>
EOF
  plutil -lint "$PLIST" >/dev/null || {
    fail "The launch agent file is invalid."
    pause_exit 1
  }
}

is_loaded() { launchctl print "$DOMAIN/$LABEL" >/dev/null 2>&1; }

stop_agent() {
  if is_loaded; then launchctl bootout "$DOMAIN/$LABEL" 2>/dev/null || launchctl bootout "$DOMAIN" "$PLIST" 2>/dev/null; fi
  # Stopping the app or script does not always stop the FFmpeg it started; stop them all.
  pkill -f "$CAPTURE_APP/Contents/MacOS/applet" 2>/dev/null || true
  pkill -f "$APP_DIR/live-ingest.sh" 2>/dev/null || true
  pkill -f 'ffmpeg -hide_banner -loglevel warning' 2>/dev/null || true
  sleep 1
}

start_agent() {
  stop_agent
  # Keep the log from growing without bound: start a new one when it passes 10 MB.
  if [ -f "$LOG" ] && [ "$(stat -f %z "$LOG")" -gt 10485760 ]; then mv -f "$LOG" "$LOG.1"; fi
  echo "=== started $(date '+%Y-%m-%d %H:%M:%S') ($PACKAGE_VERSION)" >>"$LOG"
  launchctl bootstrap "$DOMAIN" "$PLIST" || {
    fail "Could not start the capture (launchctl bootstrap failed)."
    pause_exit 1
  }
  ok "Capture started. It starts again by itself after a restart or a crash."
}

# The first time the app opens the input, macOS asks for microphone access. The capture is
# restarted afterwards so it opens the input with the permission.
grant_microphone() {
  echo
  bold "Microphone access"
  info "macOS may now ask: \"MMI Live Ingest\" would like to access the microphone."
  info "Click OK (or Allow). If it does not ask, it already has access."
  info "Check it in System Settings > Privacy & Security > Microphone: MMI Live Ingest must be on."
  read -r -p "  Press Return when done. " _ || true
  start_agent
}

# ---------------------------------------------------------------------------------------------
# Status

status() {
  echo
  bold "Status"
  if is_loaded; then ok "The capture agent is loaded."; else warn "The capture agent is not running."; fi
  if pgrep -f 'ffmpeg -hide_banner -loglevel warning' >/dev/null 2>&1; then ok "FFmpeg is running."; else warn "FFmpeg is not running."; fi
  info "Sending to: $(config_value LIVE_INGEST_URL)"
  info "Audio input: $(config_value AUDIO_DEVICE)"
  info "Log: $LOG"
  if [ -f "$LOG" ]; then
    echo
    info "Last lines of the log:"
    tail -8 "$LOG" | sed 's/^/    /'
  fi
  echo
  info "The live source's 'Last audio' time in the MMI Editor (Content Configuration > Live Sources)"
  info "shows whether MMI receives the audio."
}

# The log written since the capture was last started.
current_log() {
  awk '/^=== started/ {buf=""} {buf=buf $0 "\n"} END {printf "%s", buf}' "$LOG" 2>/dev/null
}

# Watches the log for a few seconds after starting and reports the common problems.
check_running() {
  local _
  echo
  info "Checking the capture for 15 seconds..."
  for _ in 1 2 3 4 5; do
    sleep 3
    if current_log | grep -qE 'HTTP error 401|401 Unauthorized'; then
      fail "The server rejected the key. Run this installer again and enter the current key."
      return 1
    fi
  done
  if current_log | grep -qiE 'Input/output error|not authorized|permission'; then
    warn "FFmpeg could not open the audio input. Allow microphone access in System Settings >"
    warn "Privacy & Security > Microphone, then choose Restart in this installer."
    return 1
  fi
  if pgrep -f 'ffmpeg -hide_banner -loglevel warning' >/dev/null 2>&1; then
    ok "FFmpeg is capturing and sending audio."
  else
    warn "FFmpeg is not running yet. Check the log: $LOG"
  fi
}

uninstall() {
  read -r -p "  Remove MMI Live Ingest from this Mac (the configuration and key too)? [y/N] " answer
  case "$answer" in [Yy]*) ;; *) return ;; esac
  stop_agent
  rm -f "$PLIST"
  rm -rf "$APP_DIR"
  ok "Removed. The log is kept in $LOG_DIR."
}

# ---------------------------------------------------------------------------------------------

clear 2>/dev/null || true
bold "MMI Live Ingest ($PACKAGE_VERSION)"
info "Streams this Mac's audio input to MMI Live Events."
echo
check_mac

if [ -f "$CONFIG" ] && [ -f "$PLIST" ]; then
  status
  echo
  bold "What would you like to do?"
  info "1) Change the configuration (environment, key, audio input)"
  info "2) Update the installed files from this package and restart"
  info "3) Restart the capture"
  info "4) Stop the capture"
  info "5) Uninstall"
  info "Return) Close"
  read -r -p "  Choose: " action
  case "$action" in
    1) configure && start_agent && check_running ;;
    2) install_files && create_app && write_agent && start_agent && grant_microphone && check_running ;;
    3) start_agent && check_running ;;
    4)
      stop_agent
      ok "Stopped. It starts again after a restart of the Mac unless you uninstall it."
      ;;
    5) uninstall ;;
    *) ;;
  esac
  pause_exit 0
fi

install_files
configure
create_app
write_agent
start_agent
grant_microphone
check_running
echo
bold "Done."
info "Keep this Mac on, logged in as $(id -un), and connected to the audio feed."
info "Energy settings: turn off sleep and turn on 'Start up automatically after a power failure'."
info "To check, change or remove the capture later, open this installer again."
pause_exit 0
