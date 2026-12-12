#!/bin/bash
# MMI Live Ingest for older macOS (10.7 Lion to 11 Big Sur) - installer and control panel.
#
# Double-click this file in Finder (or run: bash "Install MMI Live Ingest (older macOS).command").
# macOS 12 and later: use the standard MMI Live Ingest package instead.
#
# Older macOS cannot reach MMI with its own HTTPS (TLS) libraries, and the FFmpeg that builds there
# has no macOS audio input on Lion. So this installs MacPorts (bundled) and from it FFmpeg, sox and a
# current curl; sox records the input through Core Audio and FFmpeg encodes and uploads it.
#
# MacPorts installs system-wide under /opt/local and needs an administrator password. The capture
# itself is installed for the current user:
#   ~/Library/Application Support/MMI Live Ingest   the capture script and the configuration
#   ~/Library/Logs/MMI Live Ingest                  the capture log
#   ~/Library/LaunchAgents/ca.bcgov.mmi.live-ingest.plist  keeps the capture running
#
# Written for the macOS system Bash (3.2) and the tools of OS X 10.7.
set -u

PACKAGE_VERSION="@PACKAGE_VERSION@"
LABEL="ca.bcgov.mmi.live-ingest"
PACKAGE_DIR="$(cd "$(dirname "$0")" && pwd)"
APP_DIR="$HOME/Library/Application Support/MMI Live Ingest"
CONFIG="$APP_DIR/live-ingest.conf"
LOG_DIR="$HOME/Library/Logs/MMI Live Ingest"
LOG="$LOG_DIR/live-ingest.log"
PLIST="$HOME/Library/LaunchAgents/$LABEL.plist"
# The capture runs inside this small app so macOS 10.14+ can ask for, and remember, microphone
# access; a background job that is not an app records silence there. Harmless on 10.7 to 10.13.
CAPTURE_APP="$APP_DIR/MMI Live Ingest.app"
PORT=/opt/local/bin/port
# What the capture's processes look like in ps (live-ingest.sh runs them by name through PATH).
FFMPEG_PS="ffmpeg -hide_banner -loglevel warning"
SOX_PS="sox -q -t coreaudio"
FFMPEG=/opt/local/bin/ffmpeg
SOX=/opt/local/bin/sox
CURL=/opt/local/bin/curl

URL_PROD="https://tno.apps.silver.devops.gov.bc.ca/api/live/ingest"
URL_TEST="https://tno-test.apps.silver.devops.gov.bc.ca/api/live/ingest"
URL_DEV="https://tno-dev.apps.silver.devops.gov.bc.ca/api/live/ingest"

bold() { printf '\033[1m%s\033[0m\n' "$*"; }
info() { printf '  %s\n' "$*"; }
ok() { printf '  \033[32m+\033[0m %s\n' "$*"; }
warn() { printf '  \033[33m!\033[0m %s\n' "$*"; }
fail() { printf '  \033[31mx\033[0m %s\n' "$*"; }
pause_exit() {
  echo
  read -r -p "Press Return to close this window." _ || true
  exit "${1:-0}"
}
ask_yes() {
  local answer
  read -r -p "  $1 [y/N] " answer
  case "$answer" in [Yy]*) return 0 ;; *) return 1 ;; esac
}
# The pids of running processes whose command line contains $1 (OS X 10.7 has no pgrep).
# shellcheck disable=SC2009 # pgrep does not exist on OS X 10.7
pids_of() { ps -axo pid=,command= | grep -F -- "$1" | grep -v grep | awk '{print $1}'; }

# ---------------------------------------------------------------------------------------------
# Checks

check_mac() {
  if [ "$(uname -s)" != "Darwin" ]; then
    fail "This installer is for macOS."
    pause_exit 1
  fi
  if [ "$(id -u)" = "0" ]; then
    fail "Do not run this as root (sudo). Run it as the user the Mac Mini logs in with;"
    fail "it asks for an administrator password when it needs one."
    pause_exit 1
  fi
  OS_VERSION=$(sw_vers -productVersion)
  local major minor
  major=$(echo "$OS_VERSION" | cut -d. -f1)
  minor=$(echo "$OS_VERSION" | cut -d. -f2)
  if [ "$major" -eq 10 ] && [ "$minor" -lt 7 ]; then
    fail "macOS $OS_VERSION is too old; this package needs OS X 10.7 (Lion) or later."
    pause_exit 1
  fi
  if [ "$major" -ge 12 ]; then
    warn "macOS $OS_VERSION is supported by the standard MMI Live Ingest package; use that one."
    ask_yes "Continue with this package anyway?" || pause_exit 0
  fi
  # The bundled MacPorts installer for this macOS version.
  case "$major.$minor" in
    10.7*) MACPORTS_PKG="MacPorts-*-10.7-Lion.pkg" ;;
    10.8*) MACPORTS_PKG="MacPorts-*-10.8-MountainLion.pkg" ;;
    10.9*) MACPORTS_PKG="MacPorts-*-10.9-Mavericks.pkg" ;;
    10.10*) MACPORTS_PKG="MacPorts-*-10.10-Yosemite.pkg" ;;
    10.11*) MACPORTS_PKG="MacPorts-*-10.11-ElCapitan.pkg" ;;
    10.12*) MACPORTS_PKG="MacPorts-*-10.12-Sierra.pkg" ;;
    10.13*) MACPORTS_PKG="MacPorts-*-10.13-HighSierra.pkg" ;;
    10.14*) MACPORTS_PKG="MacPorts-*-10.14-Mojave.pkg" ;;
    10.15*) MACPORTS_PKG="MacPorts-*-10.15-Catalina.pkg" ;;
    11.*) MACPORTS_PKG="MacPorts-*-11-BigSur.pkg" ;;
    *) MACPORTS_PKG="" ;;
  esac
  ok "macOS $OS_VERSION"
}

has_command_line_tools() {
  pkgutil --pkg-info=com.apple.pkg.CLTools_Executables >/dev/null 2>&1 ||
    pkgutil --pkg-info=com.apple.pkg.DeveloperToolsCLI >/dev/null 2>&1 ||
    [ -d /Applications/Xcode.app ]
}

check_command_line_tools() {
  bold "Apple Command Line Tools"
  if has_command_line_tools; then
    ok "Installed."
    return
  fi
  warn "MacPorts needs Apple's Command Line Tools, which are not installed."
  case "$OS_VERSION" in
    10.7* | 10.8*)
      info "Download them with an Apple ID from https://developer.apple.com/download/all/"
      info "(search 'Command Line Tools'): for OS X 10.7 'Command Line Tools (OS X Lion) for"
      info "Xcode - April 2013', for 10.8 'Command Line Tools (OS X Mountain Lion) for Xcode'."
      info "Install the .dmg, then open this installer again."
      ;;
    *)
      info "macOS will now offer to install them. Click Install, wait until it finishes,"
      info "then open this installer again."
      xcode-select --install >/dev/null 2>&1 || true
      ;;
  esac
  pause_exit 1
}

# ---------------------------------------------------------------------------------------------
# MacPorts, FFmpeg, sox and curl

install_software() {
  echo
  bold "MacPorts, FFmpeg, sox and curl"
  info "This needs an administrator password, and can take a while: MacPorts downloads"
  info "ready-made packages where it can and builds the rest."
  sudo -v || {
    fail "An administrator password is needed to install MacPorts."
    pause_exit 1
  }
  if [ ! -x "$PORT" ]; then
    local pkg="" candidate
    for candidate in "$PACKAGE_DIR"/macports/$MACPORTS_PKG; do
      [ -f "$candidate" ] && pkg=$(basename "$candidate") && break
    done
    if [ -z "$MACPORTS_PKG" ] || [ -z "$pkg" ]; then
      fail "This package has no MacPorts installer for macOS $OS_VERSION."
      info "Install MacPorts from https://www.macports.org/install.php, then open this again."
      pause_exit 1
    fi
    info "Installing $pkg ..."
    sudo installer -pkg "$PACKAGE_DIR/macports/$pkg" -target / || {
      fail "MacPorts did not install."
      pause_exit 1
    }
    ok "MacPorts installed."
  else
    ok "MacPorts is already installed."
  fi

  info "Updating MacPorts' list of software (port selfupdate) ..."
  if ! sudo "$PORT" -N selfupdate; then
    fail "MacPorts could not update. It uses rsync (TCP port 873) to rsync.macports.org;"
    fail "ask the network administrators to allow it, then open this installer again."
    pause_exit 1
  fi

  info "Installing FFmpeg, sox and curl (port install) ..."
  if ! sudo "$PORT" -N install ffmpeg sox curl curl-ca-bundle; then
    fail "MacPorts could not install the software. The messages above say why."
    pause_exit 1
  fi
  for tool in "$FFMPEG" "$SOX" "$CURL"; do
    [ -x "$tool" ] || {
      fail "$tool is missing after the install."
      pause_exit 1
    }
  done
  ok "FFmpeg $("$FFMPEG" -hide_banner -version | head -1 | awk '{print $3}'), sox $("$SOX" --version 2>&1 | awk '{print $NF}'), $("$CURL" --version | head -1 | awk '{print $1, $2}')"

  mkdir -p "$APP_DIR" "$LOG_DIR"
  chmod 700 "$APP_DIR"
  if ! cp "$PACKAGE_DIR/live-ingest.sh" "$APP_DIR/live-ingest.sh"; then
    fail "Could not copy the capture script to $APP_DIR."
    pause_exit 1
  fi
  chmod 755 "$APP_DIR/live-ingest.sh"
  xattr -d com.apple.quarantine "$APP_DIR/live-ingest.sh" 2>/dev/null || true
  ok "Capture script installed in $APP_DIR"
}

# ---------------------------------------------------------------------------------------------
# Configuration

config_value() {
  [ -f "$CONFIG" ] || return 0
  # Values are written with printf %q; source the file in a subshell to read one back.
  (
    # shellcheck disable=SC1090
    . "$CONFIG"
    eval "printf '%s' \"\${$1:-}\""
  )
}

# check_key <url> <key> - the HTTP status of a test playlist upload (204 accepted, 401 rejected).
# The server checks the key and ignores the playlist; the key never appears in the process list.
check_key() {
  local headers status
  headers=$(mktemp -t mmi)
  chmod 600 "$headers"
  printf 'X-Live-Ingest-Key: %s\n' "$2" >"$headers"
  status=$(printf '#EXTM3U\n' | "$CURL" -s -o /dev/null -w '%{http_code}' --max-time 20 -X PUT \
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
      "") if [ -n "$current" ]; then INGEST_URL=$current; return; fi ;;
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
      2??) ok "The server accepted the key."; return ;;
      401 | 403)
        fail "The server rejected the key, or its live source is disabled. Check it and try again."
        current=""
        ;;
      000)
        warn "Could not reach $INGEST_URL (no network, firewall, proxy or TLS problem)."
        ask_yes "Keep this key anyway?" && return
        ;;
      *)
        warn "The server answered HTTP $status."
        ask_yes "Keep this key anyway?" && return
        ;;
    esac
  done
}

# The Core Audio devices sox reports, one name per line (inputs and outputs; sox does not say which).
list_audio_devices() {
  "$SOX" -V4 -n -t coreaudio "mmi-list-devices" 2>&1 |
    sed -n 's/.*Found Audio Device "\(.*\)".*/\1/p' | awk '!seen[$0]++'
}

choose_device() {
  local current devices count choice
  current=$(config_value SOX_DEVICE)
  echo
  bold "Audio input"
  info "Connect the feed (mixer or line out) to the Mac before choosing."
  devices=$(list_audio_devices)
  count=0
  if [ -n "$devices" ]; then
    count=$(printf '%s\n' "$devices" | wc -l | tr -d ' ')
    printf '%s\n' "$devices" | awk '{printf "    %d) %s\n", NR, $0}'
  fi
  info "d) The Mac's default input (System Preferences > Sound > Input)"
  info "n) Type a device name"
  [ -n "$current" ] && info "Return) keep the current input: $current"
  while true; do
    read -r -p "  Choose an input: " choice
    case "$choice" in
      "") if [ -n "$current" ]; then SOX_DEVICE=$current; break; fi ;;
      d | D) SOX_DEVICE=default; break ;;
      n | N)
        read -r -p "  Device name: " SOX_DEVICE
        [ -n "$SOX_DEVICE" ] && break
        ;;
      *)
        if echo "$choice" | grep -qE '^[0-9]+$' && [ "$choice" -ge 1 ] && [ "$choice" -le "$count" ]; then
          SOX_DEVICE=$(printf '%s\n' "$devices" | sed -n "${choice}p")
          break
        fi
        warn "Choose one of the options listed."
        ;;
    esac
  done
  ok "Using input: $SOX_DEVICE"
}

# Records five seconds from the input and reports the level.
test_audio() {
  local output peak
  echo
  bold "Testing the audio input (5 seconds)"
  info "If macOS asks to allow microphone access, click OK."
  output=$("$SOX" -t coreaudio "$SOX_DEVICE" -n trim 0 5 stat 2>&1)
  peak=$(printf '%s\n' "$output" | awk -F: '/^Maximum amplitude/ {gsub(/ /, "", $2); print $2}')
  if [ -z "$peak" ]; then
    fail "Could not record from \"$SOX_DEVICE\"."
    printf '%s\n' "$output" | tail -3 | sed 's/^/    /'
    info "It may be an output device; choose another input."
    return 1
  fi
  if awk -v p="$peak" 'BEGIN { exit !(p < 0.001) }'; then
    warn "The input is silent (peak $peak). Check the cable, the mixer output and the input chosen."
  else
    ok "Audio received (peak level $peak of 1.0)."
  fi
  return 0
}

write_config() {
  local tmp
  tmp=$(mktemp -t mmi)
  chmod 600 "$tmp"
  {
    echo "# MMI Live Ingest configuration, written by the installer on $(date '+%Y-%m-%d %H:%M')."
    echo "# Run the installer again to change it. Keep this file private: it holds the ingest key."
    printf 'LIVE_INGEST_URL=%q\n' "$INGEST_URL"
    printf 'LIVE_INGEST_KEY=%q\n' "$INGEST_KEY"
    printf 'SOX_DEVICE=%q\n' "$SOX_DEVICE"
    echo "SEGMENT_SECONDS=2"
  } >"$tmp"
  mv -f "$tmp" "$CONFIG"
  ok "Configuration saved."
}

# Checks that FFmpeg itself (not just curl) can open an HTTPS connection to MMI: the two use
# different TLS libraries and certificate stores. The health endpoint is not media, so FFmpeg
# reports invalid data once connected; a TLS or network failure is reported differently.
check_ffmpeg_https() {
  local health output
  health="${INGEST_URL%/live/ingest}/health"
  output=$("$FFMPEG" -hide_banner -v error -rw_timeout 20000000 -i "$health" -f null - 2>&1)
  if printf '%s\n' "$output" | grep -qiE 'certificate|ssl|tls|handshake|gnutls'; then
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
  check_ffmpeg_https || { ask_yes "Continue anyway?" || pause_exit 1; }
  choose_key
  while true; do
    choose_device
    test_audio && break
    ask_yes "Use this input anyway?" && break
  done
  write_config
}

# Optional: keep the Mac awake and start it after a power failure (needs the administrator password).
configure_power() {
  echo
  bold "Sleep and power"
  info "The capture stops while the Mac sleeps."
  if ask_yes "Turn off system sleep and start up automatically after a power failure?"; then
    if sudo pmset -a sleep 0 && sudo pmset -a autorestart 1; then
      ok "Sleep is off; the Mac starts again after a power failure."
    else
      warn "Could not change the power settings; set them in System Preferences > Energy Saver."
    fi
  else
    info "Set them in System Preferences > Energy Saver."
  fi
}

# ---------------------------------------------------------------------------------------------
# The capture app

# Builds "MMI Live Ingest.app", an AppleScript applet that runs the capture script. Uses only
# tools that exist on OS X 10.7: osacompile, PlistBuddy, codesign without --deep.
create_app() {
  local script plist command keepawake=""
  # caffeinate (10.8+) keeps the Mac from idle-sleeping while capturing; on 10.7 use pmset settings.
  [ -x /usr/bin/caffeinate ] && keepawake="/usr/bin/caffeinate -i "
  command="${keepawake}/usr/bin/env LIVE_INGEST_CONFIG='$CONFIG' PATH='/opt/local/bin:/usr/bin:/bin'"
  command="$command /bin/bash '$APP_DIR/live-ingest.sh' >> '$LOG' 2>&1"
  script=$(mktemp -t mmi)
  printf 'do shell script "%s"\n' "$command" >"$script"
  rm -rf "$CAPTURE_APP"
  if ! osacompile -o "$CAPTURE_APP" "$script"; then
    rm -f "$script"
    fail "Could not build the capture app (osacompile)."
    pause_exit 1
  fi
  rm -f "$script"
  plist="$CAPTURE_APP/Contents/Info.plist"
  set_plist "$plist" CFBundleIdentifier string "$LABEL"
  set_plist "$plist" CFBundleName string "MMI Live Ingest"
  set_plist "$plist" NSMicrophoneUsageDescription string "MMI Live Ingest sends this Mac's audio input to MMI Live Events."
  set_plist "$plist" LSUIElement bool true
  # An ad-hoc signature lets macOS 10.14+ remember the microphone permission for the app.
  if ! codesign --force --sign - "$CAPTURE_APP" 2>/dev/null; then
    if mic_permission_needed; then
      fail "Could not sign the capture app."
      pause_exit 1
    fi
  fi
  ok "Built $CAPTURE_APP"
}

# set_plist <file> <key> <type> <value> - replaces a key with PlistBuddy (present on every macOS).
set_plist() {
  /usr/libexec/PlistBuddy -c "Delete :$2" "$1" >/dev/null 2>&1 || true
  /usr/libexec/PlistBuddy -c "Add :$2 $3 $4" "$1" >/dev/null
}

# macOS 10.14 (Mojave) and later ask before an app may use the microphone.
mic_permission_needed() {
  local major minor
  major=$(echo "$OS_VERSION" | cut -d. -f1)
  minor=$(echo "$OS_VERSION" | cut -d. -f2)
  [ "$major" -ge 11 ] || { [ "$major" -eq 10 ] && [ "$minor" -ge 14 ]; }
}

# The first time the app records, macOS 10.14+ asks for microphone access; the capture is restarted
# afterwards so it opens the input with the permission.
grant_microphone() {
  mic_permission_needed || return 0
  echo
  bold "Microphone access"
  info "macOS may now ask: \"MMI Live Ingest\" would like to access the microphone. Click OK."
  info "If it does not ask, check System Preferences > Security & Privacy > Privacy > Microphone:"
  info "MMI Live Ingest must be ticked."
  read -r -p "  Press Return when done. " _ || true
  start_agent
}

# ---------------------------------------------------------------------------------------------
# launchd agent

write_agent() {
  mkdir -p "$HOME/Library/LaunchAgents"
  cat >"$PLIST" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<!-- MMI Live Ingest (older macOS): written by the installer ($PACKAGE_VERSION). Keeps the capture running. -->
<plist version="1.0">
  <dict>
    <key>Label</key>
    <string>$LABEL</string>
    <key>ProgramArguments</key>
    <array>
      <string>$CAPTURE_APP/Contents/MacOS/applet</string>
    </array>
    <key>EnvironmentVariables</key>
    <dict>
      <key>LIVE_INGEST_CONFIG</key>
      <string>$CONFIG</string>
      <key>PATH</key>
      <string>/opt/local/bin:/usr/bin:/bin</string>
    </dict>
    <key>RunAtLoad</key>
    <true/>
    <key>KeepAlive</key>
    <true/>
    <key>ThrottleInterval</key>
    <integer>10</integer>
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

is_loaded() { launchctl list 2>/dev/null | awk '{print $3}' | grep -qx "$LABEL"; }

stop_agent() {
  if is_loaded; then launchctl unload -w "$PLIST" 2>/dev/null || true; fi
  # Stopping the app or script does not always stop the sox and FFmpeg it started; stop them all.
  local pid
  for pid in $(pids_of "$CAPTURE_APP/Contents/MacOS/applet") $(pids_of "$APP_DIR/live-ingest.sh") \
    $(pids_of "$FFMPEG_PS") $(pids_of "$SOX_PS"); do
    kill "$pid" 2>/dev/null || true
  done
  sleep 1
}

start_agent() {
  stop_agent
  if [ -f "$LOG" ] && [ "$(stat -f %z "$LOG")" -gt 10485760 ]; then mv -f "$LOG" "$LOG.1"; fi
  echo "=== started $(date '+%Y-%m-%d %H:%M:%S') ($PACKAGE_VERSION)" >>"$LOG"
  launchctl load -w "$PLIST" || {
    fail "Could not start the capture (launchctl load failed)."
    pause_exit 1
  }
  ok "Capture started. It starts again by itself after a restart or a crash."
}

current_log() {
  awk '/^=== started/ {buf=""} {buf=buf $0 "\n"} END {printf "%s", buf}' "$LOG" 2>/dev/null
}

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
  if current_log | grep -qiE "can't open input device|no default audio device|coreaudio.*error|not authorized"; then
    warn "sox could not open the audio input. Check the input (run this installer again and"
    warn "choose 'Change the configuration'), and on macOS 10.14 or later allow microphone"
    warn "access in System Preferences > Security & Privacy > Privacy > Microphone."
    return 1
  fi
  if [ -n "$(pids_of "$FFMPEG_PS")" ] && [ -n "$(pids_of "$SOX_PS")" ]; then
    ok "sox is recording and FFmpeg is sending the audio."
  else
    warn "The capture is not running yet. Check the log: $LOG"
  fi
}

status() {
  echo
  bold "Status"
  if is_loaded; then ok "The capture agent is loaded."; else warn "The capture agent is not running."; fi
  if [ -n "$(pids_of "$FFMPEG_PS")" ]; then ok "FFmpeg is running."; else warn "FFmpeg is not running."; fi
  if [ -n "$(pids_of "$SOX_PS")" ]; then ok "sox is recording."; else warn "sox is not running."; fi
  info "Sending to: $(config_value LIVE_INGEST_URL)"
  info "Audio input: $(config_value SOX_DEVICE)"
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

uninstall() {
  ask_yes "Remove MMI Live Ingest from this Mac (the configuration and key too)?" || return
  stop_agent
  rm -f "$PLIST"
  rm -rf "$APP_DIR"
  ok "Removed. The log is kept in $LOG_DIR. MacPorts and its software stay installed;"
  info "to remove them too, see https://guide.macports.org/#installing.macports.uninstalling"
}

update_software() {
  sudo -v || return 1
  sudo "$PORT" -N selfupdate && sudo "$PORT" -N upgrade outdated
  ok "MacPorts software is up to date."
}

# ---------------------------------------------------------------------------------------------

clear 2>/dev/null || true
bold "MMI Live Ingest for older macOS ($PACKAGE_VERSION)"
info "Streams this Mac's audio input to MMI Live Events."
echo
check_mac

if [ -f "$CONFIG" ] && [ -f "$PLIST" ]; then
  status
  echo
  bold "What would you like to do?"
  info "1) Change the configuration (environment, key, audio input)"
  info "2) Update the capture script and MacPorts software, then restart"
  info "3) Restart the capture"
  info "4) Stop the capture"
  info "5) Uninstall"
  info "Return) Close"
  read -r -p "  Choose: " action
  case "$action" in
    1) configure && start_agent && check_running ;;
    2)
      cp "$PACKAGE_DIR/live-ingest.sh" "$APP_DIR/live-ingest.sh" && chmod 755 "$APP_DIR/live-ingest.sh"
      update_software
      create_app && write_agent && start_agent && grant_microphone && check_running
      ;;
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

check_command_line_tools
install_software
configure
configure_power
create_app
write_agent
start_agent
grant_microphone
check_running
echo
bold "Done."
info "Keep this Mac on, logged in as $(id -un), and connected to the audio feed."
info "Turn on automatic login for this user in System Preferences > Users & Groups."
info "To check, change or remove the capture later, open this installer again."
info "Note: macOS $OS_VERSION no longer receives security updates from Apple."
pause_exit 0
