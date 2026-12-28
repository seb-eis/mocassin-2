# Vendored icon provenance

`Icons.axaml` embeds a small subset of **Phosphor Icons** as Avalonia `StreamGeometry` resources. The geometry
is theme-independent and carries no colour. This page records the exact upstream pin, the per-file checksums,
and the conversion rule, so the committed subset can be re-verified without a network build step.

## Source pin

| Field | Value |
| --- | --- |
| Upstream | `https://github.com/phosphor-icons/core` |
| Package | `@phosphor-icons/core` 2.1.1 |
| Pinned commit | `2b75f3ad12b420c9504ef05df8d2564a28f8500e` |
| Weight | regular (`assets/regular/<name>.svg`) |
| Licence | MIT, © 2023 Phosphor Icons |
| Licence copy | `PhosphorLicense.txt` (verbatim upstream `LICENSE` at the pinned commit) |
| Licence SHA-256 | `b5b1f1da112d18ea2147decfd48ddc1bf2b5aeb6c265381579340e95b15a2bb2` |
| Fetched | 2026-11-22 |

## Vendored subset

The upstream files below were fetched once from the pinned commit. Each is a single 256 × 256 `viewBox`
path with `fill="currentColor"`; the `d` attribute is copied verbatim into the matching `StreamGeometry`
resource. No build-time or run-time URL is dereferenced.

| Icon key | Resource | Phosphor icon (regular) | Upstream path | SHA-256 |
| --- | --- | --- | --- | --- |
| `welcome` | `Mocassin.Icon.Welcome` | `hand-waving` | `assets/regular/hand-waving.svg` | `07c4c9d18c9a4c86508fde52cddaf95aa1499552c99bfeebc404d5b991fdf41f` |
| `overview` | `Mocassin.Icon.Overview` | `info` | `assets/regular/info.svg` | `438a1f319d53d86e840af73fb7b1d224c9224a437b9fa449a4e2cb45a82a3552` |
| `json` | `Mocassin.Icon.Json` | `brackets-curly` | `assets/regular/brackets-curly.svg` | `170562ad2b247d86bf2b5fd727cf3f96681b0cbef92aab49346ec6e235802ca9` |
| `project` | `Mocassin.Icon.Project` | `cube` | `assets/regular/cube.svg` | `7c0f13cb492d0dd212e48ab259dabec4627df32d71aa00ce31b3228c0f35112b` |
| `model` | `Mocassin.Icon.Model` | `atom` | `assets/regular/atom.svg` | `fcaf798c130924dd93a3de5c66ee492143ba2a2c72cd3f606a3087c597d59961` |
| `particles` | `Mocassin.Icon.Particles` | `circles-three` | `assets/regular/circles-three.svg` | `21915c91ae1c546d8219f70046eacbdb9e96d04d8c2f135c7134e8d8ba77195b` |
| `particleSets` | `Mocassin.Icon.ParticleSets` | `stack` | `assets/regular/stack.svg` | `ee9eaaeb345e8a28c9662cf8a59147cb86080bd922e41f143444189e0116ea7e` |
| `structure` | `Mocassin.Icon.Structure` | `diamond` | `assets/regular/diamond.svg` | `7f9ebf5bb51a955c248da77b9b8a50226a7ecd81706b59e78233d7ad2a9d9d45` |
| `sites` | `Mocassin.Icon.Sites` | `map-pin` | `assets/regular/map-pin.svg` | `523f024fa467fc285d95c1db4ed6c32b640513c79780d14310bebf342b6f94fb` |
| `dummyPositions` | `Mocassin.Icon.DummyPositions` | `push-pin` | `assets/regular/push-pin.svg` | `64c2dc8e17ac0dc1107990c1843654804f7960c35c49acdb5df5c45286910de1` |
| `transitions` | `Mocassin.Icon.Transitions` | `arrows-left-right` | `assets/regular/arrows-left-right.svg` | `84c43373542a3ac2e7de3d22ddef0c8eb61ef6ba7a270c6aca5aa493dd40f8b4` |
| `stateChanges` | `Mocassin.Icon.StateChanges` | `swap` | `assets/regular/swap.svg` | `8d9a481c5042552cede51fff91e460bba77b466da65e326a51f7247de857fd28` |
| `stateChangeGroups` | `Mocassin.Icon.StateChangeGroups` | `list-checks` | `assets/regular/list-checks.svg` | `b2d11fc95de627d6abe9feeced5f7e0cdce3ccdf8d9f9d2334d596b8b5cc5cc4` |
| `chains` | `Mocassin.Icon.Chains` | `link` | `assets/regular/link.svg` | `526d89480e3064c614b7d46a93888c187696d7776f684527d48eb94e2d7cd5d4` |
| `kmcTransitions` | `Mocassin.Icon.KmcTransitions` | `lightning` | `assets/regular/lightning.svg` | `3a50c776266b21812f8ec5b5a841a81f54aa942569a31eb03a36fb0a5bfbe66e` |
| `mmcTransitions` | `Mocassin.Icon.MmcTransitions` | `shuffle` | `assets/regular/shuffle.svg` | `c3fdac72b005805ddf1078b858eecb55f288d7bc34573ffae276de02373bb6f2` |
| `energy` | `Mocassin.Icon.Energy` | `thermometer` | `assets/regular/thermometer.svg` | `fbe42cf4910d02a41df98cd26044da36d706c347d4656b56ce343f67d2674cde` |
| `stableEnvironment` | `Mocassin.Icon.StableEnvironment` | `shield-check` | `assets/regular/shield-check.svg` | `bb04d552c0baaaabd90f7eb60760cb0c7ddb7e9f47e4b76e9599ddd7dfd8eaa7` |
| `unstableEnvironments` | `Mocassin.Icon.UnstableEnvironments` | `warning` | `assets/regular/warning.svg` | `047c8edbdfddb9f1692bbf56acc85b7e4649b567c60eb39470e98e4f9ddc6a2e` |
| `clusters` | `Mocassin.Icon.Clusters` | `dots-three` | `assets/regular/dots-three.svg` | `ca4e748007101155641ec3041cd129bb03a8030d0eed16e313b9dd75e6beac77` |
| `parameterizations` | `Mocassin.Icon.Parameterizations` | `sliders-horizontal` | `assets/regular/sliders-horizontal.svg` | `1d937baa3bc51ec4052364edf30cf8991d550920534f5d413eb9f60535cc1916` |
| `siteEnergies` | `Mocassin.Icon.SiteEnergies` | `grid-four` | `assets/regular/grid-four.svg` | `9e48ec8047eb0f26a0a59ffa2dbd6cb33d972390d52197ddc37e3a56859e879c` |
| `lattice` | `Mocassin.Icon.Lattice` | `cube-focus` | `assets/regular/cube-focus.svg` | `b7fa0ddf7a385c3ad752a31fac52fddf98884d777c820a66d9dcbb0a8680c480` |
| `buildingBlock` | `Mocassin.Icon.BuildingBlock` | `cube` | `assets/regular/cube.svg` | `7c0f13cb492d0dd212e48ab259dabec4627df32d71aa00ce31b3228c0f35112b` |
| `occupationExchanges` | `Mocassin.Icon.OccupationExchanges` | `arrows-down-up` | `assets/regular/arrows-down-up.svg` | `64046920e174a406b080ec61e040bf73bf231be019d92ce8caec14d2035e167d` |
| `dopings` | `Mocassin.Icon.Dopings` | `flask` | `assets/regular/flask.svg` | `6fe1929c860962cadddc917a3d119145444537ccaee6a9d618e7d856c16f8501` |
| `simulations` | `Mocassin.Icon.Simulations` | `play-circle` | `assets/regular/play-circle.svg` | `378c08eea12bc0dc63ee7914bcfe8b9764716abb7f760fe044c90381a3e9c3c2` |
| `jobTemplates` | `Mocassin.Icon.JobTemplates` | `clipboard-text` | `assets/regular/clipboard-text.svg` | `1b1116133ad78d227c8d77f52856bde049dc02a351a1810d5dc91b2475cb873f` |
| `build` | `Mocassin.Icon.Build` | `hammer` | `assets/regular/hammer.svg` | `286bddc0b30f4b0b0864cf8ca871b07a9c0a16d1df1f743b2cbabb15b6d9140d` |
| — | `Mocassin.Icon.Missing` | `warning-circle` | `assets/regular/warning-circle.svg` | `e48a90760a68659fd3f06dd9187e471aead4877c72e915339071b2c7f7bd714c` |

The subset has 30 resource geometries: 29 mapped icon keys plus the `Missing` marker; the spec-27 `viewer` key
reuses the existing `Mocassin.Icon.Lattice` geometry for the full-viewer node and embedded viewer surfaces. The `Missing` resource is not
an icon key: it is the fallback marker for a non-null key with no vendored geometry, and no shipped kind or node maps
to it.

## Conversion note

- Fetch `assets/regular/<name>.svg` from the pinned commit.
- Copy the `d` attribute verbatim into `<StreamGeometry x:Key="Mocassin.Icon.<Resource>">`.
- Do not rewrite, simplify, or re-export the path. The upstream grid is 256 units; the view stretches it
  uniformly into the 16 px slot.
- The file is theme-independent: colour is applied by the slot's `Foreground`, never stored here.
- Re-hash the fetched bytes with SHA-256 and compare with the table above before committing. A mismatch is a
  stop condition: the upstream moved or the fetch is wrong.

## Adding a glyph

1. Widen the subset deliberately and record the reason; a generator or drift-checking tool is a design-class
   change and needs an owner decision.
2. Add one row to the table above and one `StreamGeometry` to `Icons.axaml` with the same key shape.
3. Map the key in `IconKeys` and add the consumer plus its realized test.
4. Re-run `IconAssetTests`; the provenance test pins this table and the checksums.
