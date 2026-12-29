// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Consoles;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Documents.Project;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Icons;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Export;
using Mocassin.App.ViewModels.Viewer.Overlay;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.App.ViewModels.Viewer.Settings;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Export;
using Mocassin.Rendering.Scenes;

namespace Mocassin.App.ViewModels.Viewer.Document;

/// <summary>
/// The project-scoped full 3D viewer document.
/// </summary>
internal sealed partial class ViewerDocumentViewModel : ProjectDocumentViewModel, IInspectorContributor
{
    private readonly ProjectWorkspaceEntry entry;
    private readonly ViewSettingsWriter writer;
    private readonly IProjectObjectSelection selectionBus;
    private readonly IStorageService storage;
    private readonly IClipboardService clipboard;
    private readonly IConsoleService console;
    private readonly IViewerFrameCapture? frameCapture;
    private readonly ISettingsService? settingsService;
    private SceneTag? pendingSelection;
    private bool initialized;
    private bool disposed;
    private string selectedPreset = "Structure";
    private string backgroundKey = "theme";
    private bool isSettingsPanelVisible = true;
    private int exportWidth = 1280;
    private int exportHeight = 800;
    private bool exportTransparentBackground;
    private string? exportError;

    /// <summary>
    /// Initializes the full viewer document.
    /// </summary>
    public ViewerDocumentViewModel(
        ProjectWorkspaceEntry entry,
        ViewerInstanceViewModel viewer,
        ViewSettingsWriter writer,
        IProjectObjectSelection selectionBus,
        IStorageService storage,
        IClipboardService clipboard,
        IConsoleService console,
        ISettingsService? settingsService = null,
        IViewerFrameCapture? frameCapture = null)
        : base(new DocumentKey(DocumentKinds.ModelViewer, entry.Id), entry.Session.EditCoordinator)
    {
        this.entry = entry ?? throw new ArgumentNullException(nameof(entry));
        Viewer = viewer ?? throw new ArgumentNullException(nameof(viewer));
        this.writer = writer ?? throw new ArgumentNullException(nameof(writer));
        this.selectionBus = selectionBus ?? throw new ArgumentNullException(nameof(selectionBus));
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        this.console = console ?? throw new ArgumentNullException(nameof(console));
        this.settingsService = settingsService;
        this.frameCapture = frameCapture;
        selectedPreset = Settings.Preset;
        backgroundKey = entry.Project.ViewSettings.Background ?? Settings.DefaultBackground;
        Viewer.PropertyChanged += OnViewerPropertyChanged;
        Viewer.CameraChanged += OnCameraChanged;
        Viewer.SelectionActivated += OnSelectionActivated;
        Viewer.ConfigureSelection(null, IsTagValid);
        Coordinator.BeforeSave += OnBeforeSave;
        if (settingsService is not null)
        {
            settingsService.Changed += OnSettingsChanged;
        }

        ExportPngCommand = new AsyncRelayCommand(ExportPngAsync);
        ExportSceneSummaryCommand = new AsyncRelayCommand(ExportSceneSummaryAsync);
        OpenDiagnosticsCommand = new RelayCommand(OpenDiagnostics);
        CopySummaryCommand = new AsyncRelayCommand(CopySummaryAsync);
        RefreshCommand = new AsyncRelayCommand(() => RefreshFromProjectAsync(CancellationToken.None));
        ApplyPresetCommand = new AsyncRelayCommand(ApplyPresetAsync, () => settingsService is not null);
        ResetViewerPreferencesCommand = new AsyncRelayCommand(ResetViewerPreferencesAsync, () => settingsService is not null);
        ApplyBackgroundCommand = new RelayCommand(ApplyBackground, () => CanEditViewSettings);
        ResetObjectStylesCommand = new RelayCommand(ResetObjectStyles, () => CanEditViewSettings);
        ToggleSettingsPanelCommand = new RelayCommand(() => IsSettingsPanelVisible = !IsSettingsPanelVisible);
        InitializeStyleCommands();
        InitializeOccupancy();
    }

    /// <summary>Gets the reusable viewer instance.</summary>
    public ViewerInstanceViewModel Viewer { get; }

    /// <summary>Gets the view-settings writer.</summary>
    public ViewSettingsWriter SettingsWriter => writer;

    /// <summary>Gets the export PNG command.</summary>
    public IAsyncRelayCommand ExportPngCommand { get; }

    /// <summary>Gets the export summary command.</summary>
    public IAsyncRelayCommand ExportSceneSummaryCommand { get; }

    /// <summary>Gets the diagnostics action command.</summary>
    public IRelayCommand OpenDiagnosticsCommand { get; }

    /// <summary>Gets the copy-summary command.</summary>
    public IRelayCommand CopySummaryCommand { get; }

    /// <summary>Gets the refresh command.</summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>
    /// Raised when a full-viewer selection activates its owning editor target.
    /// </summary>
    public event EventHandler<ModelPath>? NavigationRequested;

    /// <summary>
    /// Raised when the viewer selection changes so the shell inspector can refresh.
    /// </summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Gets the named presentation presets.</summary>
    public IReadOnlyList<string> PresetNames { get; } = ["Structure", "Transitions", "Interactions", "Publication"];

    /// <summary>Gets or sets the selected app-local presentation preset.</summary>
    public string SelectedPreset
    {
        get => selectedPreset;
        set => SetProperty(ref selectedPreset, value);
    }

    /// <summary>Gets or sets the project background key or color to apply.</summary>
    public string BackgroundKey
    {
        get => backgroundKey;
        set => SetProperty(ref backgroundKey, value ?? string.Empty);
    }

    /// <summary>Gets a value indicating whether project view settings may be written.</summary>
    public bool CanEditViewSettings => entry.Session.EditCoordinator.CanEdit;

    /// <summary>Gets the command that applies the selected app-local presentation preset.</summary>
    public IAsyncRelayCommand ApplyPresetCommand { get; }

    /// <summary>Gets the command that restores app-local viewer defaults.</summary>
    public IAsyncRelayCommand ResetViewerPreferencesCommand { get; }

    /// <summary>Gets the command that applies the project background key.</summary>
    public IRelayCommand ApplyBackgroundCommand { get; }

    /// <summary>Gets the command that clears all project object styles.</summary>
    public IRelayCommand ResetObjectStylesCommand { get; }

    /// <summary>Gets or sets the export image width in pixels (1..3840).</summary>
    public int ExportWidth
    {
        get => exportWidth;
        set => SetProperty(ref exportWidth, value);
    }

    /// <summary>Gets or sets the export image height in pixels (1..3840).</summary>
    public int ExportHeight
    {
        get => exportHeight;
        set => SetProperty(ref exportHeight, value);
    }

    /// <summary>Gets or sets whether the exported PNG has a transparent background.</summary>
    public bool ExportTransparentBackground
    {
        get => exportTransparentBackground;
        set => SetProperty(ref exportTransparentBackground, value);
    }

    /// <summary>Gets the last export-setting validation message.</summary>
    public string? ExportError
    {
        get => exportError;
        private set
        {
            if (SetProperty(ref exportError, value))
            {
                OnPropertyChanged(nameof(HasExportError));
            }
        }
    }

    /// <summary>Gets a value indicating whether an export validation message is present.</summary>
    public bool HasExportError => !string.IsNullOrWhiteSpace(ExportError);

    /// <summary>Gets or sets a value indicating whether the full viewer settings panel is visible.</summary>
    public bool IsSettingsPanelVisible
    {
        get => isSettingsPanelVisible;
        set => SetProperty(ref isSettingsPanelVisible, value);
    }

    /// <summary>Gets the command that shows or hides the viewer settings panel.</summary>
    public IRelayCommand ToggleSettingsPanelCommand { get; }

    /// <inheritdoc />
    public override string Title => $"3D Viewer — {entry.Name}";

    /// <inheritdoc />
    public override object? Icon => new AppIcon(IconKeys.Viewer);

    /// <inheritdoc />
    public override string? ToolTip => entry.Path;

    /// <summary>Gets the renderer mode text.</summary>
    public string RendererMode => Viewer.RendererMode;

    /// <summary>Gets a value indicating whether fallback diagnostics apply.</summary>
    public bool IsFallback => Viewer.IsFallback;

    /// <summary>Gets the fallback/status help text.</summary>
    public string StatusText => Viewer.StatusText;

    /// <summary>Gets the accessible summary.</summary>
    public string SummaryText => Viewer.SummaryText;

    /// <summary>Gets the accessible help text.</summary>
    public string HelpText => Viewer.HelpText;

    /// <summary>Gets the selected tag.</summary>
    public SceneTag? SelectedTag => Viewer.SelectedTag;

    /// <summary>Gets the selection summary text.</summary>
    public string SelectionSummary => Viewer.SelectionSummary;

    /// <summary>Gets the viewer settings.</summary>
    public ViewerSettings Settings => settingsService?.Current.Viewer ?? ViewerSettings.Default;

    /// <summary>Gets the live overlay/legend rows derived from the current scene, overlay template, and renderer state.</summary>
    public IReadOnlyList<ViewerLegendRow> LegendRows =>
        ViewerOverlayBuilder.Build(
            Viewer.Scene,
            Viewer.Camera,
            1,
            1,
            Viewer.Selection,
            Viewer.Request?.Presentation,
            Viewer.Result?.Energy,
            Viewer.RendererMode,
            Viewer.Result).Legend;

    /// <summary>
    /// Initializes and loads the viewer scene once.
    /// </summary>
    public async Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        if (initialized)
        {
            return;
        }

        initialized = true;
        Viewer.ShowRenderStats = Settings.ShowRenderStats;
        Viewer.ReduceMotion = settingsService?.Current.ReduceMotion ?? false;
        await Viewer.LoadAsync(CreateRequest(), cancellationToken).ConfigureAwait(true);
        if (ViewerCameraMapper.TryCreate(entry.Project.ViewSettings.Camera) is { } persisted)
        {
            Viewer.SetPersistedCamera(persisted);
        }

        if (pendingSelection is { } selected)
        {
            Viewer.SetSelectedTag(selected);
        }
    }

    /// <summary>
    /// Opens or updates the viewer with a selected model object.
    /// </summary>
    public async Task SelectTagAsync(SceneTag? tag, CancellationToken cancellationToken = default)
    {
        pendingSelection = tag;
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(true);
        if (tag is null)
        {
            Viewer.ClearSelection();
        }
        else
        {
            Viewer.SetSelectedTag(tag);
        }
    }

    /// <summary>
    /// Refreshes the scene after a project or settings change.
    /// </summary>
    public async Task RefreshFromProjectAsync(CancellationToken cancellationToken = default)
    {
        if (!initialized)
        {
            return;
        }

        var selected = Viewer.SelectedTag ?? pendingSelection;
        Viewer.ShowRenderStats = Settings.ShowRenderStats;
        Viewer.ReduceMotion = settingsService?.Current.ReduceMotion ?? false;
        await Viewer.LoadAsync(CreateRequest(), cancellationToken).ConfigureAwait(true);
        if (selected is not null)
        {
            Viewer.SetSelectedTag(selected);
        }
    }

    /// <summary>
    /// Reports a stale Show-in-3D selection to the application console.
    /// </summary>
    public void ReportStaleSelection(string domain, Guid objectId)
    {
        console.Write(
            ConsoleSeverity.Warning,
            "viewer",
            string.Create(
                CultureInfo.InvariantCulture,
                $"The selected {domain} object '{objectId:D}' no longer exists; the viewer opened without selection."));
    }

    /// <summary>
    /// Creates the full-viewer scene request from the current project and app settings.
    /// </summary>
    public ViewerSceneRequest CreateRequest()
    {
        var project = entry.Project;
        var settings = Settings;
        var template = project.Parameterizations.FirstOrDefault();
        var overlay = new ViewerEnergyOverlayOptions(
            template is not null,
            template?.Id.Value,
            template?.Name);
        var presentation = new ViewerScenePresentation(
            Mode: ViewerSceneMode.Full,
            ShowCell: true,
            ShowAtoms: true,
            ShowTransitions: settings.ShowTransitions,
            ShowPairs: settings.ShowPairs,
            ShowClusters: settings.ShowClusters,
            ShowLabels: settings.ShowLabels,
            ShowIndices: settings.ShowLabels,
            ShowAxes: settings.ShowAxes,
            ShowScaleBar: true,
            TransitionPathMode: TransitionPathMode.Local,
            Overlay: overlay,
            StyleOverrides: ViewerStyleResolver.FromProject(project),
            RenderBox: project.ViewSettings.RenderBox,
            ColorBlindSafePalette: settings.ColorBlindSafePalette,
            LightingPreset: settings.LightingPreset,
            Quality: settings.Quality switch
            {
                ViewerQualityPreset.Low => 0,
                ViewerQualityPreset.High => 2,
                _ => 1,
            },
            Background: ViewerStyleResolver.ResolveBackground(
                project.ViewSettings.Background ?? settings.DefaultBackground),
            ShowViewCube: settings.ShowViewCube,
            AtomScale: settings.AtomScale,
            BondRadius: settings.BondRadius,
            ArrowThickness: settings.ArrowThickness,
            MsaaSampleCount: 1,
            ShowRenderStats: settings.ShowRenderStats);
        var source = new ProjectSceneSource(
            project,
            CurrentOccupancy,
            template?.Id.Value,
            overlay);
        return new ViewerSceneRequest(source, presentation, pendingSelection ?? Viewer.SelectedTag);
    }

    /// <inheritdoc />
    public object? CreateInspector(InspectorSelection selection) =>
        new InspectorSummaryViewModel(
            "3D Viewer",
            [
                SummaryText,
                SelectionSummary,
                "Renderer: " + RendererMode,
                Viewer.IsFallback
                    ? "Fallback: " + (Viewer.RenderStatus.Message ?? Viewer.RenderStatus.ReasonCode ?? "software fallback")
                    : "Renderer status: " + Viewer.RenderStatus.Status,
                "Occupancy: " + OccupancySummary,
                "Camera: " + Viewer.CameraSummary,
                "The viewer never edits geometry; only view settings are persisted.",
            ]);

    /// <inheritdoc />
    protected override async void OnProjectChanged(ProjectChangedEventArgs args)
    {
        if (args.Kind is ProjectChangeKind.ViewSettings or ProjectChangeKind.Saved or ProjectChangeKind.Replaced)
        {
            return;
        }

        await RefreshFromProjectAsync(CancellationToken.None).ConfigureAwait(true);
    }

    /// <inheritdoc />
    protected override void OnDisposed()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Viewer.PropertyChanged -= OnViewerPropertyChanged;
        Viewer.CameraChanged -= OnCameraChanged;
        Viewer.SelectionActivated -= OnSelectionActivated;
        Coordinator.BeforeSave -= OnBeforeSave;
        if (settingsService is not null)
        {
            settingsService.Changed -= OnSettingsChanged;
        }

        writer.Dispose();
        Viewer.Dispose();
    }

    private async Task ExportPngAsync()
    {
        var path = await storage.PickSaveImageAsync(
            SafeFileName(entry.Name) + "-viewer.png",
            CancellationToken.None).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (ExportWidth is < 1 or > 3840 || ExportHeight is < 1 or > 3840)
        {
            ExportError = "Export width and height must be between 1 and 3840 pixels (up to 4K).";
            return;
        }

        ExportError = null;
        try
        {
            var request = new RenderCaptureRequest(
                ExportWidth,
                ExportHeight,
                TransparentBackground: ExportTransparentBackground,
                Background: ViewerStyleResolver.ResolveBackground(
                    entry.Project.ViewSettings.Background ?? Settings.DefaultBackground));
            RenderFrameImage image;
            if (frameCapture is not null)
            {
                image = await frameCapture.CaptureAsync(Viewer, request).ConfigureAwait(true);
            }
            else
            {
                image = await Viewer.CaptureAsync(request).ConfigureAwait(true);
            }

            await storage.WriteBytesAsync(path, PngFrameWriter.Encode(image)).ConfigureAwait(true);
            Viewer.UpdateRenderStatus(Viewer.RenderStatus);
            console.Write(ConsoleSeverity.Information, "viewer", $"Exported viewer image to '{path}'.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            console.Write(ConsoleSeverity.Error, "viewer", $"Viewer image export failed: {exception.Message}");
        }
    }

    private async Task ExportSceneSummaryAsync()
    {
        var path = await storage.PickSaveTextAsync(
            "Export viewer scene summary",
            SafeFileName(entry.Name) + "-viewer-summary.json",
            "json",
            CancellationToken.None).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var json = ViewerSceneSummaryExporter.ToJson(
                entry.Project,
                Viewer.Result,
                Viewer.Camera,
                Viewer.Selection,
                Viewer.RendererMode,
                Viewer.RenderStatus.Message ?? Viewer.RenderStatus.ReasonCode,
                Settings);
            await storage.WriteTextAsync(path, json).ConfigureAwait(true);
            console.Write(ConsoleSeverity.Information, "viewer", $"Exported viewer scene summary to '{path}'.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            console.Write(ConsoleSeverity.Error, "viewer", $"Viewer summary export failed: {exception.Message}");
        }
    }

    private void OpenDiagnostics()
    {
        var status = Viewer.RenderStatus;
        var capabilities = status.Capabilities;
        var statistics = Viewer.LastRenderStatistics;
        var report = string.Create(
            CultureInfo.InvariantCulture,
            $"Renderer report: mode={Viewer.RendererMode}; status={status.Status}; reason={status.ReasonCode ?? "none"}; fallback={status.IsFallback}; platformDefault={status.IsPlatformDefault}; detail={status.Message ?? "none"}");
        if (capabilities is not null)
        {
            report += string.Create(
                CultureInfo.InvariantCulture,
                $"; api={capabilities.ApiName}; adapter={capabilities.Renderer}; vendor={capabilities.Vendor}; driver={capabilities.Version}; deviceType={capabilities.DeviceType ?? "unknown"}; deviceId=0x{capabilities.DeviceId:X4}; maxTexture={capabilities.MaxTextureSize}");
        }

        if (statistics is not null)
        {
            var viewport = statistics.FrameWidth > 0 && statistics.FrameHeight > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{statistics.FrameWidth}x{statistics.FrameHeight}")
                : "unknown";
            report += string.Create(
                CultureInfo.InvariantCulture,
                $"; viewport={viewport}; stats={statistics.DrawCalls} draw(s), {statistics.InstancesDrawn} instance(s), {statistics.NodesCulled} culled, {statistics.UploadedBytes} B uploaded, {statistics.LastFrameMilliseconds:0.##} ms; phases(ms) scene={statistics.SceneMilliseconds:0.##} record={statistics.CommandRecordingMilliseconds:0.##} submitWait={statistics.SubmitWaitMilliseconds:0.##} readback={statistics.ReadbackMilliseconds:0.##}");
        }
        else
        {
            report += "; viewport=unknown; stats=none";
        }

        console.Write(ConsoleSeverity.Warning, "viewer", report);
        console.Write(ConsoleSeverity.Information, "viewer", Viewer.HelpText);
    }

    private async Task CopySummaryAsync()
    {
        var text = Viewer.SummaryText + "\n" + SelectionSummary;
        await clipboard.SetTextAsync(text).ConfigureAwait(true);
        console.Write(ConsoleSeverity.Information, "viewer", "Copied the viewer summary.");
    }

    private void OnViewerPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ViewerInstanceViewModel.SummaryText)
            or nameof(ViewerInstanceViewModel.RenderStatus)
            or nameof(ViewerInstanceViewModel.RendererMode)
            or nameof(ViewerInstanceViewModel.IsFallback)
            or nameof(ViewerInstanceViewModel.StatusText)
            or nameof(ViewerInstanceViewModel.Selection)
            or nameof(ViewerInstanceViewModel.SelectedTag)
            or nameof(ViewerInstanceViewModel.Scene)
            or nameof(ViewerInstanceViewModel.Result)
            or nameof(ViewerInstanceViewModel.Request))
        {
            OnPropertyChanged(nameof(LegendRows));
            OnPropertyChanged(nameof(RendererMode));
            OnPropertyChanged(nameof(IsFallback));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(SummaryText));
            OnPropertyChanged(nameof(HelpText));
            OnPropertyChanged(nameof(SelectedTag));
            OnPropertyChanged(nameof(SelectionSummary));
            if (args.PropertyName is nameof(ViewerInstanceViewModel.SelectedTag)
                or nameof(ViewerInstanceViewModel.Selection))
            {
                RefreshSelectedStyleFields();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private void OnSelectionActivated(object? sender, SceneTag tag)
    {
        if (!IsTagValid(tag))
        {
            Viewer.ClearSelection();
            ReportStaleSelection(tag.Domain, tag.ObjectId ?? Guid.Empty);
            return;
        }

        if (ResolveNavigationPath(tag) is { } path)
        {
            NavigationRequested?.Invoke(this, path);
        }
    }

    private ModelPath? ResolveNavigationPath(SceneTag tag)
    {
        var project = entry.Project;
        switch (tag.Domain)
        {
            case ModelEditorDomains.CellSite:
                return tag.ObjectId is { } siteId && project.Find(new CellSiteId(siteId)) is not null
                    ? new ModelPath(ModelEditorDomains.CellSite, siteId)
                    : null;
            case ModelEditorDomains.Cluster:
                return tag.ObjectId is { } clusterId && project.FindCluster(new ClusterId(clusterId)) is not null
                    ? new ModelPath(ModelEditorDomains.Cluster, clusterId, ClusterProperty(tag.Detail))
                    : null;
            case ModelEditorDomains.KineticTransition:
                return tag.ObjectId is { } kineticId && project.Find(new KineticTransitionId(kineticId)) is not null
                    ? new ModelPath(ModelEditorDomains.KineticTransition, kineticId)
                    : null;
            case ModelEditorDomains.MetropolisTransition:
                return tag.ObjectId is { } metropolisId && project.Find(new MetropolisTransitionId(metropolisId)) is not null
                    ? new ModelPath(ModelEditorDomains.MetropolisTransition, metropolisId)
                    : null;
            case ModelEditorDomains.Doping:
                return tag.ObjectId is { } dopingId && project.Find(new DopingId(dopingId)) is not null
                    ? new ModelPath(ModelEditorDomains.Doping, dopingId)
                    : null;
            case "pair":
                if (ResolvePairPath(tag) is { } pairPath)
                {
                    return pairPath;
                }

                return tag.ObjectId is { } centerId && project.Find(new CellSiteId(centerId)) is not null
                    ? new ModelPath(ModelEditorDomains.CellSite, centerId)
                    : null;
            default:
                return null;
        }
    }

    private ModelPath? ResolvePairPath(SceneTag tag)
    {
        var energyId = DetailValue(tag.Detail, "energy");
        if (string.IsNullOrWhiteSpace(energyId))
        {
            return null;
        }

        var template = entry.Project.Parameterizations.FirstOrDefault();
        if (template is null)
        {
            return null;
        }

        if (template.StablePairSets.Any(set => string.Equals(set.EnergyId, energyId, StringComparison.Ordinal)))
        {
            return new ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                "stablePairSets/" + energyId);
        }

        if (template.UnstablePairSets.Any(set => string.Equals(set.EnergyId, energyId, StringComparison.Ordinal)))
        {
            return new ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                "unstablePairSets/" + energyId);
        }

        return null;
    }

    private bool IsTagValid(SceneTag? tag)
    {
        if (tag is null)
        {
            return true;
        }

        var project = entry.Project;
        return tag.Domain switch
        {
            ModelEditorDomains.CellSite => tag.ObjectId is null || project.Find(new CellSiteId(tag.ObjectId.Value)) is not null,
            ModelEditorDomains.Cluster => tag.ObjectId is null || project.FindCluster(new ClusterId(tag.ObjectId.Value)) is not null,
            ModelEditorDomains.KineticTransition => tag.ObjectId is null || project.Find(new KineticTransitionId(tag.ObjectId.Value)) is not null,
            ModelEditorDomains.MetropolisTransition => tag.ObjectId is null || project.Find(new MetropolisTransitionId(tag.ObjectId.Value)) is not null,
            ModelEditorDomains.Doping => tag.ObjectId is null || project.Find(new DopingId(tag.ObjectId.Value)) is not null,
            "pair" => tag.ObjectId is null || project.Find(new CellSiteId(tag.ObjectId.Value)) is not null,
            _ => true,
        };
    }

    private static string? ClusterProperty(string? detail) =>
        detail is not null && detail.StartsWith("offset:", StringComparison.Ordinal)
            ? detail
            : null;

    private static string? DetailValue(string? detail, string key)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return null;
        }

        var prefix = key + ":";
        foreach (var part in detail.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith(prefix, StringComparison.Ordinal))
            {
                var value = part[prefix.Length..];
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        }

        return null;
    }

    private void OnCameraChanged(object? sender, Mocassin.Rendering.Cameras.Camera camera)
    {
        if (!disposed)
        {
            writer.StageCamera(ViewerCameraMapper.ToSettings(camera));
        }
    }

    private void OnBeforeSave(object? sender, EventArgs args) => writer.Flush();

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        SelectedPreset = settings.Viewer.Preset;
        Viewer.ReduceMotion = settings.ReduceMotion;
        if (entry.Project.ViewSettings.Background is null)
        {
            BackgroundKey = settings.Viewer.DefaultBackground;
        }

        if (initialized && !disposed)
        {
            _ = RefreshFromProjectAsync(CancellationToken.None);
        }
    }

    private async Task ApplyPresetAsync()
    {
        if (settingsService is null)
        {
            return;
        }

        await settingsService.MutateAsync(
            current => current with { Viewer = current.Viewer.ApplyPreset(SelectedPreset) }).ConfigureAwait(true);
    }

    private async Task ResetViewerPreferencesAsync()
    {
        if (settingsService is null)
        {
            return;
        }

        await settingsService.MutateAsync(
            current => current with { Viewer = ViewerSettings.Default }).ConfigureAwait(true);
    }

    private void ApplyBackground()
    {
        if (!CanEditViewSettings)
        {
            return;
        }

        var value = string.IsNullOrWhiteSpace(BackgroundKey) ||
            string.Equals(BackgroundKey.Trim(), "theme", StringComparison.OrdinalIgnoreCase)
            ? null
            : BackgroundKey.Trim();
        var result = writer.SetBackground(value);
        if (result.Outcome == EditApplyOutcome.Applied && result.HasChange)
        {
            _ = RefreshFromProjectAsync(CancellationToken.None);
            OnPropertyChanged(nameof(CanEditViewSettings));
        }
    }

    private void ResetObjectStyles()
    {
        if (!CanEditViewSettings)
        {
            return;
        }

        var result = writer.ResetObjectStyles();
        if (result.Outcome == EditApplyOutcome.Applied && result.HasChange)
        {
            _ = RefreshFromProjectAsync(CancellationToken.None);
        }
    }

    private static string SafeFileName(string name)
    {
        const string invalid = "\\/:*?\"<>|";
        var cleaned = new string(name.Select(character => invalid.Contains(character) || char.IsControl(character) ? '_' : character).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "project" : cleaned;
    }
}
