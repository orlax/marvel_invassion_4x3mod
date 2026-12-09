#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
GAME_DIR="${1:-$REPO_ROOT/../marvel}"
RELEASE_DIR="$REPO_ROOT/release"

echo "=== Building MarvelAspectMod.dll (net47) ==="
dotnet build "$REPO_ROOT/src/MarvelAspectMod/MarvelAspectMod.csproj" \
  -c Release \
  -p:GameDir="$GAME_DIR"

MOD_DLL="$REPO_ROOT/src/MarvelAspectMod/bin/Release/net47/MarvelAspectMod.dll"
rm -rf "$RELEASE_DIR"
mkdir -p "$RELEASE_DIR"

for RID in win-x64 linux-x64 osx-arm64; do
  echo ""
  echo "=== Publishing ApplyMod for $RID ==="
  STAGE="$RELEASE_DIR/marvel-cosmic-invasion-4x3-$RID"
  mkdir -p "$STAGE"

  dotnet publish "$REPO_ROOT/src/Patcher/Patcher.csproj" \
    -c Release \
    -r "$RID" \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:DebugType=None \
    -p:DebugSymbols=false \
    -o "$STAGE"

  cp "$MOD_DLL" "$STAGE/MarvelAspectMod.dll"
  cp "$REPO_ROOT/aspect_mode.cfg" "$STAGE/aspect_mode.cfg"
  cp "$REPO_ROOT/README.md" "$STAGE/README.md"

  if [ "$RID" = "win-x64" ]; then
    cat << 'EOF' > "$STAGE/UninstallMod.bat"
@echo off
"%~dp0ApplyMod.exe" --uninstall "%~dp0"
pause
EOF
  fi

  (cd "$RELEASE_DIR" && zip -rq "marvel-cosmic-invasion-4x3-$RID.zip" "marvel-cosmic-invasion-4x3-$RID")
done

echo ""
echo "=== Release packages created in $RELEASE_DIR ==="
ls -lh "$RELEASE_DIR"/*.zip
