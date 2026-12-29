#!/bin/bash
# Builds LocalSend.app without an Xcode project. The result is in .build.
# With --release it makes the two files for a GitHub release: the disk image and the signed update feed.
set -euo pipefail

cd "$(dirname "$0")"
root="$(cd .. && pwd)"
workspace="$PWD/.build"
minimum_os=26.0
archs=("$(uname -m)")
identity="${MACOS_SIGN_IDENTITY:--}"
release=false
versions="${VERSIONS_FILE:-$root/versions.md}"
version=""
tag=""
sparkle_version=2.11.1
sparkle_checksum=d1ab0b72bb04127d1bc3c530a65521a69399149c772d18937e4b5a18a73ade98
# Installed apps only accept updates that are signed with this key. The private part is in the Keychain.
public_key=1sipbcyeZQZEhyjnB4co5PahO56xnvCZjgqy3V3ddKg=
sparkle="$workspace/sparkle"

usage() {
    echo "Usage: $0 [--universal] [--version X.Y[.Z]] [--release [--tag GITHUB_TAG]]"
    echo "Set MACOS_SIGN_IDENTITY to sign with a certificate instead of ad hoc."
    exit 2
}

while [[ $# -gt 0 ]]; do
    case "$1" in
        --universal) archs=(arm64 x86_64) ;;
        --version) [[ $# -ge 2 ]] || usage; version="$2"; shift ;;
        --release) release=true ;;
        --tag) [[ $# -ge 2 ]] || usage; tag="$2"; shift ;;
        *) usage ;;
    esac
    shift
done

# The first heading in versions.md is the version, and the text below it the release notes.
if [[ -z "$version" ]]; then version="$(sed -nE 's/^## ([0-9]+\.[0-9]+(\.[0-9]+)?)[[:space:]]*$/\1/p' "$versions" | head -1)"; fi
[[ "$version" =~ ^[0-9]+\.[0-9]+(\.[0-9]+)?$ ]] || usage
build="$version"
if [[ ! "$version" =~ \.[0-9]+\. ]]; then build="$version.0"; fi

mkdir -p "$workspace"
staging="$(mktemp -d "$workspace/build.XXXXXX")"
trap 'rm -rf "$staging"' EXIT

# Sparkle installs the updates.
if [[ "$(cat "$sparkle/.version" 2>/dev/null)" != "$sparkle_version" ]]; then
    curl --fail --location --silent --show-error --retry 2 -o "$staging/Sparkle.tar.xz" \
        "https://github.com/sparkle-project/Sparkle/releases/download/$sparkle_version/Sparkle-$sparkle_version.tar.xz"
    printf '%s  %s\n' "$sparkle_checksum" "$staging/Sparkle.tar.xz" | shasum -a 256 -c -
    mkdir "$staging/sparkle"
    tar -xJf "$staging/Sparkle.tar.xz" -C "$staging/sparkle"
    printf '%s\n' "$sparkle_version" > "$staging/sparkle/.version"
    rm -rf "$sparkle"
    mv "$staging/sparkle" "$sparkle"
fi

if "$release"; then
    tag="${tag:-$build}"
    [[ "$tag" =~ ^[A-Za-z0-9._-]+$ ]] || usage
    # Tests/updates.sh signs with a temporary key. Releases use the key in the Keychain.
    key=()
    if [[ -n "${SPARKLE_KEY_FILE:-}" ]]; then key=(--ed-key-file "$SPARKLE_KEY_FILE")
    else
        SPARKLE_PUBLIC_KEY="$("$sparkle/bin/generate_keys" -p)" || { echo "The Keychain has no update key. Import it with: $sparkle/bin/generate_keys -f FILE" >&2; exit 1; }
        [[ "$SPARKLE_PUBLIC_KEY" == "$public_key" ]] || { echo "The update key in the Keychain is not the one of LocalSend ($public_key)." >&2; exit 1; }
    fi
    [[ "${SPARKLE_PUBLIC_KEY:-}" =~ ^[A-Za-z0-9+/]{43}=$ ]] || { echo "Invalid Sparkle public key." >&2; exit 1; }
    if [[ "$identity" == "Developer ID Application: "* ]]; then
        : "${MACOS_NOTARY_PROFILE:?Set MACOS_NOTARY_PROFILE to the notarytool Keychain profile}"
    fi
fi

app="$staging/LocalSend.app"
contents="$app/Contents"
mkdir -p "$contents/MacOS" "$contents/Resources" "$contents/Frameworks"
ditto "$sparkle/Sparkle.framework" "$contents/Frameworks/Sparkle.framework"
cp "$sparkle/LICENSE" "$contents/Resources/Sparkle-LICENSE"
cp "$versions" "$contents/Resources/versions.md"
cp Info.plist "$contents/Info.plist"
plist=/usr/libexec/PlistBuddy
set_version() { "$plist" -c "Set :CFBundleShortVersionString $version" -c "Set :CFBundleVersion $build" "$1"; }
set_version "$contents/Info.plist"
releases="$("$plist" -c "Print :ReleasesPage" Info.plist)"
if "$release"; then "$plist" -c "Add :SUPublicEDKey string $SPARKLE_PUBLIC_KEY" "$contents/Info.plist"; fi
if [[ -n "${UPDATE_TEST_SERVER:-}" ]]; then
    # Only for Tests/updates.sh, which serves the releases from this computer.
    releases="$UPDATE_TEST_SERVER/releases"
    "$plist" -c "Set :ReleasesPage $releases" -c "Set :ReleasesAPI $UPDATE_TEST_SERVER/api" -c "Set :SUFeedURL $releases/latest/download/appcast.xml" \
        -c "Add :NSAppTransportSecurity:NSAllowsLocalNetworking bool true" "$contents/Info.plist"
fi

xcrun actool Resources/AppIcon.icon Resources/Assets.xcassets --compile "$contents/Resources" \
    --app-icon AppIcon --accent-color AccentColor --platform macosx --target-device mac \
    --minimum-deployment-target "$minimum_os" --output-partial-info-plist "$staging/assets.plist" \
    --errors --warnings --output-format human-readable-text >"$staging/actool.log" \
    || { cat "$staging/actool.log" >&2; exit 1; }

# The bridge, and its tools for this computer.
for arch in "${archs[@]}"; do
    (cd "$root" && MACOSX_DEPLOYMENT_TARGET="$minimum_os" \
        cargo build --release --package localsend-bridge --target "${arch/arm64/aarch64}-apple-darwin")
done
host="$(uname -m)"
tools="$root/target/${host/arm64/aarch64}-apple-darwin/release/localsend-tools"
notes="$("$tools" notes "$version" macOS "$versions")"

# The actions for Shortcuts are read from constants in the code.
protocols="$staging/protocols.json"
echo '["AppIntent","AppEntity","AppEnum","AppShortcutsProvider","AppShortcutProviding","AppIntentsPackage","DynamicOptionsProvider","EntityQuery","TransientEntity","AnyResolverProviding","Resolver","AppExtension","ExtensionPointDefining","IntentValueQuery"]' > "$protocols"
strings="$staging/strings"

# Compiles one module for all architectures: compile NAME OUTPUT SOURCES... -- FLAGS...
compile() {
    local name="$1" output="$2" sources=() binaries=() arch
    shift 2
    while [[ "$1" != -- ]]; do sources+=("$PWD/$1"); shift; done
    shift
    mkdir -p "$strings/$name"
    for arch in "${archs[@]}"; do
        local library=()
        if [[ "$name" == LocalSend ]]; then library=("$root/target/${arch/arm64/aarch64}-apple-darwin/release/liblocalsend_bridge.a"); fi
        xcrun swiftc -swift-version 6 -default-isolation MainActor -parse-as-library -O -whole-module-optimization \
            -module-name "$name" -module-cache-path "$workspace/ModuleCache" -target "$arch-apple-macos$minimum_os" \
            -emit-localized-strings -emit-localized-strings-path "$strings/$name" \
            -Xfrontend -const-gather-protocols-file -Xfrontend "$protocols" \
            -emit-const-values-path "$staging/$name-$arch.swiftconstvalues" \
            ${library[@]+"${library[@]}"} "$@" "${sources[@]}" -o "$staging/$name-$arch"
        binaries+=("$staging/$name-$arch")
    done
    lipo -create "${binaries[@]}" -output "$output"
}
# Describes the actions of a module to Shortcuts and Control Center.
describe_actions() {
    local name="$1" resources="$2" arch="${archs[0]}"
    shift 2
    printf '%s\n' "$@" | sed "s|^|$PWD/|" > "$staging/$name.sources"
    echo "$staging/$name-$arch.swiftconstvalues" > "$staging/$name.constants"
    xcrun appintentsmetadataprocessor --output "$resources" --module-name "$name" \
        --toolchain-dir "$(xcode-select -p)/Toolchains/XcodeDefault.xctoolchain" --sdk-root "$(xcrun --sdk macosx --show-sdk-path)" \
        --xcode-version "$(xcodebuild -version | awk '/Build version/ { print $3 }')" --platform-family macOS \
        --deployment-target "$minimum_os" --target-triple "$arch-apple-macos$minimum_os" --no-app-shortcuts-localization --force \
        --source-file-list "$staging/$name.sources" --swift-const-vals-list "$staging/$name.constants" >"$staging/$name.log" 2>&1 \
        || { cat "$staging/$name.log" >&2; exit 1; }
    [[ -d "$resources/Metadata.appintents" ]] || { cat "$staging/$name.log" >&2; echo "The actions of $name could not be described." >&2; exit 1; }
}

# The three modules do not need each other, so they compile at the same time.
jobs=()
compile LocalSend "$contents/MacOS/LocalSend" Sources/*.swift Shared/*.swift -- -I "$root/bridge/include" \
    -F "$sparkle" -framework Sparkle -Xlinker -rpath -Xlinker @executable_path/../Frameworks \
    -framework SystemConfiguration -framework Security -framework QuickLookThumbnailing &
jobs+=($!)

extension() {
    local name="$1" bundle="$contents/PlugIns/$1.appex/Contents"
    mkdir -p "$bundle/MacOS" "$bundle/Resources"
    cp "$name/Info.plist" "$bundle/Info.plist"
    set_version "$bundle/Info.plist"
    compile "$name" "$bundle/MacOS/$name" "$name"/*.swift Shared/*.swift -- -application-extension -Xlinker -e -Xlinker _NSExtensionMain &
    jobs+=($!)
}
extension ShareExtension
extension Widgets
for job in "${jobs[@]}"; do wait "$job"; done
describe_actions LocalSend "$contents/Resources" Sources/*.swift Shared/*.swift
describe_actions Widgets "$contents/PlugIns/Widgets.appex/Contents/Resources" Widgets/*.swift Shared/*.swift

# Every text has to be in translations/en.json, which the Windows app uses, too.
"$tools" texts Info.plist "$strings"/*/*.stringsdata || {
    # Kept for the command below.
    rm -rf "$workspace/strings" && cp -R "$strings" "$workspace/strings"
    echo "Run: $tools texts --update macos/Info.plist macos/.build/strings/*/*.stringsdata" >&2
    exit 1
}
"$tools" lproj "$contents/Resources" Info.plist "$strings"/LocalSend/*.stringsdata
"$tools" lproj "$contents/PlugIns/Widgets.appex/Contents/Resources" "$strings"/Widgets/*.stringsdata

sign() {
    # An ad hoc signature has no team, and the hardened runtime then refuses to load Sparkle.
    if [[ "$identity" == - ]]; then codesign --force --sign - "$@"
    elif [[ "$identity" == "Developer ID Application: "* ]]; then codesign --force --options runtime --timestamp --sign "$identity" "$@"
    else codesign --force --options runtime --sign "$identity" "$@"; fi
}
notarize() {
    xcrun notarytool submit "$1" --keychain-profile "$MACOS_NOTARY_PROFILE" --wait
}
framework="$contents/Frameworks/Sparkle.framework/Versions/B"
for component in "$framework/Autoupdate" "$framework/Updater.app" "$framework"/XPCServices/*.xpc "$framework"; do sign "$component"; done
sign --entitlements ShareExtension/ShareExtension.entitlements "$contents/PlugIns/ShareExtension.appex"
sign --entitlements Widgets/Widgets.entitlements "$contents/PlugIns/Widgets.appex"
sign --entitlements LocalSend.entitlements "$app"
codesign --verify --deep --strict "$app"

if ! "$release"; then
    output="$workspace/LocalSend.app"
    rm -rf "$output"
    mv "$app" "$output"
    echo "Built $output ($version, ${archs[*]})"
    exit
fi

if [[ "$identity" == "Developer ID Application: "* ]]; then
    ditto -c -k --keepParent "$app" "$staging/notarize.zip"
    notarize "$staging/notarize.zip"
    xcrun stapler staple "$app"
fi
artifacts="$staging/artifacts"
image="$artifacts/LocalSend-$build-macOS.dmg"
mkdir -p "$artifacts"
/bin/bash dmg.sh "$app" "$image"
if [[ "$identity" == "Developer ID Application: "* ]]; then
    sign "$image"
    notarize "$image"
    xcrun stapler staple "$image"
fi

signer="$sparkle/bin/sign_update"
signature="$("$signer" ${key[@]+"${key[@]}"} -p "$image")"
hardware=""
if [[ "${archs[*]}" == arm64 ]]; then hardware="<sparkle:hardwareRequirements>arm64</sparkle:hardwareRequirements>"; fi
cat > "$artifacts/appcast.xml" <<XML
<?xml version="1.0" encoding="UTF-8"?>
<rss version="2.0" xmlns:sparkle="http://www.andymatuschak.org/xml-namespaces/sparkle">
  <channel>
    <title>LocalSend for macOS</title>
    <link>$releases</link>
    <sparkle:bundleIdentifier>org.localsend.native</sparkle:bundleIdentifier>
    <item>
      <title>LocalSend $version</title>
      <link>$releases/tag/$tag</link>
      <sparkle:version>$build</sparkle:version>
      <sparkle:shortVersionString>$version</sparkle:shortVersionString>
      <sparkle:minimumSystemVersion>$minimum_os</sparkle:minimumSystemVersion>
      $hardware
      <description sparkle:descriptionFormat="plain-text"><![CDATA[
$(sed 's/]]>/]]]]><![CDATA[>/g' <<<"$notes")
]]></description>
      <enclosure url="$releases/download/$tag/$(basename "$image")" type="application/octet-stream" length="$(stat -f %z "$image")" sparkle:edSignature="$signature"/>
    </item>
  </channel>
</rss>
XML
xmllint --noout "$artifacts/appcast.xml"
"$signer" ${key[@]+"${key[@]}"} "$artifacts/appcast.xml"
"$signer" ${key[@]+"${key[@]}"} --verify "$artifacts/appcast.xml"

output="${RELEASE_OUTPUT:-$workspace/releases}/$build"
rm -rf "$output"
mkdir -p "$output"
mv "$artifacts"/* "$output/"
echo "Attach both files to the GitHub release $tag: $output"
if [[ "$identity" != "Developer ID Application: "* ]]; then
    echo "Without a Developer ID, people approve the first launch in System Settings > Privacy & Security."
fi
