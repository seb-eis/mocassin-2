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
| Unstable radial-shell heading placement | Owned by Package B (`change/ui-b-editor`); the lead carries it on Package B's brief/tracked list because it is a layout-consistency item, not a colour/typography fix. Package C leaves it out and does not modify that heading. |

One rule is kept from the audit's "no colour-only meaning" requirement: every state remains readable through text,
glyph, or geometry in addition to colour. Density changes spacing only; high contrast changes colour and border
thickness only; no layout structure, focus order, or behaviour changes.

## 2. Theme resolution defect (root cause for dark matrices)

The five code-behind controls resolve resources through the theme-less overload:

- `src/dotnet/Mocassin.App.Views/Editors/Matrix/MatrixControl.axaml.cs`
- `src/dotnet/Mocassin.App.Views/Editors/Energy/EnergyRingDiagramControl.cs`
- `src/dotnet/Mocassin.App.Views/Editors/Energy/Clusters/ClusterMiniPreviewControl.cs`
- `src/dotnet/Mocassin.App.Views/Editors/Transitions/Kmc/KineticPathProjectionControl.cs`
- `src/dotnet/Mocassin.App.Views/Editors/Sites/CellSiteProjectionControl.cs` (new, introduced in §8)

`TryFindResource(key, out value)` resolves the palette's `Default` theme dictionary, which mirrors **Light**. In a
dark session these controls therefore draw Light colours: matrix headers use `#1F1F1F` on `#2D2D30` and cells use
`#333333` on `#2D2D30`, with `#E0E0E0` grid lines and `#CCE5FF` "selected" cells. That is the audit's "very bad
contrast" in all dark matrices. XAML `{DynamicResource}` views are unaffected because they resolve against the
control's actual theme variant.

High contrast is a merged-dictionary change in `AvaloniaThemeApplier`, not a `RequestedThemeVariant` change:
settings live-update through `settingsService.Changed += (_, updated) => themeApplier.Apply(updated)` while the
theme stays Dark or Light. `ActualThemeVariantChanged` therefore does not fire when HighContrast is toggled.
Code-behind controls must also react to resource changes.

Decision:

- Add one small internal resolver in `src/dotnet/Mocassin.App.Views/Theming/ThemeResource.cs` used by all five
  controls. It resolves a brush or thickness with the host control's `ActualThemeVariant` (the high-contrast
  merged dictionary and direct runtime thickness overrides are found before the active theme dictionary).
- Subscribe to **both** `ActualThemeVariantChanged` and `StyledElement.ResourcesChanged` on every one of the five
  controls. The resource-change path covers a live light/dark switch, a live high-contrast on/off toggle (merged
  dictionary add/remove), and a live border-thickness/density update without a theme-variant change. Events are
  coalesced to one UI-thread refresh when several resource notifications arrive for one settings apply.
- Refresh semantics:
  - `MatrixControl`, `KineticPathProjectionControl`, and `CellSiteProjectionControl` rebuild their child controls
    from re-resolved brushes and border/focus thicknesses on refresh. This updates realized cell borders,
    `ForegroundBrush`/`ForegroundStrongBrush`/`SelectedBackground`/`SelectedForeground`, and the 1 px versus 2 px
    `BorderThickness` in high contrast.
  - `EnergyRingDiagramControl` and `ClusterMiniPreviewControl` resolve their pens/brushes at `Render` time and
    call `InvalidateVisual()` on refresh, so the next frame uses the new theme/high-contrast roles.
  - Each control attaches refresh handlers on the control itself (no per-view duplication), and resolves again on
    `AttachedToVisualTree` so a control constructed before attachment never keeps a pre-attach fallback brush.
- Contract rule added to `ui-visual-contract.md` §2: code-behind brush lookup must use `ActualThemeVariant` and
  refresh on both `ActualThemeVariantChanged` and `ResourcesChanged`; theme-less lookup or variant-only refresh is
  a defect.
- No new matrix-specific colour tokens are introduced. The existing roles are sufficient once resolved in the
  active theme and the selected-cell foreground is fixed.
- Named acceptance evidence: `MatrixThemeTests.MatrixHighContrastToggleAfterRealizationRefreshesBrushesAndBorderThickness`
  and
  `CustomControlThemeTests.AllCustomDrawingControlsRefreshOnHighContrastToggleAfterRealization`
  (`EnergyRingDiagramControl`, `ClusterMiniPreviewControl`, `KineticPathProjectionControl`, and
  `CellSiteProjectionControl`) realize the control first, apply the opposite high-contrast setting through
  `AvaloniaThemeApplier`/`IThemeApplier`, pump the UI, assert the new brushes and border thickness, then toggle
  high contrast off and assert the original brushes/thickness return. The controls are also created in their
  target dark theme before the toggle so a pre-realization apply cannot mask a stale-brush bug.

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
background, white/black text as in §3.5; the existing highlighted-cell high-contrast test remains valid.
`MatrixThemeTests` additionally proves that toggling high contrast after realization changes the realized cell
colours and the grid/cell border from 1 px to 2 px and back. Active-cell focus keeps the contract's 2 px
`FocusBrush` ring; no new focus geometry or focus stop is added. Selection keeps its accessible name suffix
", selected" and every cell keeps its tooltip/accessibility name.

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
- Draw the meaningful cutoff boundary as a 2 px `AccentTextBrush` ring instead of `AccentBrush`, because
  `AccentBrush` `#007ACC` on the dark card `#2D2D30` is 2.86:1, below the 3:1 non-text floor. `AccentTextBrush` is
  the card-safe accent role: dark `#4DA6FF` on `#2D2D30` = 5.37:1; light `#005A9E` on `#F3F3F3` = 6.40:1; high
  contrast `#FFFFFF` on `#000000` = 21:1. `ui-visual-contract.md` §3.2 extends the `AccentTextBrush` use to
  accent-coloured content and diagram boundaries on a card or workspace.
- Keep the filtered/unfiltered point colours and the existing accessible summary text (`SummaryText`), with the
  authoritative numeric filter table as the non-visual equivalent. Update the control's help text when the
  summary/plane changes, if the summary changes; no point meaning is carried by colour alone.
- Contrast of muted lines on the card: dark `#9D9D9D` on `#2D2D30` = 5.06:1; light `#6F6F6F` on `#F3F3F3`
  = 4.53:1; high contrast `#E0E0E0` on `#000000` = 15.8:1; all exceed the 3:1 non-text floor. The cutoff ring
  pairs are 5.37:1 / 6.40:1 / 21:1 as above.
- Because this control is one of the five affected by §2, it resolves brushes with `ActualThemeVariant` and
  refreshes on both `ActualThemeVariantChanged` and `ResourcesChanged`. `ClusterMiniPreviewControl` and
  `KineticPathProjectionControl` receive the same resolution/refresh fix (their visible
  `BorderBrush`/`ForegroundStrongBrush` labels were also using Light in dark); so does the new
  `CellSiteProjectionControl` (§8).
- The unstable radial-shell heading placement is owned by Package B and is not changed here (see §1).

`ui-visual-contract.md` §11.1 adds the diagram-line pairs (`ForegroundMutedBrush` and `AccentTextBrush` on
`CardBackground`, 3:1 floor) and notes the theme-variant plus resource-change refresh rule.
`CustomControlThemeTests` covers the ring/cluster/kinetic/projection line and brush colours in light/dark and the
post-realization high-contrast on/off toggle.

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
  exchange, and doping detail (the complete `TitleFontSize` set in editor views).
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

| Location | Current | New visible label | Full accessible wording |
| --- | --- | --- | --- |
| Doping table columns (`DopingEditorViewModel.Columns`) | `Primary exchange`, `Dependent exchange` | `Primary`, `Dependent` | `Primary exchange`, `Dependent exchange` via new `ModelColumn.AccessibleHeader` |
| Doping detail labels (`DopingDetailView.axaml`) | `Primary exchange`, `Dependent exchange` | `Primary`, `Dependent` | existing `Doping primary exchange` / `Doping dependent exchange` automation names |
| Occupation-exchange detail labels (`OccupationExchangeDetailView.axaml`) | `Source particle`, `Target particle` | `Source`, `Target` | existing `Occupation-exchange source particle` / `Occupation-exchange target particle` automation names |

Accessible table-header path: `ModelColumn` gains an optional `AccessibleHeader` (defaulting to `Header`), and
`ModelTableSurface.BuildHeader` sets the header button name from `column.AccessibleHeader ?? column.Header` as
`"{accessible} column header"`. `DopingEditorViewModel.Columns` sets `AccessibleHeader` to the full wording for
the two shortened columns, so the visible short header remains `Primary`/`Dependent` while screen readers announce
`Primary exchange column header` / `Dependent exchange column header`. Every other column keeps its existing
single-string behaviour. Any further shortened table header discovered by the sweep must supply the full
`AccessibleHeader` in the same change.

Fixed-width form labels that can still exceed their column at 1.5× scale get `TextWrapping="Wrap"` in the sweep
rather than introducing new fixed column sizes. The sweep checks every editor detail/form at comfortable 1.0× and
compact 1.5×; any remaining clipped no-wrap static label is wrapped or shortened in the same change and listed in
the implementation report.

Sort indicator clipping in the particles table (`Vacancy`, `Index`, `Usage`) is a header layout defect in
`ModelTableSurface.BuildHeader`: the plain string `header + indicator` is clipped inside fixed-width header
buttons. Decision: build each header button's content as a two-column grid — a star-width `TextBlock` with
`TextTrimming="CharacterEllipsis"` for the header text and an always-visible Auto-width indicator `TextBlock`
(`▲`/`▼`, only present when active) — with the button's `HorizontalContentAlignment` stretched. The accessible
name uses the separate accessible-header path above (`"{column.AccessibleHeader ?? column.Header} column header"`).
No column width contract changes.

`ui-visual-contract.md` §4 adds the label/trimming and accessible-header note; `ModelTableSurfaceTests` pins the
indicator bounds and the full Doping header accessible names (`Primary exchange column header`,
`Dependent exchange column header`) alongside visible short headers; `EditorTypographyTests` pins the label
strings and no-clipping checks.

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
  `Foreground="{DynamicResource Mocassin.ForegroundBrush}"`, with a bottom margin of 8. It is visible only when
  non-null; when an editable detail exists, the row is zero-height and the detail fills the card.
- The rule applies to any null-detail `DetailMessage` (void particle and any other read-only/no-detail row), not a
  special-cased `ParticleDetailView`, so the shared editor framework stays consistent. The view model's
  `Detail == null` and `IsSelectedObjectReadOnly` behaviour and the existing `ParticleEditorTests` assertion stay
  unchanged.
- Keep the existing `AutomationProperties.Name="Editor selection explanation"` on the message block unchanged
  (it already exists in `ModelEditorDocumentView.axaml`); it stays non-focus reaching.
  `ui-visual-contract.md` §7.9 documents the top placement and subtitle typography.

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
- Replace the `Border`/`ItemsControl` block in `CellSiteDetailView.axaml` with this control (keeping the
  `BorderBrush`/`BorderThickness` token frame and 300 × 300 size; the frame is 1 px normally and 2 px in high
  contrast). The control is one of the five controls in §2: it resolves its brushes with `ActualThemeVariant` and
  rebuilds on both `ActualThemeVariantChanged` and `ResourcesChanged`, so a live light/dark/high-contrast change
  refreshes the ellipses.
- Extend `SiteProjectionPointViewModel` with `IsSelectedOrbit` (derived from the selected site's current orbit
  `PositionIndices` in `CellSiteDetailViewModel.Preview.cs`). Derive the orbit index with the existing preview
  fallback (`candidatePreview ?? currentPreview`) and guard the range: only when the resolved site index satisfies
  `0 <= index && index < preview.Orbits.Length` is the orbit `PositionIndices` set used; otherwise the selected
  orbit set is empty and every point degrades to "not selected" without throwing (covering a new site whose
  candidate preview is unavailable while the current preview is shown). Render selected-orbit points larger
  (5 px radius) in `AccentBrush` and the other P1 positions smaller (3 px) in `ForegroundMutedBrush`; the size
  difference keeps the selected-site meaning from being colour-only. Changing the selected site changes which
  points are larger and their radius/brush (the P1 whole-structure coordinates stay the same); changing the plane
  changes all coordinates; editing the candidate changes the candidate preview as today.
- Rebuilding the projection keeps the same deterministic points and coordinate system; `SiteProjection` is
  unchanged, and the existing `CellSiteEditorTests` projection determinism test continues to pass.

Tests: extend `CellSiteEditorTests` for `IsSelectedOrbit` including the out-of-range/new-site fallback; add a
headless view test (`CellSiteProjectionTests`) that asserts the realized ellipses equal the point count, have
non-identical positions (not all at `0,0`), stay inside the 300 px canvas, change positions when `SelectedPlane`
changes, and change selected-orbit emphasis (radius and brush) when another site is selected; include the control
in `CustomControlThemeTests` for dark-theme resolution and post-realization high-contrast on/off refresh.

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
- `src/dotnet/Mocassin.App.ViewModels/Editors/ModelTable/ModelColumn.cs` (optional `AccessibleHeader`)
- `src/dotnet/Mocassin.App.Views/Editors/Lattice/DopingDetailView.axaml`
- `src/dotnet/Mocassin.App.Views/Editors/Lattice/DopingEditorAuxiliaryView.axaml`
- `src/dotnet/Mocassin.App.ViewModels/Editors/Lattice/DopingEditorViewModel.cs` (short visible headers plus full `AccessibleHeader`)
- `src/dotnet/Mocassin.App.Views/Editors/Lattice/OccupationExchangeDetailView.axaml`
- Editor heading files listed in §5.1 (the `TitleFontSize` sweep set).

Documentation:

- `dev/docs/development/ui-visual-contract.md` (§2 theme-variant and resource-change refresh rule, §3.1/§3.5/§11
  inset token, §3.2 `AccentTextBrush` diagram-boundary use, §4 typography/labels/accessible header, §6 normal
  state, §7.9 structure summary/matrix/detail message, §11.1 contrast pairs, §13 verification).
- No `ui-interaction-contract.md` change: no focus order, key handling, splitter, or layer behaviour changes.
  `ui-architecture.md` is not changed unless implementation reveals a new seam beyond the five code-behind
  controls named in §2.

Tests:

- `src/dotnet/Mocassin.App.Tests/Visual/ThemeContrastTests.cs` (new role; matrix/inset/radial-line/cutoff pairs;
  high-contrast role override).
- `src/dotnet/Mocassin.App.Tests/Visual/MatrixThemeTests.cs` (new: light/dark/high-contrast realized matrix
  brushes, selected text, and `MatrixHighContrastToggleAfterRealizationRefreshesBrushesAndBorderThickness`:
  realize in target theme, toggle high contrast on and off through `IThemeApplier`/`AvaloniaThemeApplier`, assert
  new brushes and 1 px ↔ 2 px borders both ways).
- `src/dotnet/Mocassin.App.Tests/Visual/CustomControlThemeTests.cs` (new:
  `AllCustomDrawingControlsRefreshOnHighContrastToggleAfterRealization` over `EnergyRingDiagramControl`,
  `ClusterMiniPreviewControl`, `KineticPathProjectionControl`, and `CellSiteProjectionControl`; dark-theme
  resolution and post-realization high-contrast on/off refresh for each, asserting child-shape brushes where
  realized from a `Canvas` and sampled rendered pixels for the two `Render`-drawn controls).
- `src/dotnet/Mocassin.App.Tests/Visual/EditorTypographyTests.cs` (new: heading line-height and descender
  clipping in both themes and 1.5× compact, Doping/Occupation visible label strings, full Doping accessible
  header names, static label clipping sweep).
- `src/dotnet/Mocassin.App.Tests/Editors/ModelTableSurfaceTests.cs` (header sort indicator bounds and full
  `AccessibleHeader` accessible names with short visible headers).
- `src/dotnet/Mocassin.App.Tests/Editors/StructureEditors/StructureSummaryTests.cs` or
  `StructureEditorLayoutTests.cs` (summary rounded box chrome).
- `src/dotnet/Mocassin.App.Tests/Editors/Particles/` view layout test (void message top/subtitle and preserved
  `Editor selection explanation` name; existing `ParticleEditorTests` remains).
- `src/dotnet/Mocassin.App.Tests/Editors/Sites/CellSiteEditorTests.cs` and `CellSiteProjectionTests.cs`
  (selected orbit flag with out-of-range fallback; realized projection point count/positions, plane coordinate
  changes, and selected-site radius/brush changes).
- Affected visual baselines in `src/dotnet/Mocassin.App.Tests/Visual/Baselines/`: regenerate the editor
  light/dark/high-contrast baselines affected by inset surfaces, heading line heights, the structure summary box,
  matrices, and labels; add site-energy light/dark/high-contrast captures to `EnergyEditorScreenshotTests` so the
  audited site-energy dark matrix is visually pinned as well as headless-tested.

## 10. Acceptance evidence

- `./tools/verify.sh all --require` at the freeze; focused red/green runs use the `Mocassin.App.Tests --filter`
  command from `gates.md`.
- `ThemeContrastTests` proves every new role/pair and the high-contrast override; `MatrixThemeTests` and
  `CustomControlThemeTests` fail before the theme-resolution and live-high-contrast refresh fixes in dark and
  pass after; `EditorTypographyTests`/`ModelTableSurfaceTests` fail before the heading and accessible-header
  fixes; the projection and void-layout tests fail before their view fixes.
- Existing tests that must continue to pass unchanged: `HighlightedCellsUseTheSelectedTextRoleInHighContrast`,
  `CellSiteEditorTests.TheProjectionIsDeterministicAndFollowsTheSelectedPlane`,
  `StructureEditorLayoutTests`, `EditorCardLayoutTests`, `AccessibilityTests.ViewXamlUsesTokensInsteadOfColourLiterals`,
  `WelcomeCentringTests`, scroll-gutter tests, and all light/dark/high-contrast shell smoke tests.
- No new dependency, format, or project reference is introduced.

## 11. Risks, coordination, and review resolutions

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
  `ModelEditorDocumentView.axaml` for the detail-message row). Package B additionally owns the unstable
  radial-shell heading placement (recorded in §1 and carried on the Package B brief/tracked list by the lead), so
  that layout change does not fall through Package C. Merge order should be coordinated; a final merged branch
  must keep Package B's action/search/layout removals and heading-placement item, and Package C's
  heading/label/contrast changes.
- **Shared tests/baselines:** `ModelEditorScreenshotTests`, `EnergyEditorScreenshotTests`,
  `TransitionScreenshotTests`, `AccessibilityTests`, and `ThemeContrastTests` may be regenerated by A/B/C; each
  package should regenerate only its own additions after the merge and the final baselines are taken once.

Resolutions from the first design review (incorporated above):

1. **Live high-contrast refresh:** all five code-behind controls now resolve with `ActualThemeVariant` and refresh
   on both `ActualThemeVariantChanged` and `ResourcesChanged`; named high-contrast on/off post-realization tests
   cover `MatrixControl`, the ring/cluster render controls, the kinetic path projection, and the new cell-site
   projection.
2. **Accessible table header names:** `ModelColumn.AccessibleHeader` (default `Header`) preserves the full
   `Primary exchange`/`Dependent exchange` accessible names while the visible Doping headers stay `Primary`/
   `Dependent`; tests pin both.
3. **Control count/test gap:** §2/§4/§8/§9 consistently name the five controls including
   `CellSiteProjectionControl`, and all five are in the theme/refresh test set.
4. **Radial-shell heading ownership:** named as owned by Package B (`change/ui-b-editor`) in §1 and §11, not left
   to implicit lead routing.
5. **Design-note consistency:** the void message keeps the existing `Editor selection explanation` accessible
   name and uses `ForegroundBrush`; the projection frame uses the border tokens (1 px / 2 px HC); the selected
   orbit has an explicit range guard; the projection test distinguishes plane coordinate changes from
   selected-site radius/brush changes; the radial cutoff ring uses `AccentTextBrush` and the contrast statement
   covers every diagram line.

No open questions remain for the design reviewer; the review's approved choices (global inset `ListBox` style
including `ChoiceDialogView`, generic top-placed `DetailMessage`, short labels with full accessible names, and
selected-orbit emphasis) are settled in this revision.
