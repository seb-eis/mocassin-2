# GUI command-palette freeze

## Question

Does the command-palette freeze reproduce under narrow-window and layout stress?

## Answer

No. The 408-case reproduction matrix did not reproduce the freeze, and it remains an intermittent fault. This is an
internal reproduction with no external primary source; it records what the repository observed and tested itself.

## Evidence and sources

- The archived pre-migration maintenance record for this freeze, which holds the original observation and the
  reproduction plan.
- The reproduction probe and its results recorded in this note: the 408-case headless matrix, the splitter and
  open-path probes, and the X11/Xvfb runs.
- The Avalonia issue and pull-request numbers in the root-cause table are upstream context for the hypothesis, not
  the source of this finding.

## Observed freeze

On Linux, after the main window was resized smaller, opening the command palette intermittently drove the process
to 100 % of one core. The process had to be killed. The report was not reproduced on a later attempt, so the
freeze remains an unresolved intermittent fault rather than a fixed or cosmetic issue.

## Reproduction attempt

The probe used the real `ShellWindow`, the production composition, the real settings store, and the existing
headless session. To force the window below its production minimum, the probe cleared `MinWidth`/`MinHeight` on the
test window only; production `ShellWindow.axaml` keeps 900 × 600 DIP.

The matrix varied:

| Dimension | Values |
| --- | --- |
| Window size (DIP) | 1200×800, 1000×700, 900×600, 901×601, 800×520, 700×450, 620×580, 640×600, 620×460, 500×400, 900×300, 620×130, 620×120, 620×100, 300×100, 100×100, 50×50 |
| Font scale | 1.0×, 1.25×, 1.5× |
| Density | comfortable, compact |
| Theme | light, dark |
| Palette open path | `ShowPaletteCommand` and the `Ctrl+Shift+P` catalog gesture |
| Focus before open | console filter text box, a control inside the subtree the palette disables |
| Palette state | empty results (`zzz-no-command`), a real query (`toggle`), 8 × Down, 8 × Up, and a 600-character query |
| Resize while open | every size applied again with the palette open |
| Close | `Escape`, then focus restore to the captured console filter |

That is 408 cases (17 × 3 × 2 × 2 × 2), each running the full palette-state sequence. Every operation was wrapped in
a `LayoutUpdated` counter. The maximum observed layout-pass count for a single operation in any case was **2**. A
self-perpetuating measure/arrange cycle would have raised the count or crossed the 40-pass assertion; it did not.

Two further headless probes covered splitter drags of −200, −100, 0, +100, and +200 DIP followed by a resize,
palette open, query, and `Escape` (the `GridSplitter` pixel-star conversion path), and command versus gesture open
on the same resize sequence. Both passed without a hang.

The real X11 path was exercised under Xvfb:

1. An in-process probe used `AppBuilder … UsePlatformDetect()`, the real `ShellWindow`, client sizes 900×600,
   620×580, 500×400, and 900×300 DIP with the test window minimums cleared. The palette was opened by command, the
   search focused, a query typed, and the palette closed. The run passed at scaling 1.0 and with
   `AVALONIA_GLOBAL_SCALE_FACTOR=1.5` (`RenderScaling` reported 1.5).
2. The Release `Mocassin.App` was launched under Xvfb at 1600×1200 and 1024×600 with
   `AVALONIA_GLOBAL_SCALE_FACTOR=1.5`. `Ctrl+Shift+P` was sent with XTest after setting input focus; the palette was
   confirmed open by the scrim darkening the sampled frame (mean channel 244.65 closed → 147.67 open), and `Escape`
   restored 244.65. With the palette open, the window was resized externally to 900×300, 600×400, 1350×900,
   1000×500, 700×400, and 500×300 physical pixels. CPU stayed at 0.0 % for every step. X11 clamped the programmatic
   resize to the 900 × 600 DIP minimum (1350 × 900 physical at 1.5 scaling).
3. No application log entry was written during any run (`app*.log` empty), and no exception was thrown.

## Root-cause hypothesis and evidence

No code path was proven to cycle, so the root cause remains a hypothesis. The strongest evidence points away from a
framework-level loop on the current pin: Avalonia 12.1.6 already contains the upstream fixes for the symptom class:

| Fixed in | Change |
| --- | --- |
| 12.1.1 | `#21808` line-break enumerator infinite loop; `#21864` infinite loop in tab-stop search with `TabNavigation=Once` |
| 12.1.2 | `#22119` infinite loop when a text run shapes to no glyphs |
| 12.1.5 | `#22488` `Window` arrange when its size is platform constrained |

That makes a framework loop unlikely on this pin, but not impossible. The candidate application paths are:

| Path | Location | Why it is plausible |
| --- | --- | --- |
| Fixed overlay geometry | `src/dotnet/Mocassin.App.Views/Commands/CommandPaletteView.axaml` — `Width="620"`, `MaxHeight="460"`, `Margin="0,120,0,0"`, `VerticalAlignment="Top"` | The palette is the only fixed-size card that can overhang a client area narrower than 620 DIP or shorter than 580 DIP. No loop appeared down to 50×50 DIP headless or at the smallest real client sizes. |
| Layer state machine | `src/dotnet/Mocassin.App.Views/Shell/ShellLayerCoordinator.cs` — `HandleStateChange`, `ApplyModality`, `SetEnabled`, `PostInitialFocus`, `PostFocusRestore` | Opening the palette disables the shell root, re-enables the palette, and posts focus at `DispatcherPriority.Loaded`. The guards are the `next == activeLayer` early return, the `updating` reentrancy flag, `SetEnabled` on a real change only, and a `ComputeLayer()` re-check inside the posted focus job. A broken guard here would spin rather than loop in layout. |
| Layout apply ↔ fraction capture | `src/dotnet/Mocassin.App.Views/Shell/ShellView.axaml.cs` — `ApplyLayout`, `CaptureFractions` | `ApplyLayout` writes star lengths and minima from fractions; `CaptureFractions` reads actual sizes only on splitter `DragCompleted` and key-up. A resize does not feed sizes back into fractions, so no measure↔fraction cycle exists today. A future `SizeChanged` handler would create one. |
| Layout persistence ↔ settings apply | `src/dotnet/Mocassin.App.ViewModels/Shell/ShellViewModel.Layout.cs` — `OnRegionPropertyChanged`, `ScheduleLayoutPersist`, `CaptureLayout`, `ApplySettings`, `PersistLayoutAsync` | A fraction change schedules a persist; the persist sets `suppressSettingsApply`, and `ApplySettings` sets fractions under `applyingLayout`. Those guards prevent a settings↔layout loop. Removing either could let a non-idempotent normalization oscillate. |
| Palette result refresh | `src/dotnet/Mocassin.App.ViewModels/Commands/CommandPaletteViewModel.cs` — `Refresh` | Every keystroke clears and re-adds `Results` and writes `SelectedCommand` through a two-way `ListBox.SelectedItem` binding. With zero or many results and list scroll-into-view this is reentrant, though the matrix bounded it. |
| Focus/visibility ordering | `src/dotnet/Mocassin.App.Views/Shell/ShellWindow.axaml` and `ShellLayerCoordinator.cs` — `PostInitialFocus` | The palette is shown by an `IsVisible` binding on a hidden sibling grid, then focus is posted after layout. Focusing synchronously during the visibility change would reintroduce a measure/focus interaction. |

## Affected UI surfaces

- The command palette overlay: its fixed 620 × 460 card, scrim, search field, and results list.
- The shell layer and modality machinery that enables/disables the shell root and restores focus.
- The workspace layout fractions, splitter sizing, and persisted layout settings, which interact with a resize.
- The palette result list, whose selection and scroll-into-view behaviour is reentrant on each keystroke.

## Negative result

The freeze did not reproduce:

- all 408 headless cases completed with no hang, exception, or runaway render; the full matrix took 1 min 58 s;
- the maximum layout-pass count stayed at 2, far below a self-perpetuating cycle;
- the splitter, command/gesture, real-X11, and live Xvfb runs all completed with 0.0 % CPU;
- no exception or log entry was produced.

No source, test, contract, or settings change was made, and the fault is not claimed fixed; the negative result is
evidence, not a resolution. A speculative width clamp or a defensive template change was rejected because no
failing layout state was observed.

## Limitations and what was not checked

- The probe did not cover Wayland, other Avalonia versions, GPU/driver combinations, live window-manager resizes,
  or the production minimum of 900 × 600; the test window minimums were cleared.
- No stack or trace was captured because the freeze did not reproduce, so the root cause remains unproven.

## Effect

No source, test, contract, or settings change was made. The freeze remains unresolved and intermittent. The durable
rule and evidence checklist below are the only output of this note.

## Durable rule and follow-up

If the freeze recurs, capture evidence before changing code. At minimum record: client size in DIP and physical
pixels, `RenderScaling`/display scaling, window state, whether the client area is actually below the 900 × 600
minimum, the WM/compositor and X11-versus-Wayland session, the theme/density/contrast/font-scale/accent settings, the
palette open path and state, whether the window was resized before/during/after opening, and the process CPU state.
The decisive artifact is a UI-thread stack while it spins (`dotnet-stack report -p <pid>`, or
`gdb -p <pid> -batch -ex "thread apply all bt"`) plus a short `dotnet-trace` or `perf` capture, which separates a
managed layout/measure loop from a render-thread or X11 wait loop. Also record the `LayoutUpdated` pass rate, whether
`Dispatcher.UIThread` is running jobs or blocked, and a copy of `Mocassin.Settings.json` so the state can be replayed.

Use that evidence to build the failing test first. Do not add a speculative clamp to the palette width. Preserve the
layout persistence and modality guards; a new size or visibility handler that feeds sizes back into fractions or
settings must be checked for a measure↔fraction↔settings cycle.

**Source.** The archived pre-migration maintenance record for this freeze and the reproduction probe described
above; the technical observations are unchanged.
