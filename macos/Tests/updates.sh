#!/bin/bash
# Installs an update from a local copy of GitHub Releases, and checks that a changed image is refused.
# It uses a temporary signing key and a temporary folder, so no release or installed app is touched.
set -euo pipefail
cd "$(dirname "$0")/.."
if pgrep -f "LocalSend.app/Contents/MacOS/LocalSend" >/dev/null; then echo "Quit LocalSend first." >&2; exit 1; fi

work="$(mktemp -d)"
work="$(cd "$work" && pwd -P)"
app="$work/Applications/LocalSend.app"
pid="" server=""
stop() { if [[ -n "$pid" ]]; then kill "$pid" 2>/dev/null || true; pid=""; fi; }
trap 'stop; [[ -z "$server" ]] || { kill "$server"; wait "$server" 2>/dev/null; } || true; rm -rf "$work"' EXIT
port="${UPDATE_TEST_PORT:-8765}"

openssl genpkey -algorithm ed25519 -outform DER -out "$work/key.der" 2>/dev/null
tail -c 32 "$work/key.der" | base64 > "$work/key"
SPARKLE_PUBLIC_KEY="$(openssl pkey -inform DER -in "$work/key.der" -pubout -outform DER | tail -c 32 | base64)"
export SPARKLE_PUBLIC_KEY SPARKLE_KEY_FILE="$work/key" UPDATE_TEST_SERVER="http://127.0.0.1:$port" RELEASE_OUTPUT="$work/built" VERSIONS_FILE="$work/versions.md"
printf '## 1.0.1\n\n- A **test** update.\n\n## 1.0\n\n- The first version.\n' > "$VERSIONS_FILE"
builds=()
for version in 1.0 1.0.1; do ./build.sh --release --version "$version" >"$work/build-$version.log" 2>&1 & builds+=($!); done
for build in "${builds[@]}"; do wait "$build" || { tail -n 20 "$work"/build-*.log >&2; exit 1; }; done

mkdir -p "$work/web/releases/download" "$work/Applications" "$work/volume"
mv "$RELEASE_OUTPUT/1.0.1" "$work/web/releases/download/1.0.1"
# A newer release with only Windows files has to be skipped.
cat > "$work/web/api" <<JSON
[{"tag_name": "1.0.2", "draft": false, "prerelease": false, "assets": [{"name": "LocalSend-1.0.2-Setup-x64.exe"}]},
 {"tag_name": "1.0.1", "draft": false, "prerelease": false, "body": "- A **test** update.", "published_at": "2026-01-02T00:00:00Z",
  "assets": [{"name": "appcast.xml"}, {"name": "LocalSend-1.0.1-macOS.dmg"}]},
 {"tag_name": "0.9", "draft": false, "prerelease": false, "body": "- An earlier version.", "published_at": "2026-01-01T00:00:00Z",
  "assets": [{"name": "appcast.xml"}, {"name": "LocalSend-0.9.0-macOS.dmg"}]}]
JSON
cat > "$work/server.py" <<'PYTHON'
import functools, http.server, sys
class Handler(http.server.SimpleHTTPRequestHandler):
    def end_headers(self):
        self.send_header("Cache-Control", "no-store")
        super().end_headers()
http.server.ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1])), functools.partial(Handler, directory=sys.argv[2])).serve_forever()
PYTHON
python3 "$work/server.py" "$port" "$work/web" 2>>"$work/server.log" &
server=$!

install() {
    rm -rf "$app"
    hdiutil attach -quiet -nobrowse -readonly -mountpoint "$work/volume" "$RELEASE_OUTPUT/1.0.0/LocalSend-1.0.0-macOS.dmg"
    ditto "$work/volume/LocalSend.app" "$app"
    hdiutil detach -quiet "$work/volume"
}
installed() { /usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$app/Contents/Info.plist"; }
start() {
    open -g -n "$app"
    for _ in {1..20}; do pid="$(pgrep -f "$app/Contents/MacOS/LocalSend" || true)"; [[ -z "$pid" ]] || return 0; sleep 0.5; done
    echo "LocalSend did not start." >&2; exit 1
}
# Waits until the image is downloaded and prepared. Sparkle installs it once the app has quit.
update() {
    : > "$work/server.log"
    start
    for _ in {1..40}; do grep -q "GET .*LocalSend-1.0.1-macOS.dmg" "$work/server.log" && break; sleep 0.5; done
    grep -q "GET .*LocalSend-1.0.1-macOS.dmg" "$work/server.log" || { echo "The update was not downloaded." >&2; cat "$work/server.log" >&2; log show --last 1m --style compact --predicate "process == \"LocalSend\" AND category == \"updates\" OR process == \"Autoupdate\"" | cut -c1-240 >&2; exit 1; }
    sleep 5
    stop
    for _ in {1..16}; do [[ "$(installed 2>/dev/null)" == 1.0.1 ]] && return; sleep 0.5; done
}

install
if [[ "${1:-}" == --manual ]]; then
    start
    echo "LocalSend 1.0 runs from $app. Quit it to stop."
    while pgrep -f "$app/Contents/MacOS/LocalSend" >/dev/null; do sleep 1; done
    sleep 3; echo "Installed version: $(installed)"
    exit
fi
update
[[ "$(installed)" == 1.0.1 ]] || { echo "The update was not installed." >&2; exit 1; }
codesign --verify --deep --strict "$app"
echo "The update was installed."

install
printf 'x' | dd of="$work/web/releases/download/1.0.1/LocalSend-1.0.1-macOS.dmg" bs=1 seek=100000 conv=notrunc 2>/dev/null
update
[[ "$(installed)" == 1.0 ]] || { echo "A changed image was installed." >&2; exit 1; }
echo "The changed image was refused."
