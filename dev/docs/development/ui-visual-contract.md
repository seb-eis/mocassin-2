# UI Visual Contract

This page is the normative home for the desktop application's visual language: colour roles, typography,
spacing, shape, states, surface chrome, and the accessibility floor. Behaviour at the keyboard and window edge is
normative in the [UI interaction contract](ui-interaction-contract.md); the project split and composition rules
are in [UI architecture](ui-architecture.md). When this page and a view disagree, this page wins.

It applies to `Mocassin.App.Views` and the view models those views bind to. It is a developer contract, not a
published style guide for third parties. The visual reference is the Visual Studio Code workbench structure; the
provenance and legal boundary are in §12.

## 1. Principles

1. **Structure over decoration.** The application is a chrome backdrop with separated cards, 1 px borders, and
   small gaps. There are no drop shadows, gradients, glass effects, or decorative illustrations.
2. **One token set, two themes.** Every colour is a named role. Light and dark define the same role names; a view
   never branches on the theme.
3. **Density and contrast are overrides, not forks.** Compact density changes spacing and control height only.
   High contrast changes colour and border thickness only. Neither may change layout structure, labels, focus
   order, or behaviour.
4. **Fluent templates remain the control implementation.** Fluent 12.1.6 remains the control implementation;
   the palette overrides Fluent resource keys and the app style sheet sets control properties from app tokens.
   The document tab strip overrides only the `TabControl` template to host its single-row horizontal strip and
   overflow buttons (§7.4). No `TabItem`, scrollbar, menu, tooltip, or context-menu template is introduced.
5. **The interaction contract is unchanged.** Tabs select with arrows/clicks, `Enter` on a tab strip is a no-op,
   the shell splitters keep their 6 px hit target and keyboard behaviour, the model-editor splitter uses its
   4 px editor rhythm, and overlays keep their layer/focus rules.
6. **Text and focus first.** A surface that cannot meet the contrast and focus floor in §11 is not acceptable,
   even if it matches the reference more closely.

## 2. Token architecture and precedence

| Layer | Home | Owns |
| --- | --- | --- |
| Base dimensions and typography fallback | `src/dotnet/Mocassin.App/App.axaml` | theme-independent doubles and thicknesses used before the first settings apply |
| Palette | `src/dotnet/Mocassin.App.Views/Themes/Palette.axaml` | `Mocassin.*` colour roles and the Fluent keys in §3.4, with `Light`, `Dark`, and a `Default` fallback |
| High contrast | `src/dotnet/Mocassin.App.Views/Themes/HighContrast.axaml` | every colour role and every overridden Fluent key, with the high-contrast values in §3.5 |
| Compact density | `src/dotnet/Mocassin.App.Views/Themes/Density.axaml` | compact spacing and control-height values |
| Icon geometry | `src/dotnet/Mocassin.App.Views/Icons/Icons.axaml` | theme-independent `Mocassin.Icon.*` `StreamGeometry` resources and their provenance (§5.2) |
| Runtime settings | `AvaloniaThemeApplier` | theme variant, font scale, fixed `SystemAccentColor`, comfortable/compact spacing, border thickness, and motion |
| Control styles | `src/dotnet/Mocassin.App.Views/Styles/ShellStyles.axaml` | padding, alignment, radius, border, and state setters that consume the tokens |

Rules:

- Views consume `Mocassin.*` tokens. A literal colour in a view is a defect, except `Transparent`; the modal
  scrim uses the `Mocassin.OverlayScrim` token.
- Every colour token lives in the palette, not in `App.axaml`. A direct application resource outranks a theme
  dictionary, so leaving a colour in `App.axaml` would silently defeat the palette.
- `App.axaml` keeps only theme-independent fallbacks: font sizes, radius, padding, gap, and transitions. Runtime
  values written by `AvaloniaThemeApplier` are authoritative after settings load.
- The palette also provides a `Default` theme dictionary that mirrors `Light`, for hosts that report no theme
  variant. `Light` and `Dark` are authoritative.
- High contrast is a merged dictionary applied after the palette. It must define every key in §3.4, not a subset,
  so that no palette colour leaks into a high-contrast session.
- Compact density is a merged dictionary and is also written by `AvaloniaThemeApplier`. The two must agree; the
  applier's direct values win at runtime.
- Card chrome is opt-in. A region or overlay card sets its background, border, and radius explicitly or through
  a `region-card`/`overlay-card` class. Do not keep a universal `Border` selector that adds a border to every
  nested `Border`, banner, or separator.
- Effective precedence, highest first:
  1. direct application resources written by `AvaloniaThemeApplier` (font scale, `SystemAccentColor`, runtime
     density, border thickness, motion);
  2. the high-contrast merged dictionary;
  3. the compact-density merged dictionary;
  4. the active light/dark palette theme dictionary;
  5. the stock Fluent theme.
- Code-behind resource lookup for custom-drawn or imperatively built controls must resolve against the element's
  `ActualThemeVariant` and refresh on both `ActualThemeVariantChanged` and `ResourcesChanged`, coalescing multiple
  notifications into one UI-thread refresh. `ResourcesChanged` is required because high contrast is a merged
  dictionary add/remove without a requested-theme-variant change; theme-less `TryFindResource(key, out value)`
  resolves the Light-mirroring `Default` dictionary and is a defect.
- The accent is a **fixed family**, not a runtime selection. There is no user-facing accent setting and no
  per-accent overlay. The fixed base roles, the fixed Fluent derived colours, and the shipped-control alias
  keys live in the palette `Light`/`Dark` theme dictionaries (with `Default` mirroring `Light`).
  `HighContrast.axaml` overrides the same keys after the palette. The one direct runtime accent resource is
  `SystemAccentColor` (`#007ACC`, or `#FFD700` under high contrast), because Fluent's resource provider would
  otherwise supply the platform accent. Target styles for the selected `TreeViewItem` use the palette tokens;
  they are not a runtime accent overlay.
- Precedence for accent values: high-contrast merged dictionary over the palette theme dictionary; the
  palette over the stock Fluent theme; direct `SystemAccentColor` for the Fluent base provider. Density never
  changes an accent role. §3.6 is the complete accent model.

## 3. Colour roles

### 3.1 Surfaces

| Token | Dark | Light | Use |
| --- | --- | --- | --- |
| `Mocassin.ChromeBackground` | `#1E1E1E` | `#F3F3F3` | shell backdrop, menu bar, splitter gaps |
| `Mocassin.WorkspaceBackground` | `#252526` | `#FFFFFF` | region cards, document content, editor surface, tab strips |
| `Mocassin.CardBackground` | `#2D2D30` | `#F3F3F3` | palette, settings, dialogs, notifications, nested cards |
| `Mocassin.InsetBackground` | `#1E1E1E` | `#FFFFFF` | nested list, filter, offset, and scrollable box surfaces (`ListBox`) |
| `Mocassin.BorderBrush` | `#3C3C3C` | `#E0E0E0` | 1 px card and control borders |
| `Mocassin.InputBackground` | `#3C3C3C` | `#FFFFFF` | `TextBox` and `ComboBox` fill |
| `Mocassin.InputBorderBrush` | `#3C3C3C` | `#CECECE` | input border when not focused |
| `Mocassin.MenuBackground` | `#1E1E1E` | `#F3F3F3` | menu bar |
| `Mocassin.TabActiveBackground` | `#252526` | `#FFFFFF` | selected tab; equals `WorkspaceBackground` |
| `Mocassin.TabInactiveBackground` | `#2D2D30` | `#ECECEC` | unselected tab |
| `Mocassin.OverlayScrim` | `#66000000` | `#66000000` | modal scrim behind palette, settings, and dialogs |

The shell backdrop and the gaps between cards use `ChromeBackground`. A region card uses
`WorkspaceBackground` and a 1 px `BorderBrush`. A nested card or modal surface uses `CardBackground`. This is
what makes the separated parts read as raised boxes without shadows.

The tab strip is **not** a separate surface. It shares `WorkspaceBackground` with the open document or console
content, so the selected tab is continuous with the content (no gap, no bottom border, no strip colour). The
former `Mocassin.TabStripBackground` role is retired; a tab strip on another surface is a contract change, not
a new token. The realized tab fills and text come from the Fluent `TabItemHeader*` keys in §3.4; each pair must
equal the `Mocassin.Tab*` role of the same state (§7.4).

### 3.2 Text and accent

| Token | Dark | Light | Use |
| --- | --- | --- | --- |
| `Mocassin.ForegroundBrush` | `#D4D4D4` | `#333333` | body text |
| `Mocassin.ForegroundStrongBrush` | `#FFFFFF` | `#1F1F1F` | headings, active tab, emphasised values |
| `Mocassin.ForegroundMutedBrush` | `#9D9D9D` | `#6F6F6F` | captions, secondary text, inactive tabs |
| `Mocassin.DisabledForegroundBrush` | `#6B6B6B` | `#9A9A9A` | disabled text |
| `Mocassin.DisabledBackgroundBrush` | `#2A2A2A` | `#EDEDED` | disabled control fill |
| `Mocassin.AccentBrush` | `#007ACC` | `#007ACC` | accent fill, accent-button fill, decorative splitter line |
| `Mocassin.AccentTextBrush` | `#4DA6FF` | `#005A9E` | accent-coloured text, links, and content/diagram boundaries on a card or workspace |
| `Mocassin.OnAccentBrush` | `#FFFFFF` | `#FFFFFF` | text and glyphs on an accent fill |
| `Mocassin.FocusBrush` | `#248DD3` | `#007ACC` | focus ring, focus border, selected-pipe indicator |
| `Mocassin.TabActiveForeground` | `#FFFFFF` | `#1F1F1F` | selected tab text |
| `Mocassin.TabInactiveForeground` | `#9D9D9D` | `#616161` | unselected tab text |

The accent family is fixed: `AccentBrush` is `#007ACC`; `OnAccentBrush` is white; `FocusBrush` is `#248DD3`
dark / `#007ACC` light; `AccentTextBrush` is `#4DA6FF` dark / `#005A9E` light. These are contrast-safe roles,
not selectable accents. A filled accent surface always uses `OnAccentBrush`; a focus ring or selected-pipe
indicator uses `FocusBrush`. The accent setting is removed; §3.6 defines the fixed values, palette delivery,
Fluent alias delivery, high-contrast overrides, and theme-switch behaviour.

### 3.3 States and status

| Token | Dark | Light | Use |
| --- | --- | --- | --- |
| `Mocassin.HoverBackground` | `#37373D` | `#E8E8E8` | pointer-over fill |
| `Mocassin.PressedBackground` | `#2A2D2E` | `#DCDCDC` | pressed fill |
| `Mocassin.SelectedBackground` | `#094771` | `#CCE5FF` | selected list row, combo item, or tree row |
| `Mocassin.SelectedForeground` | `#FFFFFF` | `#1F1F1F` | text on `SelectedBackground` |
| `Mocassin.ErrorForeground` | `#F48771` | `#A1260D` | inline errors and error glyphs |
| `Mocassin.WarningForeground` | `#CCA700` | `#A15C00` | warnings |
| `Mocassin.SuccessForeground` | `#89D185` | `#1B5E20` | success text |
| `Mocassin.InfoForeground` | `#75BEFF` | `#0B4F8A` | informational text |
| `Mocassin.ErrorBackground` | `#3A1D1D` | `#FDECEA` | error banner fill |
| `Mocassin.WarningBackground` | `#3A2F12` | `#FFF4CE` | read-only or warning banner fill |
| `Mocassin.SuccessBackground` | `#1E3A24` | `#E8F5E9` | success banner fill |
| `Mocassin.ErrorBorderBrush` | `#F48771` | `#C62828` | error banner border |
| `Mocassin.WarningBorderBrush` | `#CCA700` | `#B26A00` | warning banner border |
| `Mocassin.SuccessBorderBrush` | `#89D185` | `#2E7D32` | success banner border |
| `Mocassin.StatusBarBackground` | `#007ACC` | `#007ACC` | status bar |
| `Mocassin.StatusBarForeground` | `#FFFFFF` | `#FFFFFF` | status bar text, glyphs, and progress |

These are the fixed values in both themes. `StatusBarBackground` is `#007ACC` with white
`StatusBarForeground`; the selected row/tree/combo roles use the existing `SelectedBackground` /
`SelectedForeground` palette values. There is no per-accent selection tint. The status bar is the one
full-accent chrome surface. Severity is conveyed by its existing glyph and text, not by colour: all status-bar
glyphs and text use `StatusBarForeground`. This deliberately replaces the old per-severity colours, which did
not meet contrast on a dark bar.

### 3.4 Fluent resource keys

The palette overrides these Fluent 12.1.6 keys so stock controls follow the palette without new templates.
These are the keys the palette is expected to override; adding a key is a contract change and a test update.

| Group | Keys |
| --- | --- |
| Global text and surfaces | `SystemControlForegroundBaseHighBrush`, `SystemControlForegroundBaseMediumBrush`, `SystemControlForegroundBaseMediumLowBrush`, `SystemControlForegroundBaseLowBrush`, `SystemControlForegroundChromeWhiteBrush`, `SystemControlBackgroundAltHighBrush`, `SystemControlBackgroundChromeMediumLowBrush`, `SystemControlTransientBackgroundBrush`, `SystemControlTransientBorderBrush`, `SystemControlDisabledBaseMediumLowBrush`, `SystemControlDisabledBaseLowBrush`, `SystemControlDisabledChromeDisabledLowBrush` |
| Accent and selection | `SystemAccentColorLight1`, `SystemAccentColorLight2`, `SystemAccentColorLight3`, `SystemAccentColorDark1`, `SystemAccentColorDark2`, `SystemAccentColorDark3`, `SystemControlHighlightAccentBrush`, `SystemControlHighlightAltBaseHighBrush`, `SystemControlForegroundAccentBrush`, `SystemControlHighlightAccent2RevealBackgroundBrush`, `SystemControlHighlightAccent3RevealBackgroundBrush`, `SystemControlHighlightAltChromeWhiteBrush`, `SystemControlHighlightChromeWhiteBrush`, `SystemControlFocusVisualPrimaryBrush`, `SystemControlFocusVisualSecondaryBrush`, `SystemControlHighlightListLowBrush`, `SystemControlHighlightListMediumBrush`, `SystemControlHighlightListAccentLowBrush`, `SystemControlHighlightListAccentMediumBrush`, `SystemControlHighlightListAccentHighBrush` |
| Button | `ButtonBackground`, `ButtonBackgroundPointerOver`, `ButtonBackgroundPressed`, `ButtonBackgroundDisabled`, `ButtonForeground`, `ButtonForegroundPointerOver`, `ButtonForegroundPressed`, `ButtonForegroundDisabled`, `ButtonBorderBrush`, `ButtonBorderBrushPointerOver`, `ButtonBorderBrushPressed`, `ButtonBorderBrushDisabled`, `ButtonBorderThemeThickness` |
| Accent button | `AccentButtonBackground`, `AccentButtonBackgroundPointerOver`, `AccentButtonBackgroundPressed`, `AccentButtonBackgroundDisabled`, `AccentButtonForeground`, `AccentButtonForegroundPointerOver`, `AccentButtonForegroundPressed`, `AccentButtonForegroundDisabled`, `AccentButtonBorderBrush`, `AccentButtonBorderBrushPointerOver`, `AccentButtonBorderBrushPressed`, `AccentButtonBorderBrushDisabled` |
| Text input | `TextControlForeground`, `TextControlForegroundPointerOver`, `TextControlForegroundFocused`, `TextControlForegroundDisabled`, `TextControlBackground`, `TextControlBackgroundPointerOver`, `TextControlBackgroundFocused`, `TextControlBackgroundDisabled`, `TextControlBorderBrush`, `TextControlBorderBrushPointerOver`, `TextControlBorderBrushFocused`, `TextControlBorderBrushDisabled`, `TextControlPlaceholderForeground`, `TextControlPlaceholderForegroundPointerOver`, `TextControlPlaceholderForegroundFocused`, `TextControlPlaceholderForegroundDisabled`, `TextControlSelectionHighlightColor` |
| Combo box | `ComboBoxBackground`, `ComboBoxBackgroundPointerOver`, `ComboBoxBackgroundPressed`, `ComboBoxBackgroundDisabled`, `ComboBoxForeground`, `ComboBoxForegroundFocused`, `ComboBoxForegroundDisabled`, `ComboBoxBorderBrush`, `ComboBoxBorderBrushPointerOver`, `ComboBoxBorderBrushPressed`, `ComboBoxBorderBrushDisabled`, `ComboBoxDropDownBackground`, `ComboBoxDropDownBorderBrush`, `ComboBoxDropDownGlyphForeground`, `ComboBoxDropDownGlyphForegroundFocused`, `ComboBoxDropDownGlyphForegroundFocusedPressed`, `ComboBoxDropDownGlyphForegroundDisabled`, `ComboBoxItemBackground`, `ComboBoxItemBackgroundPointerOver`, `ComboBoxItemBackgroundPressed`, `ComboBoxItemBackgroundDisabled`, `ComboBoxItemBackgroundSelected`, `ComboBoxItemBackgroundSelectedPointerOver`, `ComboBoxItemBackgroundSelectedPressed`, `ComboBoxItemBackgroundSelectedDisabled`, `ComboBoxItemForeground`, `ComboBoxItemForegroundPointerOver`, `ComboBoxItemForegroundPressed`, `ComboBoxItemForegroundDisabled`, `ComboBoxItemForegroundSelected`, `ComboBoxItemForegroundSelectedPointerOver`, `ComboBoxItemForegroundSelectedPressed`, `ComboBoxItemForegroundSelectedDisabled` |
| Tab item | `TabItemHeaderBackgroundUnselected`, `TabItemHeaderBackgroundUnselectedPointerOver`, `TabItemHeaderBackgroundUnselectedPressed`, `TabItemHeaderBackgroundSelected`, `TabItemHeaderBackgroundSelectedPointerOver`, `TabItemHeaderBackgroundSelectedPressed`, `TabItemHeaderBackgroundDisabled`, `TabItemHeaderForegroundUnselected`, `TabItemHeaderForegroundUnselectedPointerOver`, `TabItemHeaderForegroundUnselectedPressed`, `TabItemHeaderForegroundSelected`, `TabItemHeaderForegroundSelectedPointerOver`, `TabItemHeaderForegroundSelectedPressed`, `TabItemHeaderForegroundDisabled`, `TabItemHeaderSelectedPipeFill`, `TabItemMinHeight`, `TabItemHeaderMargin` |
| Menu and flyout | `MenuFlyoutPresenterBackground`, `MenuFlyoutPresenterBorderBrush`, `MenuFlyoutItemBackgroundPointerOver`, `MenuFlyoutItemBackgroundPressed`, `MenuFlyoutItemForeground`, `MenuFlyoutItemForegroundPointerOver`, `MenuFlyoutItemForegroundPressed`, `MenuFlyoutItemForegroundDisabled`, `MenuFlyoutItemKeyboardAcceleratorTextForeground`, `MenuFlyoutItemKeyboardAcceleratorTextForegroundPointerOver`, `MenuFlyoutItemKeyboardAcceleratorTextForegroundPressed`, `MenuFlyoutItemKeyboardAcceleratorTextForegroundDisabled` |
| Shipped-control aliases | `CheckBoxCheckBackgroundFillChecked`, `CheckBoxCheckBackgroundFillIndeterminate`, `CheckBoxCheckBackgroundStrokeIndeterminate`, `CheckBoxCheckGlyphForegroundChecked`, `CheckBoxCheckGlyphForegroundCheckedPointerOver`, `CheckBoxCheckGlyphForegroundCheckedPressed`, `CheckBoxCheckGlyphForegroundIndeterminate`, `CheckBoxCheckGlyphForegroundIndeterminatePointerOver`, `CheckBoxCheckGlyphForegroundIndeterminatePressed`, `SliderThumbBackground`, `SliderTrackValueFill`, `SliderTrackValueFillPointerOver`, `SliderTrackValueFillPressed`, `TreeViewItemBackgroundSelected`, `TreeViewItemBackgroundSelectedPointerOver`, `TreeViewItemBackgroundSelectedPressed`, `CheckBoxForegroundUncheckedPressed`, `CheckBoxCheckBackgroundFillUncheckedPressed`, `CheckBoxCheckBackgroundFillCheckedDisabled`, `CheckBoxCheckBackgroundFillIndeterminateDisabled`, `CheckBoxCheckGlyphForegroundCheckedDisabled`, `CheckBoxCheckGlyphForegroundIndeterminateDisabled` |

These keys are the fixed palette baseline. The fixed accent family, the six derived Fluent colours, and the
shipped-control alias keys live in the palette `Light`/`Dark` theme dictionaries (with `Default` mirroring
`Light`); `HighContrast.axaml` overrides the same keys. There is no per-accent overlay and no
`ActualThemeVariantChanged` reapply. The `TreeViewItemForegroundSelected*` aliases are deliberately not in this
table: the palette alias key does not reach `PART_HeaderPresenter.Foreground`, so §3.6 delivers the selected
TreeView foreground with targeted styles instead. The six `SystemAccentColorLight1`/`Light2`/`Light3`/
`Dark1`/`Dark2`/`Dark3` keys are **`Color`** resources in `Default`, `Light`, `Dark`, and high contrast, not
`SolidColorBrush` resources; the tests assert the type. `CheckBoxForegroundUncheckedPressed` is a palette
alias at `#D4D4D4` dark / `#333333` light (HC `#FFFFFF`). The three disabled label aliases
`CheckBoxForegroundUncheckedDisabled`/`CheckedDisabled`/`IndeterminateDisabled` are **HC-only overrides**
(`#A0A0A0`), not palette `Light`/`Dark` keys: no shipped surface disables a CheckBox, and Fluent's non-HC
captured disabled label is low contrast. Adding a key to this table remains a contract change and a test
update.

Check boxes, radio buttons, sliders, toggles, progress bars, and tooltips keep their Fluent templates. Their
text, accent, and selection keys resolve through the global entries above; the CheckBox/Slider alias keys are
defined in the palette because Fluent's `StaticResource` aliases capture the base brushes at load. The TreeView
selected foreground uses the targeted style in §3.6. A control that still shows a Fluent blue or the platform
accent after these palette/targeted-style rules is a defect in the key list, not a reason to add a template.

### 3.5 High contrast

When high contrast is enabled, every token in §3.1–§3.3 and every key in §3.4 is overridden by
`HighContrast.axaml`:

| Role | High-contrast value |
| --- | --- |
| All backgrounds (`Chrome`, `Workspace`, `Card`, `Inset`, `Input`, menu, tab strip, status bar, banners) | `#000000` |
| All borders, focus rings, accent fill, selected pipe, active tab indicator | `#FFD700` |
| Body and heading text, status text | `#FFFFFF` |
| Muted text | `#E0E0E0` |
| Disabled foreground | `#A0A0A0` |
| Text and glyphs on an accent fill | `#000000` |
| Hover and pressed fill | `#FFD700` with `#000000` foreground |
| Selected fill | `#FFD700` with `#000000` foreground |
| Overlay scrim | `#000000` |
| Border and focus thickness | `2` |

High contrast keeps the dark/light selection underneath; it is a colour and border override, not a third layout.
The existing `HighContrast` and `Density` dictionaries remain merged dictionaries applied by
`AvaloniaThemeApplier`; their precedence over the palette is mandatory and tested. `HighContrast.axaml` also
defines `Mocassin.FocusBrush` (`#FFD700`), the six `SystemAccentColorLight1`/`Light2`/`Light3`/
`Dark1`/`Dark2`/`Dark3` colours as `<Color>` resources (`#FFD700`), `SystemControlForegroundAccentBrush`
(`#FFD700`), the two accent reveal brushes (`#FFD700`), the shipped-control alias keys from §3.6
(`#FFD700` fills/tracks and `#000000` glyphs/text), `SystemControlFocusVisualPrimaryBrush` (`#FFD700`),
`SystemControlFocusVisualSecondaryBrush` (`#000000`), `SystemControlHighlightAltChromeWhiteBrush`
(`#000000`), `SystemControlHighlightChromeWhiteBrush` (`#000000`), and
`SystemControlForegroundChromeWhiteBrush` (`#000000`). The unchecked-pressed check-box **box** fill is `#FFD700`; its label sits on the transparent
row/card (`#000000`), so the label foreground is `#FFFFFF`, not black. Checked/indeterminate disabled fills are
`#000000` with `#A0A0A0` glyphs, and the disabled label aliases
(`CheckBoxForegroundUncheckedDisabled`/`CheckedDisabled`/`IndeterminateDisabled`) are `#A0A0A0`. The
high-contrast dictionary is merged after the palette, so it overrides the fixed accent family; the targeted
TreeView style consumes `Mocassin.SelectedBackground`/`SelectedForeground`, which are black/gold in
high contrast. There is no selected-accent state to leak.

### 3.6 Accent propagation

The accent is a fixed family. There is no user-facing accent selection, no `AccentPalette`, no per-accent
derivation, and no runtime accent overlay. The fixed values live in the palette `Light`/`Dark` theme
dictionaries (with `Default` mirroring `Light`), and `HighContrast.axaml` overrides the same keys. The one
direct runtime accent resource is `SystemAccentColor`: `#007ACC` normally, `#FFD700` under high contrast.
Fluent's `SystemAccentColors` provider derives its shades from the platform accent, so the palette must define
the derived colours and the shipped-control alias keys itself. Targeted `TreeViewItem` styles use the palette
tokens for the realized selected foreground.

**Fixed values.**

| Role | Dark | Light | Notes |
| --- | --- | --- | --- |
| `Mocassin.AccentBrush`, `Mocassin.StatusBarBackground` | `#007ACC` | `#007ACC` | fixed fill/status |
| `Mocassin.OnAccentBrush`, `Mocassin.StatusBarForeground` | `#FFFFFF` | `#FFFFFF` | 4.51:1 on `#007ACC`; keep the white VS Code treatment |
| `Mocassin.FocusBrush`, `SystemControlHighlightAccentBrush`, `TextControlBorderBrushFocused` | `#248DD3` | `#007ACC` | splitter focus adorner, tab selected pipe, text-input focus; 3:1+ on the paired surfaces |
| `SystemControlFocusVisualPrimaryBrush` / `SecondaryBrush` | `#FFFFFF` / `#000000` | `#000000` / `#FFFFFF` | neutral Fluent focus ring; HC `#FFD700`/`#000000` |
| `Mocassin.AccentTextBrush` | `#4DA6FF` | `#005A9E` | 4.5:1+ on chrome/workspace/card |
| `Mocassin.SelectedBackground` / `SelectedForeground` | `#094771` / `#FFFFFF` | `#CCE5FF` / `#1F1F1F` | existing palette values |
| `CheckBoxForegroundUncheckedPressed` | `#D4D4D4` | `#333333` | pressed label on the card; HC `#FFFFFF` |
| `SystemControlHighlightAccent2/3RevealBackgroundBrush` | `#094771` | `#CCE5FF` | tree selected fill aliases |
| `TextBox.SelectionBrush` / `SelectionForegroundBrush` | `#007ACC` / `#FFFFFF` | `#007ACC` / `#FFFFFF` | text selection pair |
| `ProgressBar.Foreground` (dialog progress) | `#248DD3` | `#007ACC` | `SystemControlHighlightAccentBrush` |
| `SystemAccentColorLight1` / `Light2` / `Light3` | `#3A9CDD` | `#0090F0` | derived hover states; type `Color` |
| `SystemAccentColorDark1` | `#248CD1` | `#005994` | derived pressed state; type `Color` |
| `SystemAccentColorDark2` / `Dark3` | `#248CD1` | `#003F6A` / `#002138` | completeness; type `Color`; `Dark2` has an unshipped `CalendarButton` consumer |

The neutral focus pair is measured by layer: the **2 px primary** ring must meet 3:1 against the adjacent
control surface, and the **inner 1 px secondary** ring must meet 3:1 against the 2 px primary, not against the
card surface. The secondary values are not expected to pass against the surface. `Mocassin.FocusBrush` is
consumed by the splitter focus adorners, the document/console selected-tab top indicator (the existing
`PART_SelectedPipe`, moved to the tab's top edge), the tab focus adorner, and the text-input focus border; it is
not an unused role. The `TabItemHeaderSelectedPipeFill` palette value is the same `FocusBrush` value in each
theme. The dialog `ProgressBar` uses `SystemControlHighlightAccentBrush`, which is the same fixed
focus/control value.

**Fluent alias delivery (M-6).** Avalonia 12.1.6 resolves the shipped control template parts through alias keys
that Fluent defines as `StaticResource` aliases. Overlaying only the upstream base key does not reach the
realized part. The design uses three proven mechanisms:

1. **Load-order capture is rejected as the sole mechanism.** A scratch probe defined `SystemAccentColor` before
   `FluentTheme` loaded. `CheckBoxCheckBackgroundFillChecked`, `SliderThumbBackground`,
   `SliderTrackValueFill`, and `TreeViewItemBackgroundSelected` captured that colour; glyphs captured white,
   and the tree captured the colour at 0.6/0.8 opacity. That proves load-order capture exists, but it cannot
   express the distinct selected fill/focus values and cannot follow Light/Dark or high contrast.
2. **Palette alias keys for the shipped CheckBox and Slider.** The palette `Light`/`Dark` dictionaries define
   `CheckBoxCheckBackgroundFillChecked`, `CheckBoxCheckBackgroundFillIndeterminate`,
   `CheckBoxCheckBackgroundStrokeIndeterminate`, the checked/indeterminate `CheckBoxCheckGlyphForeground*`
   keys, `SliderThumbBackground`, and `SliderTrackValueFill*`. A probe confirmed the realized
   `CheckBox.NormalRectangle.Background`, `CheckGlyph.Fill`, `Slider.Thumb.Background`, and slider
   `PART_DecreaseButton.Background` use these values and switch with the Light/Dark dictionaries. A targeted
   style cannot override the Slider thumb because the Fluent template sets its `Background` as a local value;
   the alias key is the correct delivery point.
3. **Targeted `TreeViewItem` styles for the realized selected foreground.** A probe confirmed the palette alias
   key reaches `PART_LayoutRoot.Background`, but not `PART_HeaderPresenter.Foreground`. `ShellStyles.axaml`
   therefore uses these exact selectors:
   - `TreeViewItem:selected /template/ Border#PART_LayoutRoot`
   - `TreeViewItem:selected /template/ Border#PART_LayoutRoot:pointerover`
   - `TreeViewItem:pressed:selected /template/ Border#PART_LayoutRoot:pointerover`
   - `TreeViewItem:selected /template/ ContentPresenter#PART_HeaderPresenter` (direct descendant; **not**
     `Border#PART_LayoutRoot > ContentPresenter#PART_HeaderPresenter`, which cannot match because the
     presenter's visual parent is `Grid#PART_Header`)
   - `TreeViewItem:selected /template/ ToggleButton#PART_ExpandCollapseChevron /template/ Path#ChevronPath`
     (the chevron uses `TreeViewItemForeground`, so the selected row must set the chevron `Fill` explicitly)

   The row styles set `Background` from `Mocassin.SelectedBackground`; the header and chevron styles set
   `Foreground`/`Fill` from `Mocassin.SelectedForeground`. The probes reached the realized layout root, header
   presenter, and chevron. This is a targeted style, not a control template.

No shipped control keeps the platform accent. No broad custom template is required. The `ComboBoxItem*` keys
are already palette keys and reach the ComboBox realized parts.

**High contrast.** `HighContrast.axaml` defines the same fixed family: base roles, `SystemAccentColorLight1`/
`Light2`/`Light3`/`Dark1`/`Dark2`/`Dark3` as **`Color`** resources (`#FFD700`), `SystemControlForegroundAccentBrush`,
the reveal brushes, `SystemControlFocusVisualPrimaryBrush` (`#FFD700`), `SystemControlFocusVisualSecondaryBrush`
(`#000000`), `SystemControlHighlightAltChromeWhiteBrush`, `SystemControlHighlightChromeWhiteBrush`,
`SystemControlForegroundChromeWhiteBrush` (`#000000`), and the shipped-control alias keys (`#FFD700`
fills/tracks and `#000000` glyphs/text). The unchecked-pressed check-box **box** fill is `#FFD700`; its label
sits on the black row/card and uses `#FFFFFF`. Checked/indeterminate disabled fills are `#000000` with
`#A0A0A0` glyphs and labels. The palette alias keys are
overridden by the merged high-contrast dictionary; the targeted TreeView style uses
`Mocassin.SelectedBackground`/`SelectedForeground` (black/gold) and also sets the selected chevron `Fill`. The
TextBox selection pair is `#FFD700`/`#000000`.

**Theme switch.** The fixed Light/Dark role values live in the palette theme dictionaries, so an actual
Light/Dark switch updates the base roles, the derived Fluent colours, and the CheckBox/Slider alias keys
automatically. The targeted TreeView style consumes the same palette tokens and updates with the theme. The
only runtime `SystemAccentColor` value is theme-independent (`#007ACC`), except high contrast (`#FFD700`).
There is no `ActualThemeVariantChanged` accent reapply because there is no runtime accent overlay.

**Accent text is resource-only.** `Mocassin.AccentTextBrush` has no current view consumer. The palette and
contrast tests prove the token; they do not prove a rendered link or accent-text surface, and the screenshot
set must not claim one. Adding a link surface is deferred.

## 4. Typography

| Token | Comfortable | Compact | Use |
| --- | --- | --- | --- |
| `Mocassin.DisplayFontSize` | `28 × scale` | `28 × scale` | welcome title |
| `Mocassin.TitleFontSize` | `20 × scale` | `20 × scale` | settings and dialog titles |
| `Mocassin.SubtitleFontSize` | `16 × scale` | `16 × scale` | welcome subtitle, dialog subtitle |
| `Mocassin.BodyFontSize` | `14 × scale` | `14 × scale` | body, controls, menus |
| `Mocassin.CaptionFontSize` | `12 × scale` | `12 × scale` | captions, hints, path text, status bar |

- Font family is the application default (Inter with the platform fallback). No font is shipped or downloaded.
- Body line height is `20 × scale`; caption line height is `16 × scale`; titles use the font's natural line
  height.
- Weights are `Normal` and `SemiBold` only. A heading is `SemiBold` and uses `ForegroundStrongBrush`. Captions
  use `ForegroundMutedBrush`.
- `TextBlock.heading` is the shared title style: `TitleFontSize`, `TitleLineHeight`, `SemiBold`,
  `ForegroundStrongBrush`, and wrapping. Every TextBlock title using `TitleFontSize` must use this style or an
  explicit `TitleLineHeight`; a title must never inherit `BodyLineHeight` for its font size (which clips
  descenders). Body-sized `SemiBold` section headings keep `BodyFontSize`/`BodyLineHeight`.
- Font scale applies to every token above, including captions. A view must not hard-code `12`, `14`, `16`, `20`,
  or `28` for text size.
- Text wrapping and trimming behaviour is unchanged from the current views, with one master-seed exception: the
  Project Overview master seed renders on one line at normal widths and ellipsises at narrow widths with the full
  seed as a tooltip. Path text ellipsises; dialog and banner text wraps. Long fixed-width form labels wrap rather
  than clip; a shortened table header keeps the full wording in its accessible name via
  `ModelColumn.AccessibleHeader` (defaulting to `Header`), and `ModelTableSurface` announces
  `"{accessibleHeader} column header"`.

## 5. Spacing, shape, and density

| Token | Comfortable | Compact | Use |
| --- | --- | --- | --- |
| `Mocassin.RegionGap` | `6` | `4` | shell gap and shell splitter track between cards |
| `Mocassin.DocumentTabContentInset` | `4,0,4,0` | `4,0,4,0` | shared document-tab content host inset |
| `Mocassin.EditorCardGap` | `4` | `4` | model-editor inter-card gap |
| `Mocassin.EditorVerticalInset` | `0,4,0,4` | `0,4,0,4` | model-editor top/bottom inset; the document tab content supplies the matching horizontal 4 px inset |
| `Mocassin.RegionPadding` | `12` | `8` | region content inset |
| `Mocassin.RegionHeaderPadding` | `12,8` | `8,6` | region header inset |
| `Mocassin.CardPadding` | `16` | `12` | palette, settings, dialog, notification inset |
| `Mocassin.ControlPadding` | `8` | `4` | button and input padding |
| `Mocassin.ControlMinHeight` | `34` | `26` | button and input minimum height |
| `Mocassin.ItemPadding` | `4,2` | `2,1` | list, tree, and combo item padding |
| `Mocassin.CompactButtonPadding` | `8,2` | `6,2` | dense row buttons such as recent-project Open/Remove |
| `Mocassin.CompactButtonMinHeight` | `26` | `22` | dense row buttons |
| `Mocassin.TabHeight` | `32` | `28` | minimum document and console tab header height |
| `Mocassin.TabIndicatorInset` | `4,0,4,0` | `4,0,4,0` | end inset of the selected-tab 2 px top indicator; equals `RadiusTab` |
| `Mocassin.MenuHeight` | `32` | `28` | menu bar height |
| `Mocassin.StatusBarHeight` | `24` | `22` | status bar height |
| `Mocassin.RadiusCard` | `6` | `6` | region cards, modals, notifications |
| `Mocassin.RadiusControl` | `4` | `4` | buttons, inputs, combo boxes |
| `Mocassin.RadiusTab` | `4` | `4` | top corners of tabs |
| `Mocassin.BorderThickness` | `1` | `1` | card and region border |
| `Mocassin.ControlBorderThickness` | `1` | `1` | control border |
| `Mocassin.FocusThickness` | `2` | `2` | focus ring |

- Spacing follows a 4 px grid. The values above are the only permitted exceptions.
- There is no elevation shadow. Separation comes from the chrome gap, the 1 px border, and the card radius.
- The 6 px gap is the shell splitter track. A shell splitter remains a 6 px hit target; the gap is not padding
  on the cards, so the regions keep their full fractions and minima. The model-editor table/detail splitter is
  the documented 4 px exception in §7.9.
- High contrast sets card and control border thickness to `2`; it does not change radius, gap, or padding except
  through density.
- `Mocassin.TabHeight` is a minimum, not a maximum. At 1.5× font scale the header grows rather than clipping
  (§11.4).

### 5.1 Scroll gutters

`ScrollBarSize` is 16 px in Fluent 12.1.6, and `AllowAutoHide` is `true` by default, so the scrollbar is
painted over the content presenter rather than reserving a column. Every application-authored scroll surface
must therefore inset its content by a gutter that keeps the realized content edge outside the realized
scrollbar edge.

| Token | Value | Use |
| --- | --- | --- |
| `Mocassin.ScrollGutterRight` | `0,0,20,0` | surface with a vertical scroll axis only |
| `Mocassin.ScrollGutterBottom` | `0,0,0,20` | surface with a horizontal scroll axis only |
| `Mocassin.ScrollGutterBoth` | `0,0,20,20` | surface with both axes |

- The gutter is the 16 px scrollbar plus a 4 px margin on the 4 px grid. It is theme- and density-independent;
  high contrast changes the bar colours, not its extent.
- The minimum requirement is a **3 px clear gap** between the realized content edge and the realized scrollbar
  edge (the 20 px gutter against the 16 px bar gives 4 px; 3 px absorbs sub-pixel rounding).
- The rule applies to every `ScrollViewer`, scrollable `ListBox`, scrollable `TreeView`, multi-line `TextBox`,
  and `ComboBox` drop-down owned by an application view. An existing content inset of at least 20 px satisfies
  it; the project overview's `Margin="20"` is the one such surface and adds no class.
- `ShellStyles.axaml` defines `scroll-gutter-right`, `scroll-gutter-bottom`, and `scroll-gutter-both` classes
  that set `Padding` from the tokens for `ScrollViewer`, `ListBox`, and `TreeView`.
  `ListBox`/`TreeView` forward `Padding` to the internal items presenter, so the item edge and the row
  highlight stop before the bar. `TextBox` does not forward `Padding` to its internal scroll viewer and the
  `ComboBox` popup scroll viewer has no padding binding, so those two use class-scoped/template-targeted
  styles that consume the same tokens; no other `TextBox` or `ComboBox` is affected.
- The scrollbar keeps its 16 px width and hit target; the gutter changes only the content inset. `AllowAutoHide`
  stays at the Fluent default; a permanently reserved bar column is not the design.
- The explorer `TreeView` keeps the combined gutter class but disables horizontal overflow; node labels trim
  with a character ellipsis. It is vertical-only in practice, so the bottom inset is retained by the class and
  the node icon never pushes content under the vertical bar at large font scales.
- No custom scrollbar template is introduced. A surface whose scrollbar cannot be kept clear with a gutter is a
  contract change and needs a recorded decision, not a local template.
- The document tab strip's hidden horizontal scroll viewer (`HorizontalScrollBarVisibility="Hidden"`,
  `VerticalScrollBarVisibility="Disabled"`) has no visible scrollbar, so it is not a visible scroll surface and
  reserves no gutter; tab-strip scrolling is provided by the arrow buttons in §7.4.

### 5.2 Icon slots and glyphs

Explorer tree nodes, open-project rows, and document tabs carry a 16 × 16 monochrome glyph from a vendored
Phosphor Icons subset. The glyphs are decorative structure: the label or title always carries the meaning and an
icon never does. The `TabIconSlot` reserved in §7.4 is populated by this section; the tree node and the
open-project row gain a slot with the same contract.

**Geometry and slots.**

| Token | Value | Use |
| --- | --- | --- |
| `Mocassin.IconSize` | `16` | every icon slot, comfortable and compact density, every font scale |

- The slot is a `Mocassin.IconSize` square box, vertically centred in its row or header, with the glyph
  stretched uniformly (`Stretch="Uniform"`) from the upstream 256-unit Phosphor grid. There is no compact
  density variant and no font-scale scaling: the glyph is fixed structure, like the 16 px scrollbar, and the row
  or header grows around it (§11.4). The tab header's existing 8 px item spacing and the row content's 4 px gap
  are unchanged.
- Slot contract, identical on every surface: `IsHitTestVisible="False"`, `Focusable="False"`,
  `AutomationProperties.AccessibilityView="Raw"`, no accessible name, and collapsed while the bound icon value
  is null. A slot never adds or removes a focus stop and never contributes text to a name.
- Slot names: `TabIconSlot` (document and console tab headers, existing), `NodeIconSlot` (explorer tree node
  content), `ProjectRowIconSlot` (open-projects row).
- The geometry resources carry no colour. They are `StreamGeometry` resources keyed `Mocassin.Icon.<Name>` in
  `src/dotnet/Mocassin.App.Views/Icons/Icons.axaml`, merged once from `App.axaml` like the palette, and are
  theme- and density-independent.

**Icon keys and mapping.** One icon key names one semantic target; the tree node and the document tab for the
same target share one glyph.

| Icon key | Resource | Phosphor source (regular weight) | Consumers today |
| --- | --- | --- | --- |
| `welcome` | `Mocassin.Icon.Welcome` | `hand-waving` | welcome document tab |
| `overview` | `Mocassin.Icon.Overview` | `info` | `project.overview` explorer node; project overview tab |
| `json` | `Mocassin.Icon.Json` | `brackets-curly` | `project.json` explorer node; project JSON tab |
| `project` | `Mocassin.Icon.Project` | `cube` | open-projects row; future project-scope nodes |
| `model` | `Mocassin.Icon.Model` | `atom` | Model explorer root |
| `particles` | `Mocassin.Icon.Particles` | `circles-three` | Particles node and tab |
| `particleSets` | `Mocassin.Icon.ParticleSets` | `stack` | Particle sets node and tab |
| `structure` | `Mocassin.Icon.Structure` | `diamond` | Structure node and tab |
| `sites` | `Mocassin.Icon.Sites` | `map-pin` | Sites node and tab |
| `dummyPositions` | `Mocassin.Icon.DummyPositions` | `push-pin` | Dummy positions node and tab |
| `transitions` | `Mocassin.Icon.Transitions` | `arrows-left-right` | Transitions explorer root |
| `stateChanges` | `Mocassin.Icon.StateChanges` | `swap` | State changes node and tab |
| `stateChangeGroups` | `Mocassin.Icon.StateChangeGroups` | `list-checks` | State-change groups node and tab |
| `chains` | `Mocassin.Icon.Chains` | `link` | Transition chains node and tab |
| `kmcTransitions` | `Mocassin.Icon.KmcTransitions` | `lightning` | KMC transitions node and tab |
| `mmcTransitions` | `Mocassin.Icon.MmcTransitions` | `shuffle` | MMC transitions node and tab |
| `energy` | `Mocassin.Icon.Energy` | `thermometer` | Energy explorer root |
| `stableEnvironment` | `Mocassin.Icon.StableEnvironment` | `shield-check` | Stable environment node and tab |
| `unstableEnvironments` | `Mocassin.Icon.UnstableEnvironments` | `warning` | Unstable environments node and tab |
| `clusters` | `Mocassin.Icon.Clusters` | `dots-three` | Clusters node and tab |
| `parameterizations` | `Mocassin.Icon.Parameterizations` | `sliders-horizontal` | Parameterizations explorer root and 26A **Parameterization templates** workspace tab |
| `siteEnergies` | `Mocassin.Icon.SiteEnergies` | `grid-four` | Vendored site-energy glyph; not used by a document tab after 26A hosts site energies in the workspace |
| `lattice` | `Mocassin.Icon.Lattice` | `cube-focus` | Lattice explorer root |
| `buildingBlock` | `Mocassin.Icon.BuildingBlock` | `cube` | Default building block node and tab |
| `occupationExchanges` | `Mocassin.Icon.OccupationExchanges` | `arrows-down-up` | Occupation exchanges node and tab |
| `dopings` | `Mocassin.Icon.Dopings` | `flask` | Dopings node and tab |
| `simulations` | `Mocassin.Icon.Simulations` | `play-circle` | Simulations node and tab |
| `jobTemplates` | `Mocassin.Icon.JobTemplates` | `clipboard-text` | Job templates explorer node and tab (26B) |
| `build` | `Mocassin.Icon.Build` | `hammer` | Build explorer root/child and Build workspace tab (26C) |
| — | `Mocassin.Icon.Missing` | `warning-circle` | the missing-asset marker; never mapped from a kind or node |

A new document kind or explorer node maps through a new row in this table plus a vendored geometry. An
unresolved reference is the missing-asset state below, not a silently blank glyph.

**Colour.** The fill is a §3 role realized per surface and state; icons add no colour keys.

| Surface / state | Fill role |
| --- | --- |
| Tab, inactive | `Mocassin.TabInactiveForeground` |
| Tab, selected | `Mocassin.TabActiveForeground` |
| Tree row and project row, unselected | `Mocassin.ForegroundMutedBrush` |
| Tree row and project row, selected | `Mocassin.SelectedForeground` |
| Missing-asset marker, any surface and state | `Mocassin.ErrorForeground` |

Icons are muted by default and upgrade with their surface's selected or active state. High contrast resolves
through the same roles; there are no icon-specific overrides. Every pair above is an existing §11.1 row, so the
icon pass adds no contrast pairs.

**Missing-asset marker.** A non-null icon value whose key has no vendored geometry renders the
`Mocassin.Icon.Missing` marker in `Mocassin.ErrorForeground`. The marker is a wiring defect made visible: no
shipped surface may show it, and the tests assert its absence on every shipped icon surface. A null icon value
is not the missing case: it collapses the slot and leaves the surface text-only, which is the console tabs'
deliberate state.

**Coverage.** Every shipped explorer tree node, open-projects row, and document tab carries a mapped icon.
Console/Validation tabs, the welcome recent-project list, settings, dialogs, and notifications stay text-only:
no slot is added to them, and the console strip's existing `TabIconSlot` stays collapsed because
`ConsoleChannelViewModel.Icon` remains null.

**Provenance.** The glyphs are a vendored subset of Phosphor Icons (MIT), committed as geometry resources with
the pinned source release and commit, per-icon SHA-256 checksums, the upstream licence copy, and a `NOTICE.md`
entry, all under `src/dotnet/Mocassin.App.Views/Icons/`. No icon package, icon font, runtime download, or
network access is introduced; §12 records the boundary. The vendoring procedure, the exact subset, and the
checksums are recorded beside the resources.

## 6. Interaction states

| State | Rule |
| --- | --- |
| Normal | `CardBackground` or `InputBackground` (nested list/filter/offset `ListBox` uses `InsetBackground` with `BorderBrush`/`BorderThickness`); `ForegroundBrush`. |
| Hover | `HoverBackground`; the border stays `BorderBrush`; text stays `ForegroundBrush`. |
| Pressed | `PressedBackground`; no scale transform; text stays `ForegroundBrush`. |
| Selected | `SelectedBackground` and `SelectedForeground` for list, tree, and combo rows; the TreeView selected foreground is delivered by the targeted style in §3.6. The active tab uses `TabActiveBackground`, `TabActiveForeground`, and a 2 px `FocusBrush` line on its top edge, inset by `TabIndicatorInset`; it has no bottom border and its fill equals the content surface. |
| Focus | A visible 2 px `FocusBrush` ring, inside or outside the control, with at least 3:1 contrast against the adjacent surface. Focus is never removed for a keyboard-reachable control. |
| Disabled | `DisabledBackground` and `DisabledForeground`; the control stays legible. Opacity alone is not a disabled treatment. |
| Dirty/unsaved | The existing `*` marker plus its accessible name; no new colour-only signal. |

Focus indicators for splitters keep the existing adorner but use `FocusBrush` and `FocusThickness`. Fluent
12.1.6's default focus adorner uses the neutral `SystemControlFocusVisualPrimaryBrush` /
`SystemControlFocusVisualSecondaryBrush` pair, not `SystemControlHighlightAccentBrush`; the neutral ring is
accepted and must meet 3:1 against the adjacent surface. It is deliberately not accent-coloured. High contrast
overrides the pair to `#FFD700`/`#000000`, so the 2 px primary is gold on black and the secondary is black on
gold. Controls with an explicit accent focus border or adorner (text inputs, splitters, and tabs) use
`FocusBrush`. A control without a visible focus ring gets an explicit `FocusAdorner` from `ShellStyles.axaml`;
`TabItem` has no Fluent focus visual, so the tab styles add a 2 px `FocusBrush` adorner with the tab's top
corner radius. Replacing a control template to obtain focus is not acceptable in this pass.

Tabs change fill on pointer-over and press for the inactive state only (`HoverBackground`/`PressedBackground`);
the selected tab keeps its fill in both states. The selected tab's 2 px line is a selection cue, not a focus
cue; the tab focus ring is separate and is never removed for a keyboard-reachable tab.

`Enter`, `Escape`, Tab order, and layer modality do not change. In particular, a `TabControl` selects with
arrow keys or a click and ignores plain `Enter`, as specified in
[UI interaction contract §5.2](ui-interaction-contract.md#52-mapping-by-control-class).

## 7. Shell surfaces

### 7.1 Backdrop and region cards

```text
┌ chrome ────────────────────────────────────────────────┐
│ menu bar                                               │
│ ┌ projects ┐ ┌ documents ──────────────┐ ┌ inspector ┐ │
│ │  card    │ │  card                   │ │  card     │ │
│ │          │ ├─────────────────────────┤ │           │ │
│ │          │ │  console card           │ │           │ │
│ └──────────┘ └─────────────────────────┘ └───────────┘ │
│ status bar                                             │
└────────────────────────────────────────────────────────┘
```

- The window and the workspace gaps use `ChromeBackground`.
- Each region is a `Border` with `WorkspaceBackground`, `BorderBrush`, `BorderThickness`, and
  `RadiusCard`. The card owns the region header and content.
- The workspace grid keeps star tracks, the existing minima, and the 6 px splitter tracks. Card margins are
  zero; the splitter gap is the visual gap. The workspace itself is inset by `RegionGap` from the window chrome
  so the outer card radius is visible; this inset is chrome and does not change the fraction model.
- The splitter is transparent at rest. Hover shows a 1 px `AccentBrush` line; focus shows the 2 px
  `FocusBrush` ring.
- The documents card contains the tab strip and the active document. The card, the strip, and the document
  content all use `WorkspaceBackground`, so the selected tab is continuous with the open content; the strip is
  not a separate chrome surface.
- The console card contains the console tab strip and the active channel. The former separate "Console" title
  is removed; the tab strip is the header and follows the same treatment as the document strip, and the channel
  views paint `WorkspaceBackground` so the seam is identical.
- The inspector and projects cards use the same header rhythm: `RegionHeaderPadding`, `SemiBold` heading, then
  the content inset.

### 7.2 Menu bar

- Height `MenuHeight`; background `MenuBackground`; text `ForegroundBrush`; body size.
- Top-level items use `HoverBackground` on pointer-over and `CardBackground` while their menu is open.
- The menu bar has no bottom border; the chrome backdrop and the card borders separate it from the workspace.
- Dropdowns use `MenuFlyoutPresenterBackground` and `MenuFlyoutPresenterBorderBrush` with
  `RadiusCard` and 1 px border. Menu item hover/pressed use the state tokens. Custom menu templates are
  deferred.

### 7.3 Status bar

- Height `StatusBarHeight`; background `StatusBarBackground`; all text, glyphs, and progress use
  `StatusBarForeground`.
- The background is fixed `#007ACC` with a white foreground; text and progress are 4.51:1. High contrast keeps
  the black/gold pair.
- Text is caption size. The application name is `SemiBold`; the remaining items use normal weight.
- The progress bar sits on the right, 140 px wide and 4 px high, with `StatusBarForeground` on the transparent
  track. Its foreground/background pair meets 4.5:1.
- The status bar has no border; the chrome backdrop and the card borders separate it from the workspace.

### 7.4 Document tab strip

The document and console strips share one treatment. The geometry is the stock Fluent `TabItem` with app
styles; no `TabItem` control template is introduced.

**Surface and geometry.**

- The strip is not a separate surface: the card, the strip, and the content are `WorkspaceBackground`. The
  2 px gap that Fluent puts between the strip and the content is removed, so the selected tab's bottom edge
  meets the content's top edge.
- The shared document content host is inset horizontally by `DocumentTabContentInset` (`4,0,4,0`) for every
  document kind. The selected tab still meets the content top; this is a horizontal content inset, not a
  separate strip surface.
- `TabItem.MinHeight` is `TabHeight` (32 comfortable / 28 compact); `TabItemMinHeight` mirrors it. The header
  is a minimum, not a maximum: at 1.5× scale it grows rather than clipping.
- Only the top corners are rounded: `CornerRadius` = `RadiusTabTop` (`4,4,0,0`). The inactive fill makes the
  rounding visible; the selected tab's fill is the content's, so its shape is carried by the top line and by
  the contrast against an adjacent inactive tab.
- `TabItem.Padding` is `0` and the header content is inset by `TabItemHeaderMargin` (`8,3` comfortable /
  `6,2` compact) on `PART_ContentPresenter`. This lets the indicator span the tab width instead of the padded
  content box.
- The indicator is the existing `PART_SelectedPipe`: 2 px `TabItemHeaderSelectedPipeFill` (`FocusBrush`) on the
  **top** edge, stretched, inset by `TabIndicatorInset` (`4,0,4,0`) at the ends so it does not cross the
  rounded corners, with no corner radius. It is visible only on the selected tab. The selected tab has no
  bottom border and no separate strip background.
- The dirty `*` marker, the close button, and the per-tab context menu remain.

**States.** The realized values come from the Fluent `TabItemHeader*` keys; each must equal the matching
`Mocassin.Tab*` role, and tests assert the equality so the two sources cannot drift.

| State | Dark fill / text | Light fill / text | High contrast |
| --- | --- | --- | --- |
| Inactive | `#2D2D30` / `#9D9D9D` | `#ECECEC` / `#616161` | `#000000` / `#E0E0E0` |
| Inactive pointer-over | `#37373D` / `#D4D4D4` | `#E8E8E8` / `#333333` | `#FFD700` / `#000000` |
| Inactive pressed | `#2A2D2E` / `#D4D4D4` | `#DCDCDC` / `#333333` | `#FFD700` / `#000000` |
| Selected | `#252526` / `#FFFFFF` | `#FFFFFF` / `#1F1F1F` | `#000000` / `#FFFFFF` |
| Selected pointer-over/pressed | selected values (no fill change) | selected values | selected values |
| Selected indicator | `#248DD3` | `#007ACC` | `#FFD700` |

Hover and pressed use `HoverBackground` and `PressedBackground` for the inactive state; the selected tab keeps
its fill. High contrast keeps every fill black and carries the selected state with the gold line and white
text; the line has thickness, so the state is not colour-only. No shipped tab is disabled; the disabled keys
remain for inventory.

**Keyboard, focus, and names.**

- Arrow keys select, a click selects, and plain `Enter` is a no-op, as in the interaction contract §5.2. The
  `TabItem` treatment adds or removes no focus stop; the document overflow arrow buttons are ordinary focusable
  controls while visible and enabled and are skipped by `Tab` while hidden or disabled, as recorded in the
  interaction contract §7.
- A focused tab shows a 2 px `FocusBrush` `FocusAdorner` with the tab's top corner radius. `TabItem` has no
  Fluent focus visual; the app supplies the adorner. The indicator is not a focus cue.
- The strip keeps the names `Document tabs` and `Console tabs`; each tab's accessible name is its visible
  header. No icon-only meaning is introduced.

**Icon slot.** Each item template starts with a 16 × 16 `TabIconSlot` `ContentControl`, vertically centred,
bound to `Icon` on the view model, collapsed while `Icon` is null, `IsHitTestVisible="False"`,
`Focusable="False"`, and `AutomationProperties.AccessibilityView="Raw"`. The slot's size comes from
`Mocassin.IconSize` (§5.2). The document tabs' slot is populated per the §5.2 mapping; the console tabs' slot
stays collapsed because `ConsoleChannelViewModel.Icon` remains null, so console tabs stay text-only. The slot
carries no accessible name and no text, so the visible header remains the tab's meaning and name.

**Overflow.** The document strip is a single horizontal row; tabs never wrap or stack. Its document-only
`TabControl` template hosts the stock `ItemsPresenter` in a horizontal `StackPanel` inside a `ScrollViewer` with
`HorizontalScrollBarVisibility="Hidden"` and `VerticalScrollBarVisibility="Disabled"`, clipped to the strip
height, so overflow stays scrollable with no visible scrollbar and the header stays one tab row tall. The
`TabItem` treatment (fills, selected pipe, focus adorner, close button, dirty marker, icon slot, context menu)
is unchanged.

A left arrow button pair (`←` / `→`, compact buttons) sits on the left of the strip and scrolls by one tab width,
clamped at the ends. The pair is hidden when there is no horizontal overflow; when overflow exists, each button
is enabled only while scrolling in that direction is possible and disabled at its end (left disabled at offset
zero, right disabled at the maximum offset). Both buttons carry meaningful names and help text. Changing the
active tab and opening a new tab scroll the selected tab into view. Drag reordering uses the horizontal scroll
offset for insertion math, auto-scrolls near the left/right strip edges, and cancels when released outside the
visible tab strip (including over the arrow buttons or below the header). The console strip keeps the stock
Fluent `TabControl` template and has no overflow controls because its two fixed tabs do not overflow.

### 7.5 Console tab strip

See §8. The console tab strip uses the same `TabItem` styles, tokens, geometry, states, indicator, focus
adorner, and icon-slot reservation as the document strip, so the two surfaces read as one system. Their
content surfaces differ in composition (a document view versus a channel view) but both are
`WorkspaceBackground`, which is what makes the selected tab continuous in both cards.

### 7.6 Regions

- Projects: the project switcher list, "Explorer" heading, tree, and pinned "Open selected" button keep their
  structure. Rows use `ItemPadding`; selected rows use `SelectedBackground`/`SelectedForeground`; captions use
  `ForegroundMutedBrush`. Each open-project row leads with a `ProjectRowIconSlot` (`project` key) and each
  explorer node leads with a `NodeIconSlot`, both under the §5.2 contract and mapping; a node with no icon key
  renders no slot. The icons are decorative and never replace the row or node label. The explorer tree scrolls
  vertically only; horizontal overflow is disabled and labels trim with a character ellipsis, so the icon never
  pushes content under the vertical bar at 1.5× font scale.
- Documents: see §7.4. The welcome document is inside this card.
- Inspector: the heading, empty state, and summary use the card inset. The empty state is muted; the summary is
  body text.
- Console: see §8.

### 7.7 Read-only banner

The read-only banner is a full-width strip between the menu and the workspace. It uses
`WarningBackground`, `WarningBorderBrush`, `WarningForeground`, and a 1 px bottom border. It is not a card and
does not get a radius. Inline field and validation errors use `ErrorForeground`; an error or success banner uses
the matching background, border, and foreground tokens.

### 7.8 Layout defaults and reset

The splitter behaviour, fraction model, minima, and keyboard rules remain normative in
[UI interaction contract §6](ui-interaction-contract.md#6-shell-layout). This section records the visual
refresh's default values and the one-time migration; the interaction contract's numeric defaults were updated
to these values on 2026-11-21.

| Value | Default | Nominal at 1200 × 800 | Nominal at 900 × 600 | Persisted range |
| --- | --- | --- | --- | --- |
| `LeftFraction` | `0.20` | 240 px | 180 px | 0.08–0.45 |
| `RightFraction` | `0.22` | 264 px | 198 px | 0.08–0.45 |
| centre | remainder | 684 px after gaps | 510 px after gaps | existing minimum |
| `ConsoleFraction` | `0.32` | 256 px | 192 px | 0.08–0.60 |
| documents | remainder | 544 px | 408 px | existing minimum |

The nominal pixels are shares of the workspace extent before the outer `RegionGap` inset. The existing minima
(160 / 160 / 360 / 80 / 200 and the 900 × 600 window minimum) and the 6 px splitter tracks are unchanged.

One additive application-local layout field, `layout.defaultsRevision`, makes the change once:

1. Read the layout as today, including the existing pixel-to-fraction migration. That migration runs first and
   is unchanged.
2. An absent revision is `0`. A non-integer or negative value is a settings warning and falls back to `0`.
3. If the revision is below `1` and all three post-read fractions equal the old defaults within `1e-6`
   (`260/1200`, `320/1200`, `180/800`), replace all three with the new defaults. This is the never-dragged case.
4. If any fraction differs from the old defaults, keep the user's fractions. The migration never overrides a
   custom layout silently. This is the deliberate trade-off: the never-dragged saved layouts get the new
   proportions, while a layout the user changed is treated as intent and preserved.
5. Return `defaultsRevision = 1`; the writer emits it. A later load sees the marker and never auto-adjusts
   again. A second load is idempotent.
6. No schema bump: the field is additive, application-local, and not in `contracts/manifest.json`, like the
   existing `autosave` and `session` blocks.

**View → Reset layout** restores the three fractions to these defaults, makes all regions visible, writes the
current revision, and persists. It does not change the theme, density, recent files, or active console tab. A
user can re-drag at any time; the drag persistence path is unchanged.

### 7.9 Model-editor card layout

Both model-editor shapes use the same card language. The master-detail editor and the structure form are one
vertical stack of cards inside the documents tab: the toolbar, the conditional usage/read-only/pending-remove
banners, the auxiliary panel, and the form or master/detail content. There is no bulk action bar. The stack has
one **uniform 4 px outer inset** inside the tab control: the shared document tab content host supplies the 4 px
left/right inset (`DocumentTabContentInset`) and the editor adds the matching 4 px `EditorVerticalInset`
top/bottom. Do not add a second horizontal inset inside the editor. The 25B2 doping document is the one layout
exception: its toolbar/banners stack stays above, the master-detail surface is the upper star row, and the
sequence/preview auxiliary card is the lower star row below a 5 px horizontal splitter (1:1 default). The row
definitions carry 180 px editor and 140 px auxiliary minima, root row spacing is zero and the top stack keeps a
4 px bottom margin so the realized master/auxiliary gap is the 5 px splitter track itself. The auxiliary card
scrolls behind the standard `scroll-gutter-right` gutter so the sequence and preview stay reachable at the default
share and after a resize.

The structure form's content is two side-by-side cards separated by the 4 px `EditorCardGap` at a **0.45/0.55
editable/derived split**. The left card holds the settable space-group and cell-parameter controls, their
apply/revert/reset actions, and the inline lock/validation text next to each field; the right card holds the
derived space-group details, the resolved cell crystal system, cell vectors/volume/geometry diagnostics, and the
structure summary. The structure summary facts grid sits in a nested rounded card with the same
`CardBackground`/`BorderBrush`/`BorderThickness`/`RadiusCard` chrome as the cell-geometry information box. The
toolbar and read-only banner stay above both cards, and each card owns its own `ScrollViewer`, so the editable
controls never scroll away behind the derived lists. The operation, orbit, summary, search-result, and action rows
wrap or compact, and the cell inputs use a star width, so the recorded 684 px and 510 px editor widths do not clip
content.

The inter-card gap is **4 px** (`EditorCardGap`), consistently between the toolbar, banners, auxiliary panel, and
the content below. The table/detail splitter is not an inter-card gap: it is the **4 px** editor splitter track
and hit target. This is the deliberate model-editor exception to the 6 px shell splitter; there is no hidden 6 px
target. The doping horizontal splitter is also not an inter-card gap: it is a **5 px** row track and hit target,
and the auxiliary card keeps the standard card chrome below it. There are no full-width strip rows and no
bottom-border banner treatment in either model-editor shape. The toolbar, banners, and auxiliary panel use
`RegionHeaderPadding`; the master/detail table and detail cards and the two structure-form content cards use
`RegionPadding`.

Every card has the full `BorderThickness` on all sides and `RadiusCard`. The toolbar, auxiliary panel, and form
content use `CardBackground` + `BorderBrush`; the warning banners are rounded cards using `WarningBackground` +
`WarningBorderBrush`. The model editor is the documented exception to the shell banner-strip rule in §7.7: its
banners are cards in the editor stack, not full-width strips.

The table and detail panes remain the two nested cards separated by the 4 px splitter track. The splitter has the
standard 2 px `FocusBrush` focus adorner and remains keyboard-resizable; the panes keep the 0.42/0.58 fraction
model. The table column minimum remains 280 px. Table headers render the label in a star column with character
ellipsis trimming and the sort indicator in an always-visible Auto column so the indicator never clips in a narrow
fixed column; the header button's accessible name uses `ModelColumn.AccessibleHeader` (defaulting to `Header`). The
selection card places the shared horizontal **Add / Remove / Duplicate** action row one 4 px gap below the
content-height row list, not at the card bottom; the list fills the remaining card height and scrolls when it
overflows. Dopings append Move up/Move down, the filter list places its action row horizontally above its header
and list, and cluster offsets, chain positions, and the KMC reference path place their action rows directly under
their lists. The Default building block renders the same shared row with all three buttons disabled. `Show usages`
remains a toolbar action, not a row action. Forward `Tab` from the table reaches the first enabled action, then the
other enabled actions, then the detail pane's first field. When a selected row has no editable detail, its
read-only `DetailMessage` appears at the top of the detail
card above the detail host in `SubtitleFontSize`/`SubtitleLineHeight` with `ForegroundBrush` and wrapping, keeping
the existing `Editor selection explanation` accessible name. The embedded cluster viewer and the compiled/advisory
preview cards use the same `CardBackground`/`RadiusCard`/4 px rhythm; the viewer is a focusable card with its
compact status/help text, while numeric tables remain authoritative. The read-only 24B matrix preview is also a card with the same rhythm and
`BorderBrush` cell borders; it is a single `Table` automation object rather than a focus stop, and the later 25A3
editable matrix reuses the control and adds the focus ring and roving active cell. Matrix cells use the theme
roles resolved in the active variant and refreshed on `ResourcesChanged`: normal cell `ForegroundBrush` on
`CardBackground`; header `ForegroundStrongBrush`; highlighted/selected `SelectedForeground` on
`SelectedBackground`; barrier `WarningForeground` on `WarningBackground`; invalid `ErrorForeground` on
`ErrorBackground`; disabled `DisabledForegroundBrush`; grid border `BorderBrush`. The KMC path editor and
embedded viewer preview use the same card rhythm; each point row is `index | 4* vector fields | * stability/site info`, with
the three fields taking about 80 % of the body and the stability glyph/word and resolved site directly to their
right on the same row. The embedded path/site/cluster/radial-shell/lattice viewer cards draw frames through the
shared host with the same `CardBackground`/`BorderBrush`/`RadiusCard` chrome, compact status/help text, and
high-contrast/fallback role colors; stability/selection/warning state is never colour-only. A
same-site MMC exchange has no success card or notice; the exchange matrices reuse the read-only matrix card and
table role. The summary and compiler-preview cards use the same card rhythm; the preview is read-only, carries a
visible progress state while running, and keeps project-wide counters visually distinct from the selected
transition's own counts.

The 25C simulation detail is one scrollable card in the existing detail column with 4 px section rhythm, a
focusable (non-tab-stop) section target per section, inline field errors/warnings, a wrapping transition action
row, a named transition checkbox list, and a preview section with Compile/Cancel/Create-job-template controls that
wrap at narrow widths. It adds no splitter and no new table/grid control; the shared document tab strip keeps its
hidden-scroll overflow arrows and drag ordering.

The 26B job-template document uses the shared 4 px card rhythm, a 0.42/0.58 tree/detail split with the 4 px
focusable splitter and 280 px tree minimum, a virtualized flat tree-list card with a contextual action row, and
scrollable node-detail cards. The template-root detail hosts the read-only expansion preview; collection/config
forms use the shared settings view with wrapping label/field grids; all tables/lists scroll with the standard
gutter. Narrow captures keep the tree, detail, and preview controls contained; baselines are
`job-template-editor-light/dark/highcontrast/narrow-light`.

The 26C Build workspace uses the same 4 px card rhythm and 0.42/0.58 list/detail split with the 4 px focusable
splitter and 280 px list minimum. The toolbar/list/detail cards use `CardBackground`/`BorderBrush`/`RadiusCard`;
the right-hand detail column keeps the section selector above its scrollable card. The right detail is one
vertical scroll card (`scroll-gutter-right`) with a wrapping section selector and stacked cards; table, log,
and job-table lists use the standard gutter, and actions/forms wrap at narrow widths. Status is conveyed with
text and glyphs (Signature/Status/default/recovery banners never colour-only). Baselines are
`build-workspace-light`, `build-workspace-dark`, `build-workspace-highcontrast`,
`build-workspace-narrow-light`, `build-result-jobtable-light`, and `build-recovery-light`.

The 25B2 doping auxiliary preview is two equal responsive columns (`*,*`, 16 px spacing) with controls on the
left and actual output on the right. Left labels sit above their fields, the supercell inputs use three star
columns, fraction and template fields span the column, and action/status controls wrap; the applications table
keeps a non-focusable horizontal scroll gutter, while sequence headers and job-count result groups wrap without
clipping at narrow widths.

### 7.10 Project JSON view

The Project JSON document shows syntax-highlighted no-wrap text in a scroll viewer with a both-axis scroll gutter
and `Auto` horizontal/vertical scrollbars. Syntax roles use existing colours only: property names use
`Mocassin.ForegroundStrongBrush`, strings use `Mocassin.SuccessForeground`, numbers use `Mocassin.InfoForeground`,
literals use `Mocassin.WarningForeground`, punctuation uses `Mocassin.ForegroundMutedBrush`, and fallback text uses
`Mocassin.ForegroundBrush`. Search matches use `Mocassin.HoverBackground`/`Mocassin.ForegroundBrush`, with the
current match using `Mocassin.SelectedBackground`/`Mocassin.SelectedForeground`. Search, copy, and save-a-copy
controls are ordinary compact/default actions; copying/saving never alters the project.

## 8. Console tab model

The console region has exactly two fixed tabs, in this order:

| Position | Visible label | Internal channel id | Content |
| --- | --- | --- | --- |
| 0 | `Console` | `application` | the existing application console |
| 1 | `Validation` | `problems` | the existing Problems view |

- The view is a `TabControl` with `TabStripPlacement="Top"` and accessible name `Console tabs`. It binds
  `ItemsSource` to the channel collection and `SelectedItem` to the active channel.
- `ConsoleChannelViewModel` gains a presentation-only tab title. The application channel uses `Console`; the
  validation channel uses `Validation`. The stable `Id` and the content heading remain `application` and
  `problems` internally so the settings key, type names, and existing navigation are unchanged.
- User-facing labels and automation names in the validation content use `Validation` (for example
  `Validation text filter` and `Validation entries`). Internal type names (`ProblemsView`,
  `ProblemsChannelViewModel`) and the persisted id `problems` do not change. This avoids a mixed
  "Validation tab, Problems filter" announcement.
- The active tab is persisted in `layout.activeConsoleChannel` using the existing ids. An unknown id falls back
  to the first tab. Switching tabs schedules the existing debounced layout persist, not only the next splitter
  gesture or settings save.
- There is no close button, no reorder, no overflow menu, and no per-tab context menu.
- Keyboard: arrow keys move the selection between the two tabs; click selects; `Tab` leaves the strip; plain
  `Enter` is a no-op, consistent with the interaction contract. `Escape` is unaffected and never closes the
  console.
- The old `ComboBox` labelled "Console channel" is removed. Its focus stop and automation name disappear; the
  console filter field, clear button, and validation filters keep their existing names and tab order relative
  to each other. No overlay or dialog captures or restores the removed combo box.
- The console tab header uses the same `TabItem` treatment as §7.4 and the same leading icon slot, which stays
  collapsed: `ConsoleChannelViewModel.Icon` remains null, so console tabs are text-only by the §5.2 coverage
  decision.
- The console card has no separate title row and no extra strip padding. The tab strip is the header; each tab
  header carries its own `TabItemHeaderMargin` inset (§7.4).
- The Validation header and diagnostic rows share one column policy (`Severity 60 | Code 70 | Message * | Path * |
  Source 80`), so Message and Path receive equal flexible width. The filter row, header container, and entries list
  share the same 12 px left/right inset, with the header inner content inset by the item padding and scroll gutter
  so header and row cells align within 1 px at 1280 and 900×600.

## 9. Welcome page

- The welcome content is centred in the documents card with a maximum width of 520 px and `16` px spacing
  between blocks. It has no extra card behind it; the documents card is the container.
- The title uses `DisplayFontSize`, `SemiBold`, `ForegroundStrongBrush`. The subtitle uses
  `SubtitleFontSize`, `ForegroundMutedBrush`. The body uses `BodyFontSize`, `ForegroundBrush`, centred and
  wrapped.
- "New project", "Open project", and "Keyboard shortcuts" use the default button style. Their labels are
  horizontally and vertically centred by the style, not by per-button padding.
- Recent-project rows use a `Grid` with the path, an optional "Missing" marker in `ErrorForeground`, and the
  `Open` and `Remove` buttons. Those two buttons use `CompactButtonPadding`, `CompactButtonMinHeight`, and the
  same explicit content alignment as the default style. The local `Padding="8,2"` override is removed.
- The previous defect is a metrics mismatch: the global button style owns `MinHeight` and padding, while the
  recent buttons override only `Padding` and do not declare content alignment. The fix is one secondary/compact
  button style that owns padding, minimum height, and both content alignments, so the label's centre matches
  the button's centre in both themes and both densities. The main buttons use the same alignment rule.
- The recent list is a compact list, not a table; paths ellipsise and the row action buttons stay on one line.

## 10. Palette, settings, dialogs, and notifications

| Surface | Rule |
| --- | --- |
| Command palette | `OverlayScrim` behind a `CardBackground` card with `RadiusCard`, 1 px border, `CardPadding`, 620 px width, and the existing search/list structure. Results show the category-prefixed palette label and short description; the selected result uses `SelectedBackground`/`SelectedForeground`. |
| Shortcut cheat sheet | Same card chrome; title uses `TitleFontSize`; groups use `SemiBold` headings and caption gestures. |
| Settings | Same card chrome; 680 px width; `CardPadding`; section spacing on the 4 px grid. Labels use `ForegroundBrush`; captions use `ForegroundMutedBrush`; the recent-file list uses caption size. |
| Dialogs | `DialogHost` uses the same card chrome, `CardPadding`, and scrim. Dialog titles use `TitleFontSize`; messages use body size. The default action uses the accent button style; a destructive confirm uses the error outline style and is never the initial focus. |
| Notifications | `CardBackground`, `BorderBrush`, `RadiusCard`, 1 px border, `CardPadding`, right-bottom margin 16, max width 380. The close button is a compact control. Severity icons or left strips are deferred. |
| Error and status banners | Use the matching background, border, and foreground tokens. The old hard-coded light-only banner colours are removed. |

Overlay layout, focus, modality, `Escape`, and `Enter` remain governed by the interaction contract. This section
changes only colour, border, radius, padding, and type. `AutomationProperties.HelpText` is accessibility metadata
only and is never mirrored into a tooltip. Tooltips are explicit opt-in local `ToolTip.Tip` values for special
cases only: truncated or full values, or useful domain-specific hints not visible elsewhere. Generic tooltips on
menus, command-palette items, list boxes, large containers, labelled buttons, status-bar items, explorer rows, and
splitters are prohibited, and a blank or absent tip never creates a blank tooltip. Every scroll surface in these
overlays also follows §5.1: the palette results, the shortcut list, the settings content, the crash details, and the choice list
reserve a right gutter, and the Validation filter row reserves a bottom gutter. Content never sits under a
scrollbar.

The unresolved command-palette freeze, its negative reproduction, and the capture needed if it recurs are recorded
in the [GUI palette-freeze note](../research/gui-palette-freeze.md).

## 11. Accessibility floor

### 11.1 Contrast

The following minimum ratios are measured on the final composited colours. Normal text is 4.5:1; large text is
3:1; focus rings and other meaningful non-text boundaries are 3:1.

| Pair | Dark | Light | Minimum |
| --- | --- | --- | --- |
| Body text on chrome, workspace, and card | `#D4D4D4` on `#1E1E1E` / `#252526` / `#2D2D30` | `#333333` on `#F3F3F3` / `#FFFFFF` / `#F3F3F3` | 4.5:1 |
| Strong text on card | `#FFFFFF` on `#2D2D30` | `#1F1F1F` on `#F3F3F3` | 4.5:1 |
| Muted text on chrome, workspace, and card | `#9D9D9D` on the three surfaces | `#6F6F6F` on the three surfaces | 4.5:1 |
| Accent text on chrome, workspace, and card | `#4DA6FF` | `#005A9E` | 4.5:1 |
| On-accent text on accent fill (accent button, status bar) | `#FFFFFF` on `#007ACC` | `#FFFFFF` on `#007ACC` | 4.5:1 |
| Selected and hover text (`SystemControlHighlightAltBaseHighBrush`) on selected/hover fills | `#FFFFFF` | `#1F1F1F` | 4.5:1 |
| On-accent glyphs on Fluent accent controls and derived states | `#FFFFFF` on `#248DD3`/`#3A9CDD`/`#248CD1` | `#FFFFFF` on `#007ACC`/`#0090F0`/`#005994` | 3:1 |
| Selected-row text on selected fill | `#FFFFFF` on `#094771` | `#1F1F1F` on `#CCE5FF` | 4.5:1 |
| Inset surface text (`ForegroundBrush`, `ForegroundStrongBrush`, muted on `InsetBackground`) | `#D4D4D4`/`#FFFFFF`/`#9D9D9D` on `#1E1E1E` | `#333333`/`#1F1F1F`/`#6F6F6F` on `#FFFFFF` | 4.5:1 |
| Matrix normal/header/selection/barrier/invalid cells | `ForegroundBrush`/`ForegroundStrongBrush`/`SelectedForeground`/`WarningForeground`/`ErrorForeground` on their paired role fills | the same roles on their paired light fills | 4.5:1 |
| Radial diagram muted lines and cutoff boundary on card | `#9D9D9D` and `#4DA6FF` on `#2D2D30` | `#6F6F6F` and `#005A9E` on `#F3F3F3` | 3:1 |
| Tab text on its own fill | `#FFFFFF` on `#252526` (active), `#9D9D9D` on `#2D2D30` (inactive) | `#1F1F1F` on `#FFFFFF` (active), `#616161` on `#ECECEC` (inactive) | 4.5:1 |
| Status-bar text, glyphs, and progress on status bar | `#FFFFFF` on `#007ACC` | `#FFFFFF` on `#007ACC` | 4.5:1 |
| Text selection pair (`SelectionBrush`/`SelectionForegroundBrush`) | `#FFFFFF` on `#007ACC`; HC `#000000` on `#FFD700` | `#FFFFFF` on `#007ACC`; HC `#000000` on `#FFD700` | 4.5:1 |
| Error, warning, success, and info text on card | the dark semantic tokens | the light semantic tokens | 4.5:1 |
| Focus ring, selected-pipe indicator, and Fluent state fill against adjacent surfaces | `#248DD3`/`#3A9CDD`/`#248CD1` on `#3C3C3C`/`#37373D`/`#2D2D30`/`#252526`/`#1E1E1E` | `#007ACC`/`#0090F0`/`#005994` on `#F3F3F3`/`#FFFFFF` | 3:1 |
| Fluent neutral focus **primary** (2 px) against the adjacent surface | `#FFFFFF`; HC `#FFD700` | `#000000`; HC `#FFD700` | 3:1 |
| Fluent neutral focus **secondary** (1 px) against the 2 px primary, not the surface | `#000000` against `#FFFFFF`; HC `#000000` against `#FFD700` | `#FFFFFF` against `#000000`; HC `#000000` against `#FFD700` | 3:1 |

High contrast pairs are `#FFFFFF` on `#000000` (21:1), `#000000` on `#FFD700` (about 15:1), and `#FFD700`
against `#000000` (about 15:1). They are tested separately.

### 11.2 Focus and keyboard

- Every keyboard-reachable control shows a visible focus ring. This includes buttons, inputs, combo boxes,
  list and tree rows, tabs, splitters, check boxes, sliders, and the document close button.
- The tab focus ring is the 2 px `FocusBrush` adorner with the tab's top corner radius; the selected-tab top
  line is a selection cue, not a focus cue. `TabItem` has no Fluent focus visual, so the app supplies the
  adorner.
- Focus is not indicated by colour alone: the ring has thickness. Selected state is not indicated by colour
  alone: tabs have an indicator and list rows have a fill.
- The §5.1 scroll gutter does not change the scrollbar's 16 px hit target and does not add a focus stop.
- The interaction contract's initial-focus, `Escape`, `Enter`, and layer rules are unchanged. A visual change
  must not add a new focus target or remove an existing one, except for the recorded accent-setting
  removal: the Settings `Accent` ComboBox focus stop and its `Accent` automation name are intentionally gone,
  the remaining order is tested, and no other focus target changes.
- Disabled controls are skipped by Tab and never receive focus.

### 11.3 Names and roles

- Region cards expose accessible names: `Projects panel`, `Documents panel`, `Inspector panel`, and
  `Console panel`.
- The document tab strip keeps `Document tabs`; the console strip is `Console tabs`. Each tab's accessible name
  is its visible header.
- The 16 px leading icon slots — `TabIconSlot`, `NodeIconSlot`, and `ProjectRowIconSlot` — are decorative:
  each has no accessible name and no text, and
  `AutomationProperties.AccessibilityView="Raw"`. A tab, tree node, or project row is never identified by an
  icon alone; the visible header or label stays its name.
- The validation content uses `Validation` in user-facing automation names; the tab itself is `Validation`.
- Overlay roots keep `Command palette`, `Keyboard shortcuts`, and `Settings`; `DialogHost` keeps the active
  dialog title; the notification host is never announced as a dialog and never takes focus.
- Icon-only buttons, including the document close button, the document tab overflow arrows, and the
  notification close button, keep an `AutomationProperties.Name`.
- A new icon or glyph is not the only carrier of meaning. Status severity keeps its glyph and text; the dirty
  marker keeps `*` and its accessible name.

### 11.4 Density, scale, and motion

- At 1.5× font scale in compact density, no primary surface clips its label, tab header, status text, or
  dialog button. The tab header grows above `TabHeight` rather than clipping. Text wraps or the surface
  scrolls; it never overlaps.
- Every scroll surface keeps the §5.1 gutter at every window size and font scale, so content is never under a
  scrollbar and never overlaps the scrollbar's hit target.
- Reduce motion disables the non-essential opacity transition. No state change depends on an animation
  completing.
- High contrast keeps the 2 px border and focus thickness and never falls back to a palette colour.

## 12. Provenance and boundary

- Visual Studio Code is a **visual reference only**: its workbench hierarchy of chrome, workspace, cards,
  borders, and one accent. The reference themes are the default **Dark+** and **Light+** role hierarchy as
  reviewed on 2026-11-21; the dark values are the approved set and the light values are the
  Light+ equivalent defined in this page. The reference snapshot is that review, not a pinned VS Code build; a
  future VS Code release does not change this contract.
- No Visual Studio Code asset, icon, font, trademark, screenshot, theme file, or stylesheet content is copied
  into the repository. The implementation uses Avalonia Fluent 12.1.6 control templates and the token values
  above.
- The one third-party asset family is the vendored Phosphor Icons subset of §5.2 (29 mapped glyphs plus the
missing marker, 30 geometry resources): MIT-licensed geometry
  committed under `src/dotnet/Mocassin.App.Views/Icons/` with the pinned upstream release and commit, per-icon
  SHA-256 checksums, the upstream licence copy, and a `NOTICE.md` entry — the same provenance boundary as the
  spglib catalog. No icon font, icon package, or third-party theme is introduced, and nothing is downloaded at
  build or run time.
- The palette values are application tokens. They are not part of `contracts/manifest.json`, a project,
  package, results, or state format, and they have no cross-language fixtures.
- The high-contrast and compact dictionaries are first-party and remain the precedence overrides described in
  §2.

## 13. Verification

The detailed test plan lives in the internal maintenance record for the refresh. This page is the durable
requirement; the record supplies the implementation and evidence plan. At minimum:

| Check | Tier |
| --- | --- |
| Palette role values, light/dark resolution, and high-contrast precedence | PR-fast headless |
| WCAG contrast for the fixed family in §11.1, both themes and high contrast | PR-fast unit |
| Fixed accent delivery: palette Light/Dark/Default, derived Fluent colours, shipped-control alias keys, status bar, accent text, focus, tab pipe, selection, high-contrast precedence | PR-fast headless |
| Realized template-part brushes for the shipped CheckBox (`NormalRectangle`, `CheckGlyph`, `PART_ContentPresenter` label), Slider (`Thumb`, value track), TreeView (`PART_LayoutRoot`, direct `PART_HeaderPresenter`, `Path#ChevronPath`), splitter `FocusAdorner`, dialog `ProgressBar.Foreground`, and `TextBox` selection pair in light, dark, and high contrast | PR-fast headless |
| Theme switch changes the realized parts through the palette dictionaries; no runtime accent reapply; `#3C3C3C`/`#37373D` focus surfaces; HC focus pair `#FFD700`/`#000000` (primary vs surface, secondary vs primary); neutral default focus ring | PR-fast headless |
| The six `SystemAccentColor*` keys are `Color` in `Default`/`Light`/`Dark`/HC; no `InvalidCastException` | PR-fast headless |
| Settings removal: no Accent control, no `AccentPalette` path; legacy `accent` values are accepted no-ops, not written; new Settings Tab order and absence of the `Accent` automation name are tested | PR-fast headless |
| Region card radius/border/gap, tab labels/order, removed channel combo | PR-fast headless |
| Realized tab geometry and state: top-only `4,4,0,0` radius, active fill equal to the content surface, inactive/hover/pressed fills and text, 2 px top indicator with the `TabIndicatorInset` end inset, no strip/content gap, no bottom border, and the 2 px tab focus adorner, for document and console strips in light, dark, and high contrast | PR-fast headless |
| `Mocassin.Tab*` roles equal the realized `TabItemHeader*` keys per theme; `Mocassin.TabStripBackground` is absent; the retired token is not claimed anywhere | PR-fast headless |
| Icon-slot reservation: 16 × 16 `TabIconSlot` in both headers, collapsed while `Icon` is null, `AccessibilityView=Raw`, not focusable, not hit-testable, tab name unchanged | PR-fast headless |
| Icon pass (§5.2): the five `Mocassin.Icon.*` geometries resolve; the mapping realizes on every shipped tree node, project row, and document tab; the fill follows the §5.2 roles per state and theme including high contrast; the `Missing` marker renders in `ErrorForeground` for an unresolved key and is absent from every shipped surface; the slots keep the §5.2 contract at both densities and 1.5× font scale; console tabs stay text-only | PR-fast headless |
| Icon provenance: `Icons.axaml` carries the MIT SPDX header and pinned source line, the provenance table lists exactly the vendored keys with SHA-256 checksums, the licence copy is present, and the `NOTICE.md` entry exists | PR-fast unit |
| Scroll gutter: the realized content edge is at least 3 px clear of the realized scrollbar edge for every §5.1 surface at 1000 × 700, 900 × 600, and 1.5× compact, with the palette and cheat sheet actually scrolled | PR-fast headless |
| Console tab persistence, unknown-id fallback, `Enter` no-op, focus order | PR-fast headless |
| Welcome button label centring at comfortable and compact density | PR-fast headless |
| Inset `ListBox` surface and high-contrast border token; flush shell lists remain transparent | PR-fast headless |
| Matrix theme brushes and 1 px ↔ 2 px border thickness in light, dark, high contrast, and post-realization high-contrast on/off toggles | PR-fast headless |
| `MatrixControl` and embedded/full viewer controls refresh theme roles and fallback/status presentation on `ActualThemeVariantChanged` and `ResourcesChanged` after realization | PR-fast headless |
| Editor heading line-height rule and descender non-clipping at 1.5× compact; short labels with full accessible header names; sort indicator fully visible | PR-fast headless |
| Structure summary facts nested card chrome; void `DetailMessage` top placement/subtitle type; embedded site preview candidate scene update, orbit emphasis, and accessible text | PR-fast headless |
| 1.5× font scale with compact density: no clipping on primary surfaces; the tab header grows above `TabHeight` | PR-fast headless |
| Document tab strip overflow: single horizontal row, hidden scroll viewer with extent beyond viewport, hidden arrow pair without overflow, arrow enable/disable and clamped click-scroll to both ends, selected/new-tab visibility, and close/middle-click/context/drag reordering with offset and outside-visible-strip rejection | PR-fast headless |
| Screenshot baselines for light, dark, high contrast, console tabs, settings, palette, cheat sheet, and the dark tab-hover state; the icon-pass regeneration adds the icon surfaces and open-project captures per §5.2; the 26C Build baselines add workspace light/dark/high-contrast/narrow, result/job table, and recovery | PR-medium |
| Screen-reader pass, 125 %/150 % display scaling, Windows/macOS keyboard pass | Manual; recorded as platform evidence |


## Viewer visual contract (spec 27)

- The full viewer uses a toolbar spanning the top, a star viewport (`ViewerControl`), and an optional collapsible
  settings/legend panel in a fractional star column with a minimum width (220 px, 20–60 % fraction) and a 4 px
  resizable splitter; no fixed-width panel competes with the star viewport. The panel contains occupancy controls,
  live legend rows, presentation/style settings, and PNG export controls (width/height up to 3840 and transparent
  background). Embedded viewer cards use compact chrome, no toolbar/settings/export, apply effective project
  styles/background, and preserve the authoritative numeric tables/help text. The Stable/Unstable shell cards use
  a star/fixed row grid so the embedded viewport has nonzero height.
- Frames are presented through a `WriteableBitmap` at the viewport pixel size with DPI scaling; the overlay layer
  draws labels/indices/guides/selection and renders legend rows both live and into PNG composition, using the
  shared palette roles, high-contrast axes/selection/legend roles, and text/glyph/shape cues so colour is never
  the sole carrier of stability, selection, chirality, or filtered/warning state.
- Renderer status text: normal Windows/Linux hardware mode shows the backend status; macOS shows normal
  **2D projection (software renderer)** with explanatory help text and no error banner; Windows/Linux unexpected
  fallback shows the diagnostic banner and **Open diagnostics** action. MSAA/FXAA/SSAO are deferred: settings
  flags are compatibility-only and capabilities report them unsupported.
- Headless screenshot baselines (`ViewerScreenshotTests`: `viewer-light`, `viewer-dark`, `viewer-highcontrast`,
  `viewer-narrow-light`, `viewer-embedded-light`) are captured with the forced software backend; hardware GPU PNGs
  are deferred platform evidence and are not claimed verified on CI. The baselines were regenerated after the
  resizable panel, occupancy selector, legend rendering, and shell layout fixes.
