#!/bin/bash
# Builds the Mac Mini capture package handed to the client: a zip with a double-clickable installer,
# the capture script, FFmpeg for Apple Silicon and Intel, a README and the FFmpeg licence.
#
# Usage: build-package.sh [output directory]    (default: dist/live-ingest at the repository root)
#
# FFmpeg comes from Martin Riedl's build server (https://ffmpeg.martin-riedl.de): static release
# builds signed with his Apple Developer ID (team KU3N25YGLU), macOS 12 or later. They are
# downloaded from pinned URLs and checked against pinned SHA-256 values, so the package always
# contains exactly these binaries. To update FFmpeg, change the URLs and all four hashes.
#
# Needs: bash, curl, unzip, zip, sha256sum or shasum. Runs on Linux or macOS.
set -euo pipefail

FFMPEG_VERSION="9.1"
ARM64_URL="https://ffmpeg.martin-riedl.de/download/macos/arm64/1795207104_9.1/ffmpeg.zip"
ARM64_ZIP_SHA="1f66e9a690a7f1c9e60b012379f8869c11818d1797f45b21dbb2f2564ba61ae1"
ARM64_BIN_SHA="bc18dd239c4e699e080f0d92d3707004a160da54e12f8d4946e4145080143d40"
X86_64_URL="https://ffmpeg.martin-riedl.de/download/macos/amd64/1795212433_9.1/ffmpeg.zip"
X86_64_ZIP_SHA="35b3d82cccc2c1d644d49d15f5e57eb913a08ef68f798042c90eecec62c51f1e"
X86_64_BIN_SHA="1d6e304464619a50c36dfc9a6a2f08bc124cef7f7901fa66158b9d5df1da9be2"

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$HERE/../../../.." && pwd)"
OUT="${1:-$REPO_ROOT/dist/live-ingest}"
COMMIT=$(git -C "$REPO_ROOT" rev-parse --short=9 HEAD 2>/dev/null || echo unknown)
VERSION="$(date +%Y.%m.%d)-$COMMIT"
NAME="MMI-Live-Ingest"

sha256() {
  if command -v sha256sum >/dev/null; then sha256sum "$1" | awk '{print $1}'; else shasum -a 256 "$1" | awk '{print $1}'; fi
}

# fetch <arch> <url> <zip sha> <binary sha> <destination dir>
fetch() {
  local arch=$1 url=$2 zip_sha=$3 bin_sha=$4 dest=$5 cache="$WORK/$1.zip"
  echo "FFmpeg $FFMPEG_VERSION for $arch"
  curl -fsSL "$url" -o "$cache"
  [ "$(sha256 "$cache")" = "$zip_sha" ] || { echo "ERROR: $url does not match its pinned SHA-256." >&2; exit 1; }
  mkdir -p "$dest"
  unzip -q -o "$cache" ffmpeg -d "$dest"
  [ "$(sha256 "$dest/ffmpeg")" = "$bin_sha" ] || { echo "ERROR: the $arch ffmpeg binary does not match its pinned SHA-256." >&2; exit 1; }
  chmod 755 "$dest/ffmpeg"
}

WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
STAGE="$WORK/$NAME"
mkdir -p "$STAGE/ffmpeg" "$STAGE/licenses"

fetch arm64 "$ARM64_URL" "$ARM64_ZIP_SHA" "$ARM64_BIN_SHA" "$STAGE/ffmpeg/arm64"
fetch x86_64 "$X86_64_URL" "$X86_64_ZIP_SHA" "$X86_64_BIN_SHA" "$STAGE/ffmpeg/x86_64"

# The installer, with this build's version and the binaries' hashes filled in.
sed -e "s/@PACKAGE_VERSION@/$VERSION/" -e "s/@SHA_ARM64@/$ARM64_BIN_SHA/" -e "s/@SHA_X86_64@/$X86_64_BIN_SHA/" \
  "$HERE/install.command" >"$STAGE/Install MMI Live Ingest.command"
grep -q '@[A-Z_0-9]*@' "$STAGE/Install MMI Live Ingest.command" && { echo "ERROR: an installer placeholder was not replaced." >&2; exit 1; }
chmod 755 "$STAGE/Install MMI Live Ingest.command"
cp "$HERE/../live-ingest.sh" "$STAGE/live-ingest.sh"
chmod 755 "$STAGE/live-ingest.sh"
cp "$HERE/README.txt" "$STAGE/README.txt"

# FFmpeg is GPL version 3 in these builds: ship the licence and say where the source is.
curl -fsSL "https://www.gnu.org/licenses/gpl-3.0.txt" -o "$STAGE/licenses/FFmpeg-GPL-3.0.txt"
cat >"$STAGE/licenses/FFmpeg-NOTICE.txt" <<EOF
This package includes FFmpeg $FFMPEG_VERSION (https://ffmpeg.org), built by Martin Riedl
(https://ffmpeg.martin-riedl.de) with --enable-gpl --enable-version3. It is licensed under the
GNU General Public License version 3 (FFmpeg-GPL-3.0.txt). FFmpeg is unmodified.

Corresponding source:
  FFmpeg $FFMPEG_VERSION:  https://ffmpeg.org/releases/ffmpeg-$FFMPEG_VERSION.tar.xz
  Build scripts and the versions of every bundled library:
                     https://ffmpeg.martin-riedl.de (build details for each download)
  Apple Silicon build: $ARM64_URL
  Intel build:         $X86_64_URL
A copy of the source is also available on request from the party that gave you this package.
EOF

mkdir -p "$OUT"
ZIP="$OUT/$NAME-$VERSION.zip"
rm -f "$ZIP"
(cd "$WORK" && zip -qry "$ZIP" "$NAME")
echo
echo "Built $ZIP ($(du -h "$ZIP" | awk '{print $1}'))"
echo "SHA-256: $(sha256 "$ZIP")"
