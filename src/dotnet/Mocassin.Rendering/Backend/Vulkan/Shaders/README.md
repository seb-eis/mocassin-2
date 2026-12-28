# Vulkan shader resources

The GLSL 4.50 sources in this folder are compiled offline with `tools/viewer/compile_shaders.sh` into the
checked-in SPIR-V `.spv` resources embedded in `Mocassin.Rendering`. Normal builds and runtime never invoke a
shader compiler or require the Vulkan SDK. `shader-manifest.json` records the source and SPIR-V SHA-256 hashes,
entry points, and descriptor bindings validated by `ShaderResourceTests`.
