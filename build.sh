#!/usr/bin/env bash
# Build only. Never copy into a Jellyfin installation.
set -euo pipefail

TFM="${TFM:-net10.0}"
case "$TFM" in
    net8.0|net10.0) ;;
    *) echo "Expected TFM=net8.0 or net10.0" >&2; exit 2 ;;
esac
if (( $# != 0 )); then
    echo "Usage: TFM=net10.0 ./build.sh (build only)" >&2
    exit 2
fi
cd "$(dirname "$0")"
[[ ! -L out ]] || { echo "Refusing symlinked out directory" >&2; exit 1; }
mkdir -p out
dest="$(mktemp -d "./out/$TFM.XXXXXXXX")"

command -v jq >/dev/null || { echo "jq is required (brew install jq)" >&2; exit 1; }

# The csproj owns the version and targetAbi for each server line, so read them
# back from MSBuild rather than duplicating the mapping here.
PROPS="$(dotnet msbuild -getProperty:AssemblyVersion -getProperty:PluginTargetAbi \
           -p:TargetFramework="$TFM" -nologo)"
VERSION="$(jq -er .Properties.AssemblyVersion <<< "$PROPS")"
ABI="$(jq -er .Properties.PluginTargetAbi <<< "$PROPS")"

dotnet publish -c Release -f "$TFM" -p:RestoreLockedMode=true -o "$dest/publish"

mkdir "$dest/package"
cp "$dest/publish/Jellyfin.Plugin.LanguageAwareImages.dll" "$dest/package/"
cp "$dest/publish/TMDbLib.dll" "$dest/package/"
cp LICENSE LICENSE.TMDbLib.txt NOTICE.txt "$dest/package/"
jq --arg v "$VERSION" --arg abi "$ABI" --arg fw "$TFM" \
   '.version = $v | .targetAbi = $abi | .framework = $fw' \
   meta.json > "$dest/package/meta.json"

echo
echo "Built $VERSION ($TFM, targetAbi $ABI) in $dest/package"
