#!/usr/bin/env bash
set -euo pipefail
umask 077

repo=$(cd "$(dirname "$0")/.." && pwd)
cache=${VYPERIA_SDK_CACHE:-"$HOME/.cache/vyperia-optimizer"}
keys=${VYPERIA_SIGNING_DIR:-"$HOME/.local/share/vyperia-optimizer/signing"}
mkdir -p "$cache"
tmp=$(mktemp -d "${TMPDIR:-$PREFIX/tmp}/vyperia-optimizer.XXXXXX")
trap 'rm -rf "$tmp"' EXIT

for tool in aapt2 aidl apksigner curl java javac keytool python unzip jar; do
    command -v "$tool" >/dev/null || {
        printf 'Missing build tool: %s\n' "$tool" >&2
        exit 1
    }
done

fetch() {
    if [[ ! -s "$2" ]]; then
        curl --fail --silent --show-error --location --retry 2 "$1" -o "$tmp/download"
        mv "$tmp/download" "$2"
    fi
}

if [[ ! -s "$cache/android.jar" ]]; then
    fetch https://dl.google.com/android/repository/platform-36_r02.zip "$tmp/platform.zip"
    unzip -jo "$tmp/platform.zip" '*/android.jar' -d "$tmp"
    mv "$tmp/android.jar" "$cache/android.jar"
fi
fetch https://dl.google.com/dl/android/maven2/com/android/tools/r8/8.13.19/r8-8.13.19.jar "$cache/r8.jar"
fetch https://dl.google.com/dl/android/maven2/androidx/annotation/annotation/1.3.0/annotation-1.3.0.jar "$cache/annotation.jar"

libs=()
for lib in api provider aidl shared; do
    if [[ ! -s "$cache/$lib.jar" ]]; then
        fetch "https://repo.maven.apache.org/maven2/dev/rikka/shizuku/$lib/13.1.5/$lib-13.1.5.aar" "$tmp/$lib.aar"
        unzip -p "$tmp/$lib.aar" classes.jar > "$tmp/$lib.jar"
        mv "$tmp/$lib.jar" "$cache/$lib.jar"
    fi
    libs+=("$cache/$lib.jar")
done

src="$repo/app/src/main"
config="$repo/app/build.gradle"
config_text="$tmp/build.gradle"
tr -d '\r' < "$config" > "$config_text"
app=$(awk -F"'" '/^[[:space:]]*applicationId / {print $2}' "$config_text")
min=$(awk '/^[[:space:]]*minSdk / {print $2}' "$config_text")
target=$(awk '/^[[:space:]]*targetSdk / {print $2}' "$config_text")
code=$(awk '/^[[:space:]]*versionCode / {print $2}' "$config_text")
version=$(awk -F"'" '/^[[:space:]]*versionName / {print $2}' "$config_text")
out="${1:-$repo/app/build/outputs/apk/release/Vyperia-Optimizer.apk}"

mkdir -p "$tmp/gen" "$tmp/classes" "$tmp/dex" "$(dirname "$out")"
sed -e "s|<manifest xmlns:android=|<manifest package=\"$app\" xmlns:android=|" \
    -e 's|${applicationId}|'"$app"'|g' "$src/AndroidManifest.xml" > "$tmp/AndroidManifest.xml"

aapt2 compile --dir "$src/res" -o "$tmp/resources.zip"
aapt2 link -I "$cache/android.jar" --manifest "$tmp/AndroidManifest.xml" \
    --min-sdk-version "$min" --target-sdk-version "$target" --version-code "$code" --version-name "$version" \
    --java "$tmp/gen" -A "$src/assets" -o "$tmp/base.apk" "$tmp/resources.zip"
aidl -I"$src/aidl" --lang=java --min_sdk_version="$min" --out="$tmp/gen" \
    "$src/aidl/com/vyperia/optimizer/IOptimizerShell.aidl"

mapfile -d '' -t files < <(find "$src/java" "$tmp/gen" -name '*.java' -print0)
libPath=$(IFS=:; echo "${libs[*]}")
javac --release 17 -encoding UTF-8 -d "$tmp/classes" \
    -cp "$cache/android.jar:$cache/annotation.jar:$libPath" "${files[@]}"
jar cf "$tmp/classes.jar" -C "$tmp/classes" .
java -cp "$cache/r8.jar" com.android.tools.r8.D8 --release --min-api "$min" \
    --lib "$cache/android.jar" --classpath "$cache/annotation.jar" \
    --output "$tmp/dex" "$tmp/classes.jar" "${libs[@]}"
python - "$tmp/base.apk" "$tmp/dex" <<'PY'
from pathlib import Path
import sys
import zipfile

with zipfile.ZipFile(sys.argv[1], "a", compression=zipfile.ZIP_DEFLATED) as apk:
    for dex in sorted(Path(sys.argv[2]).glob("*.dex")):
        apk.write(dex, dex.name)
PY

if [[ ! -e "$keys" ]]; then
    mkdir -p "$(dirname "$keys")"
    stage=$(mktemp -d "$(dirname "$keys")/.new-signing.XXXXXX")
    python -c 'import secrets; print(secrets.token_hex(24))' > "$stage/pass"
    if ! keytool -genkeypair -alias vyperia -keyalg RSA -keysize 3072 -validity 10000 \
        -keystore "$stage/key.p12" -storetype PKCS12 -storepass:file "$stage/pass" \
        -dname 'CN=Vyperia Optimizer'; then
        rm -rf "$stage"
        exit 1
    fi
    mv -nT "$stage" "$keys"
    if [[ -d "$stage" ]]; then rm -rf "$stage"; fi
fi
[[ -s "$keys/key.p12" && -s "$keys/pass" ]] || { printf 'Incomplete signing directory: %s\n' "$keys" >&2; exit 1; }
apksigner sign --ks "$keys/key.p12" --ks-pass "file:$keys/pass" --ks-key-alias vyperia --out "$tmp/signed.apk" "$tmp/base.apk"
apksigner verify "$tmp/signed.apk"
cp "$tmp/signed.apk" "$out"
printf 'Built %s (%s)\n' "$out" "$version"
