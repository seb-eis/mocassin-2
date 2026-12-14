# UI improvement Package C — theme, contrast, typography, and bug sweep

Design note for change `ui-c-theme`. This is the design phase only; implementation follows after the design review.
The source audit is `.tmp/ui-audit.md` (working-only, not committed). The normative visual language is
[`../development/ui-visual-contract.md`](../development/ui-visual-contract.md); the interaction contract is unchanged.

## 1. Scope

One reviewable change covering every Package C audit item:

- light-theme surfaces for scrollable list, filter, and offset boxes (structure, stable/unstable filters, clusters
  offsets, and the same pattern elsewhere);
- dark-theme readable colours for the shared matrix control (transition-chain, MMC exchange, and site-energy
  matrices);
- radial-shell dashed lines visible in both themes;
- the heading/line-height and long-label clipping sweep across the model editors;
- the rounded structure-summary box;
- the void-particle read-only information at the top of the detail card with larger type;
- the broken site 2D P1 preview;
- the contract, tests, and visual baselines those changes require.

Out of scope, and not absorbed from Packages A, B, or track D:

| Item | Owner / disposition |
| --- | --- |
| Theme-toggle command, shell/global shortcuts, File menu order, Ctrl+S focus, dirty-marker cleanup, welcome seed wrap, explorer expansion/icons, tab drag reorder, palette categories/descriptions, tooltips, inspector selected-item help, list context menus, JSON highlighting, toast check | Package A (`change/ui-a-shell`) |
| List Add/Remove/Duplicate placement, bulk-charge removal, search-box simplifications, KMC auto-fill/use-site, MMC same-site notice, Derived facts `none`, charge-compensation default, reference-path layout, two-column doping preview, splitter gap, validation-column balance | Package B (`change/ui-b-editor`) |
| Move site energies into the parameterization/customization template | Separate model/spec track D (new spec/ADR), explicitly not this change |
| Unstable radial-shell heading placement | Not a Package C item; layout consistency belongs with Package B/lead routing. This change only restyles the existing heading. |

One rule is kept from the audit's "no colour-only meaning" requirement: every state remains readable through text,
glyph, or geometry in addition to colour. Density changes spacing only; high contrast changes colour and border
thickness only; no layout structure, focus order, or behaviour changes.

## 2. Theme resolution defect (root cause for dark matrices)

The four code-behind custom controls resolve resources through the theme-less overload:

- `src/dotnet/Mocassin.App.Views/Editors/Matrix/MatrixControl.axaml.cs`
- `src/dotnet/Mocassin.App.Views/Editors/Energy/EnergyRingDiagramControl.cs`
- `src/dotnet/Mocassin.App.Views/Editors/Energy/Clusters/ClusterMiniPreviewControl.cs`
- `src/dotnet/Mocassin.App.Views/Editors/Transitions/Kmc/KineticPathProjectionControl.cs`

`TryFindResource(key, out value)` resolves the palette's `Default` theme dictionary, which mirrors **Light**. In a
dark session these controls therefore draw Light colours: matrix headers use `#1F1F1F` on `#2D2D30` and cells use
`#333333` on `#2D2D30`, with `#E0E0E0` grid lines and `#CCE5FF` "selected" cells. That is the audit's "very bad
contrast" in all dark matrices. XAML `{DynamicResource}` views are unaffected because they resolve against the
control's actual theme variant.

Decision:

- Add one small internal resolver in `src/dotnet/Mocassin.App.Views/Theming/ThemeResource.cs` used by those four
  controls. It resolves a brush or thickness with the host control's `ActualThemeVariant`.
- Subscribe to `ActualThemeVariantChanged` on each control: `MatrixControl` and `KineticPathProjectionControl`
  rebuild their children; `EnergyRingDiagramControl` and `ClusterMiniPreviewControl` invalidate and redraw.
- Contract rule added to `ui-visual-contract.md` §2: code-behind brush lookup must use `ActualThemeVariant` and
  refresh on `ActualThemeVariantChanged`; theme-less lookup is a defect.
- No new matrix-specific colour tokens are introduced. The existing roles are sufficient once resolved in the
  active theme and the selected-cell foreground is fixed.

### 2.1 Matrix colour table

All cells use the existing roles; explicit per-view hex values are forbidden. The editable selected-cell visual in
`UpdateSelectionVisuals` sets both `SelectedBackground` and `SelectedForeground`; previously it changed only the
cell border fill, leaving a selected normal cell's text on `ForegroundBrush`.

| Matrix state | Background | Foreground | Dark ratio | Light ratio |
| --- | --- | --- | --- | --- |
| Normal cell | `CardBackground` (`#2D2D30` / `#F3F3F3`) | `ForegroundBrush` (`#D4D4D4` / `#333333`) | 9.26:1 | 11.39:1 |
| Header/corner label | `CardBackground` | `ForegroundStrongBrush` (`#FFFFFF` / `#1F1F1F`) | 13.73:1 | 14.85:1 |
| Highlighted / selected | `SelectedBackground` (`#094771` / `#CCE5FF`) | `SelectedForeground` (`#FFFFFF` / `#1F1F1F`) | 9.76:1 | 12.73:1 |
| Barrier | `WarningBackground` (`#3A2F12` / `#FFF4CE`) | `WarningForeground` (`#CCA700` / `#A15C00`) | 5.70:1 | 4.72:1 |
| Invalid | `ErrorBackground` (`#3A1D1D` / `#FDECEA`) | `ErrorForeground` (`#F48771` / `#A1260D`) | 6.23:1 | 6.56:1 |
| Disabled | `CardBackground` | `DisabledForegroundBrush` | exempt as disabled | exempt as disabled |
| Grid border | `BorderBrush` (`#3C3C3C` / `#E0E0E0`) | — | non-text grid line | non-text grid line |

High contrast resolves the same tokens through `HighContrast.axaml`: black surfaces, gold borders/fills/selected
background, white/black text as in §3.5; the existing highlighted-cell high-contrast test remains valid. Active-cell
focus keeps the contract's 2 px `FocusBrush` ring; no new focus geometry or focus stop is added. Selection keeps its
accessible name suffix ", selected" and every cell keeps its tooltip/accessibility name.

## 3. Light-theme inset/list surfaces

Root cause: Fluent's `ListBox` background comes from `SystemControlBackgroundChromeMediumLowBrush`, which the
palette maps to `#F3F3F3` light (identical to `CardBackground`) but `#1E1E1E` dark (distinct from `#2D2D30`).
The dark theme already reads as an inset box; the light theme does not. This affects every `ListBox` in the
editors: structure results/operations/orbits/summary, stable and unstable filter lists, cluster offsets, sites
orbit/whole-structure lists, transition chain positions, KMC path and auto-fill lists, state-change member lists,
particle-set lists, site-energy invalid entries, and the doping sequence/auxiliary lists where applicable.

Decision:

- Add one palette role `Mocassin.InsetBackground` to `Palette.axaml` (`Default`/`Light`/`Dark`) and
  `HighContrast.axaml`:

  | Theme | Value | Use |
  | --- | --- | --- |
  | Dark | `#1E1E1E` | same as the current dark list surface; preserves the dark look |
  | Light | `#FFFFFF` | distinct nested list/filter/offset surface inside a `#F3F3F3` card |
  | Default | `#FFFFFF` | mirrors `Light`, like every other role |
  | High contrast | `#000000` | all backgrounds are black; 2 px borders and gold selection still apply |

- Add a shared `ListBox` style in `Styles/ShellStyles.axaml` setting `Background` to `Mocassin.InsetBackground`,
  `BorderBrush` to `Mocassin.BorderBrush`, and `BorderThickness` to `Mocassin.BorderThickness`. No control
  template is added.
- Keep explicit `Background="Transparent"` / `BorderThickness="0"` on the deliberately flush shell surfaces:
  `ModelTableSurface` row list, `ProjectsRegionView` open-projects list, `ProblemsView` entries,
  `ApplicationConsoleView` entries, and `CommandPaletteView` results. These are not nested boxes; the model table
  is already framed by its header and card. `ChoiceDialogView`'s list follows the global inset treatment.
- No per-editor list colour overrides are added. This covers the structure, stable/unstable filters, cluster
  offsets, and every future `ListBox` at one seam.

Contrast/readability on the new inset surface:

| Pair | Dark ratio | Light ratio |
| --- | --- | --- |
| Body text on inset (`ForegroundBrush`) | `#D4D4D4` on `#1E1E1E` = 11.25:1 | `#333333` on `#FFFFFF` = 12.63:1 |
| Muted/caption text on inset (`ForegroundMutedBrush`) | `#9D9D9D` on `#1E1E1E` = 6.15:1 | `#6F6F6F` on `#FFFFFF` = 5.02:1 |
| Strong text on inset (`ForegroundStrongBrush`) | `#FFFFFF` on `#1E1E1E` = 16.67:1 | `#1F1F1F` on `#FFFFFF` = 16.48:1 |
| Selected row on inset (`SelectedForeground`/`SelectedBackground`) | `#FFFFFF` on `#094771` = 9.76:1 | `#1F1F1F` on `#CCE5FF` = 12.73:1 |
| Inset vs card surface (visual separation) | `#1E1E1E` vs `#2D2D30` | `#FFFFFF` vs `#F3F3F3` |

High contrast adds its 2 px `BorderBrush` to the global list style and keeps black fill/gold selected fill. Compact
density changes only item padding/height; it does not change the inset token or list colours.

`ui-visual-contract.md` §3.1 gains the `Mocassin.InsetBackground` row; §3.5 lists it with the backgrounds;
§11.1 gains the inset text pairs; §6 normal state names the inset list surface. `ThemeContrastTests` adds the role
to its dictionary and contrast pairs. `HighContrastOverridesEveryRoleAndFluentKeyAndKeepsTwoPixelBorders` asserts
its high-contrast black value.

## 4. Radial shell contrast

`EnergyRingDiagramControl` draws its outer circle and dashed distance rings with `BorderBrush`. The dashed lines
are `#E0E0E0` on `#F3F3F3` in light (1.14:1) and would also have been `#3C3C3C` on `#2D2D30` after the theme
resolution fix (1.24:1), so both themes need a visible line role.

Decision:

- Draw the outer boundary with a 1 px solid `ForegroundMutedBrush` pen and each distance ring with a 1 px
  `ForegroundMutedBrush` dash `[2,3]`.
- Keep the cutoff ring as 2 px `AccentBrush` and keep the filtered/unfiltered point colours, with the existing
  accessible summary text (`SummaryText`) and the authoritative numeric filter table as the non-visual
  equivalent. Add filtered-point scope to the control's help text/accessible name update if the summary changes;
  no point meaning is carried by colour alone.
- Contrast of muted lines on the card: dark `#9D9D9D` on `#2D2D30` = 5.06:1; light `#6F6F6F` on `#F3F3F3`
  = 4.53:1; high contrast `#E0E0E0` on `#000000` = 15.8:1. All exceed the 3:1 non-text floor.
- Because this control is one of the four affected by §2, it resolves the brush with `ActualThemeVariant` and
  repaints on theme change. `ClusterMiniPreviewControl` and `KineticPathProjectionControl` receive the same
  resolution fix (their visible `BorderBrush`/`ForegroundStrongBrush` labels were also using Light in dark).
- The unstable radial-shell heading placement is not changed here (see §1 coordination).

`ui-visual-contract.md` §11.1 adds the diagram-line pair (`ForegroundMutedBrush` on `CardBackground`, 3:1 floor)
and notes the theme-variant resolution rule. A headless custom-control theme test covers the ring line colour and
theme switch in both themes.

## 5. Typography clipping and label sweep

### 5.1 Shared heading rule

Root cause: the global `TextBlock` style in `ShellStyles.axaml` sets `LineHeight` to `BodyLineHeight` (20 at
scale 1). Editor detail/form titles set `FontSize` to `TitleFontSize` (20) without overriding `LineHeight`, so the
20 px line box is shorter than the Inter line box for a 20 px size and clips descenders (`g`, `p`, `y`).
Dialogs, settings, the cheat sheet, and welcome already set the matching line-height token.

Decision:

- Add a shared `TextBlock.heading` style to `ShellStyles.axaml`:

  | Property | Value |
  | --- | --- |
  | `FontSize` | `{DynamicResource Mocassin.TitleFontSize}` (20 × scale) |
  | `LineHeight` | `{DynamicResource Mocassin.TitleLineHeight}` (26 × scale) |
  | `FontWeight` | `SemiBold` |
  | `Foreground` | `{DynamicResource Mocassin.ForegroundStrongBrush}` |

- Use `Classes="heading"` (removing inline `FontSize`/`FontWeight`) on every editor/form detail title currently
  carrying `Mocassin.TitleFontSize`: site, MMC, KMC, state-change, state-change-group, chain, particle-set,
  cell-parameters, cell-parameters-information, structure-summary, space-group-info, space-group-editor,
  dummy-position (including the accent marker with its local `Foreground` override), particle, unstable
  environment, cluster, stable environment, doping sequence, doping preview, default building block, occupation
  exchange, doping detail, and the mobile-equivalent narrow form surfaces.
- The rule is: every TextBlock with `TitleFontSize` uses `TitleLineHeight` (directly or through `.heading`).
  Body-sized `FontWeight="SemiBold"` section headings keep the 14 px font with `BodyLineHeight` 20; all five
  typography tokens already have a line-height ratio of at least 1.28 (36/28, 26/20, 22/16, 20/14, 16/12), so no
  heading may inherit a smaller line height for its font size. Font scaling scales the font and line-height tokens
  together.
- `ui-visual-contract.md` §4 records the heading rule and names the `.heading` style. `ShellStyles.axaml` keeps
  the existing `TextBlock`, `.caption`, and `.strong` style definitions unchanged.

### 5.2 Long labels and sort indicators

The sweep shortens only labels whose meaning is unambiguous in context; accessible names keep the full wording.
Concrete label changes:

| Location | Current | New |
| --- | --- | --- |
| Doping table columns (`DopingEditorViewModel.Columns`) | `Primary exchange`, `Dependent exchange` | `Primary`, `Dependent` |
| Doping detail labels (`DopingDetailView.axaml`) | `Primary exchange`, `Dependent exchange` | `Primary`, `Dependent` |
| Occupation-exchange detail labels (`OccupationExchangeDetailView.axaml`) | `Source particle`, `Target particle` | `Source`, `Target` |

Fixed-width form labels that can still exceed their column at 1.5× scale get `TextWrapping="Wrap"` in the sweep
rather than introducing new fixed column sizes. The sweep checks every editor detail/form at comfortable 1.0× and
compact 1.5×; any remaining clipped no-wrap static label is wrapped or shortened in the same change and listed in
the implementation report.

Sort indicator clipping in the particles table (`Vacancy`, `Index`, `Usage`) is a header layout defect in
`ModelTableSurface.BuildHeader`: the plain string `header + indicator` is clipped inside fixed-width header
buttons. Decision: build each header button's content as a two-column grid — a star-width `TextBlock` with
`TextTrimming="CharacterEllipsis"` for the header text and an always-visible Auto-width indicator `TextBlock`
(`▲`/`▼`, only present when active) — with the button's `HorizontalContentAlignment` stretched. The accessible
name stays `"{column.Header} column header"`. No column width contract changes.

`ui-visual-contract.md` §4 adds the label/trimming note; `ModelTableSurfaceTests` pins the indicator bounds and
`EditorTypographyTests` pins the label strings and no-clipping checks.

## 6. Structure summary rounded box

`StructureSummaryView.axaml` shows the summary facts in an uncontained grid while
`CellParametersInformationView.axaml` wraps the cell-geometry facts in a rounded card. Decision: wrap the summary
facts grid in a `Border` with the identical chrome as the cell-geometry information (`Background=CardBackground`,
`BorderBrush=BorderBrush`, `BorderThickness=BorderThickness`, `CornerRadius=RadiusCard`, `Padding=10`). The
"Structure summary" heading, preview-status caption, large-P1 warning, and orbit table keep their current order;
the warning and orbit table stay outside the facts box, matching the cell-geometry heading/caption/box rhythm.
Both boxes continue to use the theme tokens, so light/dark/high-contrast and density behaviour follow the existing
card rules.

`ui-visual-contract.md` §7.9 records that both structure-form information blocks use the same nested rounded
card. `StructureEditorLayoutTests` (or `StructureSummaryTests`) asserts the summary facts border has the same
chrome class/values as the cell-geometry border, and the structure visual baselines regenerate.

## 7. Void-particle read-only information

`ParticlesEditorViewModel` returns no editable detail for the implicit void row and supplies the explanatory
`DetailMessage`. `ModelEditorDocumentView.axaml` currently places `DetailMessage` in the bottom `Auto` row of the
detail card in small muted body text, below an empty `DetailHost`.

Decision:

- Change the detail card's grid to `RowDefinitions="Auto,*"`: the `DetailMessage` row sits **above** `DetailHost`.
- Render `DetailMessage` with `FontSize="{DynamicResource Mocassin.SubtitleFontSize}"` (16 × scale),
  `LineHeight="{DynamicResource Mocassin.SubtitleLineHeight}"` (22 × scale), `TextWrapping="Wrap"`,
  `Foreground="{DynamicResource Mocassin.ForegroundBrush}"` (or `ForegroundStrongBrush` for the read-only
  heading role; chosen as `ForegroundBrush` for a readable paragraph), with a bottom margin of 8. It is visible
  only when non-null; when an editable detail exists, the row is zero-height and the detail fills the card.
- The rule applies to any null-detail `DetailMessage` (void particle and any other read-only/no-detail row), not a
  special-cased `ParticleDetailView`, so the shared editor framework stays consistent. The view model's
  `Detail == null` and `IsSelectedObjectReadOnly` behaviour and the existing `ParticleEditorTests` assertion stay
  unchanged.
- Add an accessible name to the message block (for example `Read-only object explanation`) and keep it non-focus
  reaching. `ui-visual-contract.md` §7.9 documents the top placement and subtitle typography.

## 8. Site 2D P1 preview bug

Diagnosis: in `CellSiteDetailView.axaml`, the projection uses an `ItemsControl` with a `Canvas` panel and binds
`Canvas.Left`/`Canvas.Top` on the `Ellipse` inside the `DataTemplate`. `ItemsControl` wraps each item in a
`ContentPresenter`; the `Canvas` positions those containers, which have no `Canvas.Left`/`Canvas.Top`, at `(0,0)`.
The `Ellipse` is not a direct child of the `Canvas`, so its attached properties are ignored and every point
overlaps as one 6 px blue dot in the upper-left corner. Changing the selected site or plane updates the point
collection but never moves the dot.

Decision:

- Add `CellSiteProjectionControl : Canvas` in
  `src/dotnet/Mocassin.App.Views/Editors/Sites/CellSiteProjectionControl.cs`, following the existing
  `KineticPathProjectionControl` pattern: bound to `CellSiteDetailViewModel`, width/height `SiteProjection.Canvas`
  (300), `Focusable=False`, `IsHitTestVisible=False`, accessible name `P1 projection`, and a help/summary text
  that names the plane and point count. It rebuilds ellipses on `ProjectionPoints.CollectionChanged` and sets
  `Canvas.SetLeft/Top` directly on the ellipses.
- Replace the `Border`/`ItemsControl` block in `CellSiteDetailView.axaml` with this control (keeping the 1 px
  border frame and 300 × 300 size). The control resolves its brushes with `ActualThemeVariant` and repaints on
  theme change, consistent with §2.
- Extend `SiteProjectionPointViewModel` with `IsSelectedOrbit` (derived from the selected site's current orbit
  `PositionIndices` in `CellSiteDetailViewModel.Preview.cs`). Render selected-orbit points larger (5 px radius)
  in `AccentBrush` and the other P1 positions smaller (3 px) in `ForegroundMutedBrush`; the size difference keeps
  the selected-site meaning from being colour-only. Changing the selected site changes which points are larger;
  changing the plane changes all coordinates; editing the candidate changes the candidate preview as today.
- Rebuilding the projection keeps the same deterministic points and coordinate system; `SiteProjection` is
  unchanged, and the existing `CellSiteEditorTests` projection determinism test continues to pass.

Tests: extend `CellSiteEditorTests` for `IsSelectedOrbit`; add a headless view test that asserts the realized
ellipses equal the point count, have non-identical positions (not all at `0,0`), stay inside the 300 px canvas,
and change when `SelectedPlane` changes and when another site is selected.

## 9. Files expected to change

Views/theme:

- `src/dotnet/Mocassin.App.Views/Themes/Palette.axaml`
- `src/dotnet/Mocassin.App.Views/Themes/HighContrast.axaml`
- `src/dotnet/Mocassin.App.Views/Styles/ShellStyles.axaml`
- `src/dotnet/Mocassin.App.Views/Theming/ThemeResource.cs` (new)
- `src/dotnet/Mocassin.App.Views/Editors/Matrix/MatrixControl.axaml.cs`
- `src/dotnet/Mocassin.App.Views/Editors/Energy/EnergyRingDiagramControl.cs`
- `src/dotnet/Mocassin.App.Views/Editors/Energy/Clusters/ClusterMiniPreviewControl.cs`
- `src/dotnet/Mocassin.App.Views/Editors/Transitions/Kmc/KineticPathProjectionControl.cs`
- `src/dotnet/Mocassin.App.Views/Editors/ModelEditorDocumentView.axaml`
- `src/dotnet/Mocassin.App.Views/Editors/ModelTableSurface.axaml.cs` (+ header style in `ModelTableSurface.axaml` if needed)
- `src/dotnet/Mocassin.App.Views/Editors/Structure/StructureSummaryView.axaml`
- `src/dotnet/Mocassin.App.Views/Editors/Particles/ParticleDetailView.axaml` (heading class)
- `src/dotnet/Mocassin.App.Views/Editors/Sites/CellSiteDetailView.axaml`
- `src/dotnet/Mocassin.App.Views/Editors/Sites/CellSiteProjectionControl.cs` (new)
- `src/dotnet/Mocassin.App.ViewModels/Editors/Sites/SiteProjectionPointViewModel.cs`
- `src/dotnet/Mocassin.App.ViewModels/Editors/Sites/CellSiteDetailViewModel.Preview.cs`
- `src/dotnet/Mocassin.App.Views/Editors/Lattice/DopingDetailView.axaml`
- `src/dotnet/Mocassin.App.Views/Editors/Lattice/DopingEditorAuxiliaryView.axaml`
- `src/dotnet/Mocassin.App.ViewModels/Editors/Lattice/DopingEditorViewModel.cs`
- `src/dotnet/Mocassin.App.Views/Editors/Lattice/OccupationExchangeDetailView.axaml`
- Editor heading files listed in §5.1 (the `TitleFontSize` sweep set).

Documentation:

- `dev/docs/development/ui-visual-contract.md` (§2 theme resolution, §3.1/§3.5/§11 inset token, §4 typography and
  labels, §6 normal state, §7.9 structure summary/matrix/detail message, §11.1 contrast pairs, §13 verification).
- No `ui-interaction-contract.md` change: no focus order, key handling, splitter, or layer behaviour changes.
  `ui-architecture.md` is not changed unless implementation reveals a new seam beyond the four custom controls.

Tests:

- `src/dotnet/Mocassin.App.Tests/Visual/ThemeContrastTests.cs` (new role, matrix/inset/ring pairs).
- `src/dotnet/Mocassin.App.Tests/Visual/MatrixThemeTests.cs` (new: light/dark/high-contrast realized matrix
  brushes, selected text, theme switch).
- `src/dotnet/Mocassin.App.Tests/Visual/CustomControlThemeTests.cs` (new: ring/cluster/kinetic theme resolution
  and theme-switch redraw).
- `src/dotnet/Mocassin.App.Tests/Visual/EditorTypographyTests.cs` (new: heading line-height and descender
  clipping in both themes and 1.5× compact, Doping/Occupation label strings, static label clipping sweep).
- `src/dotnet/Mocassin.App.Tests/Editors/ModelTableSurfaceTests.cs` (header sort indicator bounds).
- `src/dotnet/Mocassin.App.Tests/Editors/StructureEditors/StructureSummaryTests.cs` or
  `StructureEditorLayoutTests.cs` (summary rounded box chrome).
- `src/dotnet/Mocassin.App.Tests/Editors/Particles/` view layout test (void message top/subtitle; existing
  `ParticleEditorTests` remains).
- `src/dotnet/Mocassin.App.Tests/Editors/Sites/CellSiteEditorTests.cs` and `CellSiteProjectionTests.cs`
  (selected orbit flag; realized projection positions/dots/plane/site changes).
- Affected visual baselines in `src/dotnet/Mocassin.App.Tests/Visual/Baselines/`: regenerate the editor
  light/dark/high-contrast baselines affected by inset surfaces, heading line heights, the structure summary box,
  matrices, and labels; add site-energy light/dark/high-contrast captures to `EnergyEditorScreenshotTests` so the
  audited site-energy dark matrix is visually pinned as well as headless-tested.

## 10. Acceptance evidence

- `./tools/verify.sh all --require` at the freeze; focused red/green runs use the `Mocassin.App.Tests --filter`
  command from `gates.md`.
- `ThemeContrastTests` proves every new role/pair and the high-contrast override; `MatrixThemeTests` and
  `CustomControlThemeTests` fail before the theme-resolution fix in dark and pass after; the new heading test
  fails before the line-height fix; the projection and void-layout tests fail before their view fixes.
- Existing tests that must continue to pass unchanged: `HighlightedCellsUseTheSelectedTextRoleInHighContrast`,
  `CellSiteEditorTests.TheProjectionIsDeterministicAndFollowsTheSelectedPlane`,
  `StructureEditorLayoutTests`, `EditorCardLayoutTests`, `AccessibilityTests.ViewXamlUsesTokensInsteadOfColourLiterals`,
  `WelcomeCentringTests`, scroll-gutter tests, and all light/dark/high-contrast shell smoke tests.
- No new dependency, format, or project reference is introduced.

## 11. Risks, coordination, and open questions

Coordination and likely shared-file conflicts:

- **Package A:** owns shell commands, settings/dialog behaviour, and shell screenshots. Package C owns the palette,
  high-contrast dictionary, and `ShellStyles.axaml` token/style additions; Package A should consume the new
  `InsetBackground`/heading roles rather than redefining them. `Themes/Palette.axaml`, `HighContrast.axaml`,
  `Styles/ShellStyles.axaml`, `ThemeContrastTests`, and shell screenshot baselines are shared touchpoints. Shell
  list views with explicit transparent backgrounds are not changed.
- **Package B:** edits `ModelEditorDocumentView.axaml` (list action buttons/layout), `DopingDetailView.axaml`,
  `DopingEditorAuxiliaryView.axaml`, `OccupationExchangeDetailView.axaml`, `KineticTransitionDetailView.axaml`,
  `MetropolisTransitionDetailView.axaml`, `StableEnvironmentFormView.axaml`, `EnergyFilterTableView.axaml`, and
  `ClusterDetailView.axaml`. Package C also edits several of these for heading classes/labels (and
  `ModelEditorDocumentView.axaml` for the detail-message row). Merge order should be coordinated; a final merged
  branch must keep Package B's action/search/layout removals and Package C's heading/label/contrast changes.
- **Shared tests/baselines:** `ModelEditorScreenshotTests`, `EnergyEditorScreenshotTests`,
  `TransitionScreenshotTests`, `AccessibilityTests`, and `ThemeContrastTests` may be regenerated by A/B/C; each
  package should regenerate only its own additions after the merge and the final baselines are taken once.

Open questions for the design reviewer:

1. Approve `Mocassin.InsetBackground` (`#FFFFFF` light / `#1E1E1E` dark / `#000000` HC) and the global `ListBox`
   style applied to all non-transparent list boxes (including `ChoiceDialogView`), rather than a class on the 14
   editor lists. The global style is recommended because it prevents the same light-theme defect from reappearing
   in later editors.
2. Confirm the generic `DetailMessage` placement at the top of the detail card and subtitle typography should
   apply to every null-detail read-only row, not only the void particle. The shared-framework rule is recommended.
3. Confirm the Doping and Occupation-exchange short labels (`Primary`, `Dependent`, `Source`, `Target`) while
   accessible names keep the full wording; any additional label caught by the sweep will be reported in the
   implementation delta.
4. Confirm the selected-orbit emphasis on the site P1 projection (`IsSelectedOrbit`, larger accent dots) is the
   intended way to make the preview reflect the selected site. An alternative is rendering all points identically
   and relying only on the candidate/plane updates.
5. Confirm the unstable radial-shell heading placement remains with Package B/lead and is not pulled into this
   change.
