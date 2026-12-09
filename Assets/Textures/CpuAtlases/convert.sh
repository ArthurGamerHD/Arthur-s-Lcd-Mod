#!/usr/bin/env bash
# Converts the atlases here into the uncompressed DDS files the mod reads with its own code (not the GPU): RGBA8, one mip
# level, straight alpha. BC7 and PNG cannot be decoded by mod code, so these must not go through png-to-dds.sh.
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
TEXCONV="${TEXCONV_CMD:-$SCRIPT_DIR/../texconv.exe}"
OUT="$SCRIPT_DIR/../../../Arthur-s-Lcd-Mod/Content/Data/Atlases"
mkdir -p "$OUT"

cd "$SCRIPT_DIR"
for png in *.png; do
  "$TEXCONV" "$png" -nologo -y -f R8G8B8A8_UNORM -m 1 -o .
  mv -f "${png%.*}.dds" "$OUT/${png%.*}.dds" 2>/dev/null || mv -f "${png%.*}.DDS" "$OUT/${png%.*}.dds"
  printf 'Converted %s -> %s\n' "$png" "$OUT/${png%.*}.dds"
done
