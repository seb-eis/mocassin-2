#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Offline shader regeneration helper. Requires glslangValidator in the developer environment only;
# neither the build nor runtime depends on a Vulkan SDK.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
SHADERS="$ROOT/src/dotnet/Mocassin.Rendering/Backend/Vulkan/Shaders"
command -v glslangValidator >/dev/null 2>&1 || {
  echo "glslangValidator is required only to regenerate checked-in SPIR-V resources." >&2
  exit 1
}
glslangValidator -V --target-env vulkan1.1 "$SHADERS/scene.vert.glsl" -o "$SHADERS/scene.vert.spv"
glslangValidator -V --target-env vulkan1.1 "$SHADERS/scene.frag.glsl" -o "$SHADERS/scene.frag.spv"
echo "Regenerated SPIR-V shaders; update shader-manifest.json source/SPIR-V hashes."
