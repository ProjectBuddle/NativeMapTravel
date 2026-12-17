#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"

VERSION="$(grep -oPm1 '(?<=<Version>)[^<]+' NativeMapTravel.csproj)"
DIST_DIR="$ROOT_DIR/dist"
TS_STAGE="$DIST_DIR/thunderstore_stage"
NEXUS_STAGE="$DIST_DIR/nexus_stage"

echo "Building NativeMapTravel v${VERSION} (Release)..."
dotnet build NativeMapTravel.csproj -c Release

DLL_PATH="$ROOT_DIR/bin/Release/netstandard2.1/NativeMapTravel.dll"
if [[ ! -f "$DLL_PATH" ]]; then
  echo "Build output missing: $DLL_PATH" >&2
  exit 1
fi

rm -rf "$TS_STAGE" "$NEXUS_STAGE"
mkdir -p "$TS_STAGE/plugins/NativeMapTravel" "$NEXUS_STAGE/BepInEx/plugins/NativeMapTravel"

# Thunderstore layout
cp "$DLL_PATH" "$TS_STAGE/plugins/NativeMapTravel/"
cp "$ROOT_DIR/manifest.json" "$ROOT_DIR/README.md" "$ROOT_DIR/CHANGELOG.md" "$ROOT_DIR/icon.png" "$TS_STAGE/"

# Nexus layout (extract directly into game folder)
cp "$DLL_PATH" "$NEXUS_STAGE/BepInEx/plugins/NativeMapTravel/"
cp "$ROOT_DIR/README.md" "$ROOT_DIR/CHANGELOG.md" "$NEXUS_STAGE/"

TS_ZIP="$DIST_DIR/ProjectBuddle-NativeMapTravel-${VERSION}-thunderstore.zip"
NEXUS_ZIP="$DIST_DIR/NativeMapTravel-${VERSION}-nexus.zip"
rm -f "$TS_ZIP" "$NEXUS_ZIP"

python3 - "$TS_STAGE" "$TS_ZIP" <<'PY'
import os, sys, zipfile
src, dst = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(dst, "w", zipfile.ZIP_DEFLATED) as zf:
    for root, _, files in os.walk(src):
        for f in sorted(files):
            full = os.path.join(root, f)
            zf.write(full, os.path.relpath(full, src))
PY

python3 - "$NEXUS_STAGE" "$NEXUS_ZIP" <<'PY'
import os, sys, zipfile
src, dst = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(dst, "w", zipfile.ZIP_DEFLATED) as zf:
    for root, _, files in os.walk(src):
        for f in sorted(files):
            full = os.path.join(root, f)
            zf.write(full, os.path.relpath(full, src))
PY

rm -rf "$TS_STAGE" "$NEXUS_STAGE"
echo "Created:"
echo "  $TS_ZIP"
echo "  $NEXUS_ZIP"
