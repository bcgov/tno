#!/bin/bash
# Builds the capture package for older Macs (OS X 10.7 Lion to macOS 11 Big Sur): a zip with a
# double-clickable installer, the capture script, a README and the MacPorts installers for each of
# those macOS versions. FFmpeg, sox and curl are installed from MacPorts on the Mac itself.
#
# Usage: build-package.sh [output directory]    (default: dist/live-ingest at the repository root)
#
# The MacPorts installers are downloaded from the MacPorts GitHub release and checked against the
# pinned SHA-256 values below (from MacPorts' MacPorts-<version>.chk.txt). To update MacPorts,
# change MACPORTS_VERSION and every hash.
#
# Needs: bash, curl, zip, sha256sum or shasum. Runs on Linux or macOS.
set -euo pipefail

MACPORTS_VERSION="2.12.7"
MACPORTS_PKGS=(
  "10.7-Lion 1dd2c1403d8b7bc2db2dbd089dc8ab4e4bed26a017a103306cc6c8d23943dfaf"
  "10.8-MountainLion 021a90d6de4546badb235dc8b589a875544847866ba0d4c33d389e0d8d0939e2"
  "10.9-Mavericks 91edc6dc94289c3f4f137e5f4fecb4f1316767c6954ef621745aa801f0eae356"
  "10.10-Yosemite b3cfb70a0e92dd830bd95f46c9d18d145502fb686885d11ca3573154a1a7fc7c"
  "10.11-ElCapitan 7fd28ea9d8047b74a6dfe02ba92e150d5ece9d89465b4ac2d0fc8b79596bef24"
  "10.12-Sierra d0706f41e6086771666be4e7d23477019fdac16ecd824e7c758b936d4bc1ef31"
  "10.13-HighSierra 42f9e7fb4e4d1585b7e1718a63213c9c453e71fb9e05881fb7e8bf62a6663112"
  "10.14-Mojave 69615c7bf42f41a6a21b0c72a359a96dbad0c9868b3e195cad8f3c24b3ee324b"
  "10.15-Catalina f3c881950d46e59db235117942cf74df6949e0b0b0a6cc938dcf2fba2a55cf72"
  "11-BigSur eb9de14da8fccf92730b8fe3bb6a71e34ad19b72778c70b109532ed5bfd665b7"
)

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$HERE/../../../.." && pwd)"
OUT="${1:-$REPO_ROOT/dist/live-ingest}"
COMMIT=$(git -C "$REPO_ROOT" rev-parse --short=9 HEAD 2>/dev/null || echo unknown)
VERSION="$(date +%Y.%m.%d)-$COMMIT"
NAME="MMI-Live-Ingest-Older-Mac"

sha256() {
  if command -v sha256sum >/dev/null; then sha256sum "$1" | awk '{print $1}'; else shasum -a 256 "$1" | awk '{print $1}'; fi
}

WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
STAGE="$WORK/$NAME"
mkdir -p "$STAGE/macports"

for entry in "${MACPORTS_PKGS[@]}"; do
  os=${entry%% *}
  hash=${entry##* }
  file="MacPorts-$MACPORTS_VERSION-$os.pkg"
  echo "MacPorts $MACPORTS_VERSION for $os"
  curl -fsSL "https://github.com/macports/macports-base/releases/download/v$MACPORTS_VERSION/$file" -o "$STAGE/macports/$file"
  [ "$(sha256 "$STAGE/macports/$file")" = "$hash" ] || { echo "ERROR: $file does not match its pinned SHA-256." >&2; exit 1; }
done

sed -e "s/@PACKAGE_VERSION@/$VERSION/" "$HERE/install.command" >"$STAGE/Install MMI Live Ingest (older macOS).command"
grep -q '@[A-Z_0-9]*@' "$STAGE/Install MMI Live Ingest (older macOS).command" && { echo "ERROR: an installer placeholder was not replaced." >&2; exit 1; }
chmod 755 "$STAGE/Install MMI Live Ingest (older macOS).command"
cp "$HERE/../live-ingest.sh" "$STAGE/live-ingest.sh"
chmod 755 "$STAGE/live-ingest.sh"
cp "$HERE/README.txt" "$STAGE/README.txt"
cat >"$STAGE/macports/NOTICE.txt" <<EOF
MacPorts $MACPORTS_VERSION installers (https://www.macports.org), unmodified, from
https://github.com/macports/macports-base/releases/tag/v$MACPORTS_VERSION
MacPorts is distributed under the 3-clause BSD licence. The software the installer adds from
MacPorts (FFmpeg, sox, curl and their libraries) is downloaded by MacPorts on the Mac, under each
project's own licence; FFmpeg and sox are GPL.
EOF

mkdir -p "$OUT"
ZIP="$OUT/$NAME-$VERSION.zip"
rm -f "$ZIP"
(cd "$WORK" && zip -qry "$ZIP" "$NAME")
echo
echo "Built $ZIP ($(du -h "$ZIP" | awk '{print $1}'))"
echo "SHA-256: $(sha256 "$ZIP")"
