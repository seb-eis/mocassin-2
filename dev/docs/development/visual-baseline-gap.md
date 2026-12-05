# Visual baseline gap

The checked-in screenshots under `src/dotnet/Mocassin.App.Tests/Visual/Baselines/` are an **interim
reference**, not an approved defect-free target. They make the current render stable enough to compare; they do
not prove that any surface is visually correct.

## Why the baselines are interim

The current Step 24A editor render is preserved as-is. Its visual defects are corrected only after Step 24B is
complete, when a new baseline set is created. Regenerating the baselines now would freeze today's defects as the
reference and make the correction harder to see.

The suite therefore proves two things only: capture is deterministic and the comparison is sensitive to a
localized change. A passing screenshot test means the render still matches the interim image. It is **not**
visual acceptance for Step 24, and no baseline in this set may be cited as evidence that a Step 24 surface is
visually correct.

## Shared comparison policy

`VisualComparer` is the single comparison used by `ScreenshotTests` and `ModelEditorScreenshotTests`:

- a pixel is changed when its largest BGRA channel delta is greater than **8**; a delta of 8 or less is ignored;
- a whole image may contain at most **1,024** changed pixels;
- a fixed **100 × 100** region may contain at most **64** changed pixels;
- a size mismatch fails immediately, before any pixel budget applies.

The whole-image budget is absolute, not a percentage, so a concentrated defect cannot hide inside a large image.
A 16 × 16 displaced block is 256 pixels and fails its region budget; a 100 × 100 layout defect is 10,000 pixels
and fails both. The region budget is the reason a small localized change is not masked by a generous whole-image
allowance.

On failure the comparer writes `<baseline>.actual.png` and a magenta-highlighted `<baseline>.diff.png` under
`.tmp/visual-baseline-failures/` and reports the changed-pixel counts and maximum channel delta. The captured
`WriteableBitmap` is round-tripped through PNG before decoding, so the actual frame and the checked-in baseline
use the same channel representation.

Comparison runs on Linux only. Windows and macOS run the focused platform job but do not pixel-compare
screenshots because text rendering differs.

## Deterministic capture

Both screenshot classes normalize the inputs that otherwise drift between runs:

- the console is cleared and holds one `Information` entry, `MOCASSIN shell started.`, at the fixed timestamp
  `2026-01-01T00:00:00Z`;
- the status-bar version is fixed to `visual-test`;
- settings and data live under `Path.GetTempPath()/mocassin-visual-baselines/visual-baselines`, which is
  `/tmp/mocassin-visual-baselines/visual-baselines` on the Linux reference environment;
- the real ceria sample is copied to `Path.GetTempPath()/mocassin-visual-baselines/project/ceria.mocprj`, so the
  rendered project path is stable and the source sample is not modified;
- every capture sets `ReduceMotion = true`;
- shell captures use 1000 × 700; editor captures use 1280 × 900, with one 760 × 900 narrow site capture;
- after a theme or content change the tested window is pumped twice so theme-variant and font resources settle
  before the frame is captured.

The fixed paths are only used after the Linux guard, so they do not affect Windows or macOS test execution.

## Step 24A visual defects still present

The interim images preserve the Step 24A editor render before the post-24B correction. None of the following is
fixed or accepted by this baseline set:

- **Selection-table clipping.** Fixed and star columns run past the selection pane instead of rebalancing or
  scrolling. Particles clips the header to `Ind…` and names/symbols to `Vo…`/`Ce…`; sites clips stability values
  to `S`/`U`; dummies clips the `Marker` header to `Marke`.
- **Detail-pane clipping.** Long content is cut at the pane's right edge. The particle-set ordered-member chips
  and the `Occupation chips …` caption are clipped, as is the sites dependent hint.
- **The narrow site form is not fully reachable.** At 760 × 900 the site table loses its name and stability
  columns and the Apply/Revert row is clipped by the console region, so the form cannot be used without resizing
  the window.

These are visible in the checked-in captures; the captures are evidence of the current render, not an approved
defect list or a claim that other defects are absent.

## Regeneration

Regenerate on the Linux reference environment only, after the post-24B visual correction:

```sh
MOCASSIN_REGENERATE_VISUAL_BASELINES=1 dotnet test \
  src/dotnet/Mocassin.App.Tests/Mocassin.App.Tests.csproj -c Release \
  --filter "FullyQualifiedName~ScreenshotTests"
```

The filter covers both screenshot classes because `ModelEditorScreenshotTests` contains the `ScreenshotTests`
substring. Run the same command without the environment variable to verify the new baselines in a second pass.

## Testing-and-parity fold

The old testing-and-parity screenshot and visual-baseline section is folded into this note. The
[testing-and-parity](testing-and-parity.md) page remains the test-tier and parity-strategy page and no longer
carries the screenshot policy.
