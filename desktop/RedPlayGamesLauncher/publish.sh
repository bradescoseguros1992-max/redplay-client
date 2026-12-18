#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="$ROOT/../../generated-artifacts/launcher/win-x64"
PACKAGE="$ROOT/../../generated-artifacts/launcher/BrasilPlayRedLauncher-win-x64.zip"
APP_NAME="BrasilPlayRedLauncher"
BUILD="$ROOT/bin/Release/net8.0/win-x64"
DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$(command -v dotnet)")")}"
WORK="$(mktemp -d)"
TOOLS="$WORK/tools"
OBFUSCATED="$WORK/obfuscated"
CONFIG="$WORK/obfuscar.xml"
trap 'rm -rf "$WORK"' EXIT

dotnet restore "$ROOT/RedPlayGamesLauncher.csproj" \
  --runtime win-x64 \
  --disable-parallel \
  --ignore-failed-sources
dotnet clean "$ROOT/RedPlayGamesLauncher.csproj" \
  -c Release \
  -r win-x64
rm -rf "$ROOT/bin" "$ROOT/obj" "$OUT"
rm -f "$PACKAGE"
mkdir -p "$OUT"

python3 "$ROOT/Assets/create_icon.py"
dotnet restore "$ROOT/RedPlayGamesLauncher.csproj" \
  --runtime win-x64 \
  --disable-parallel \
  --ignore-failed-sources

dotnet build "$ROOT/RedPlayGamesLauncher.csproj" \
  -c Release \
  -r win-x64 \
  --no-restore \
  --self-contained true \
  -p:AssemblyName="$APP_NAME" \
  -p:RootNamespace="$APP_NAME" \
  -p:PublishSingleFile=true \
  -p:DebugType=None \
  -p:DebugSymbols=false

mkdir -p "$TOOLS" "$OBFUSCATED"
dotnet tool install --tool-path "$TOOLS" Obfuscar.GlobalTool --version 2.2.50

cat > "$CONFIG" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<Obfuscator>
  <Var name="InPath" value="$BUILD" />
  <Var name="OutPath" value="$OBFUSCATED" />
  <Var name="KeepPublicApi" value="true" />
  <Var name="HidePrivateApi" value="true" />
  <Var name="HideStrings" value="false" />
  <Var name="SkipGenerated" value="true" />
  <AssemblySearchPath path="$BUILD" />
  <Module file="$BUILD/$APP_NAME.dll">
    <SkipType name="RedPlayGamesLauncher.App" />
    <SkipType name="RedPlayGamesLauncher.MainWindow" />
  </Module>
</Obfuscator>
EOF

DOTNET_ROOT="$DOTNET_ROOT" "$TOOLS/obfuscar.console" "$CONFIG"
test -s "$OBFUSCATED/$APP_NAME.dll"
cp "$OBFUSCATED/$APP_NAME.dll" "$BUILD/$APP_NAME.dll"

dotnet publish "$ROOT/RedPlayGamesLauncher.csproj" \
  -c Release \
  -r win-x64 \
  --no-restore \
  --no-build \
  --self-contained true \
  -p:AssemblyName="$APP_NAME" \
  -p:RootNamespace="$APP_NAME" \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:DebugType=None \
  -p:DebugSymbols=false \
  -p:PublishDir="$OUT/"

test -s "$OUT/$APP_NAME.exe"
rm -f "$OUT"/*.pdb

if find "$OUT" -maxdepth 1 -type f \( \
  -name "$APP_NAME.dll" -o \
  -name "$APP_NAME.deps.json" -o \
  -name "$APP_NAME.runtimeconfig.json" \
\) | grep -q .; then
  echo "Single-file publish unexpectedly left external managed application files." >&2
  exit 1
fi

if strings -a "$OUT/$APP_NAME.exe" | grep -Fq "RedPlayGamesLauncher.dll" ||
   strings -el "$OUT/$APP_NAME.exe" | grep -Fq "RedPlayGamesLauncher.dll"; then
  echo "The published executable still references the legacy managed application name." >&2
  exit 1
fi

if [[ -n "${REDPLAY_SIGNING_CERT_PEM_B64:-}" || -n "${REDPLAY_SIGNING_KEY_PEM_B64:-}" ]]; then
  if [[ -z "${REDPLAY_SIGNING_CERT_PEM_B64:-}" || -z "${REDPLAY_SIGNING_KEY_PEM_B64:-}" ]]; then
    echo "Both signing certificate and private-key secrets are required." >&2
    exit 1
  fi
  if ! command -v osslsigncode >/dev/null 2>&1; then
    echo "osslsigncode is required when signing secrets are configured." >&2
    exit 1
  fi

  SIGN_CERT="$WORK/signing-cert.pem"
  SIGN_KEY="$WORK/signing-key.pem"
  SIGNED_EXE="$WORK/$APP_NAME-signed.exe"
  umask 077
  printf '%s' "$REDPLAY_SIGNING_CERT_PEM_B64" | base64 --decode > "$SIGN_CERT"
  printf '%s' "$REDPLAY_SIGNING_KEY_PEM_B64" | base64 --decode > "$SIGN_KEY"
  osslsigncode sign \
    -certs "$SIGN_CERT" \
    -key "$SIGN_KEY" \
    -h sha256 \
    -n "Brasil Play Red" \
    -in "$OUT/$APP_NAME.exe" \
    -out "$SIGNED_EXE"
  mv "$SIGNED_EXE" "$OUT/$APP_NAME.exe"
else
  echo "Signing skipped: no code-signing certificate was provided through Replit Secrets." >&2
  echo "Do not commit the private signing key or store it in the project." >&2
fi

rm -f "$PACKAGE"
zip -j -q "$PACKAGE" "$OUT/$APP_NAME.exe"
echo "Executable ready: $OUT/$APP_NAME.exe"
echo "Download package ready: $PACKAGE"
sha256sum "$OUT/$APP_NAME.exe"
