# Visual Registry And Bundle

Use this reference when editing `src/resource/Terrias/definitions/visual.registry.json`,
`src/resource/Terrias/authoring/*`, VisualBundle shaders/materials, or bundle-loading
runtime code.

## Registry Ownership

`src/resource/Terrias/definitions/visual.registry.json` is the declaration surface for runtime visuals.
Prefer adding a registry entry over embedding resource paths in hook code. Keep
stable ids, resource paths, shader ids, material ids, and enabled flags
machine-readable.

Common registry domains include:

- frame animations for buff, blessing, and enemy dictionary icons;
- shader declarations such as Star Score HUD, Wuna orbit fire, and card frame
  flow;
- material declarations with bundle path, material path, textures, and numeric
  parameters;
- mode entry and map-node title/card art assets.

## Resource sources

Shader and art sources are under `src/Terrias/Runtime/VisualAssets` and `src/AuraToolsExp/Runtime/VisualAssets`. The registry identifies the materials and textures used by each effect.

## Runtime Loading

Use the existing cache and loader boundaries:

- `VisualRegistry` and `VisualRegistryModels` parse declarations.
- `AssetBundleCache` owns bundle lifetime.
- `ShaderAssetLoader` resolves bundled shaders.
- `EffectMaterialFactory`, `EffectTextureCache`, and material-specific helpers
  own repeated material/texture creation.
- `TerriasResourceCache` owns game resource loads and `ResourceLoader.LoadAll`
  calls.

Avoid direct repeated `AssetBundle.LoadFromFile`, `Resources.Load`, or
`ResourceLoader.Load/LoadAll` calls outside the cache boundaries.
