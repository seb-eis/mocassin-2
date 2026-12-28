// SPDX-License-Identifier: MIT

using System.Numerics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Picking;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.App.ViewModels.Viewer;

/// <summary>
/// Reusable independently stateful viewer instance used by the full document and embedded previews.
/// </summary>
/// <remarks>
/// Each instance owns its own scene/camera/selection/style/loading/fallback state and render session reference,
/// while sharing the immutable scene service and optional project selection bus. Loads are cancellation-aware and
/// stale results are dropped; disposal detaches session/selection subscriptions and releases session resources.
/// </remarks>
internal sealed partial class ViewerInstanceViewModel : ObservableObject, IDisposable
{
    private readonly ViewerSceneService sceneService;
    private IViewerRenderSession? renderSession;
    private readonly IProjectObjectSelection? selectionBus;
    private CancellationTokenSource? loadCancellation;
    private long loadVersion;
    private bool disposed;
    private int disposeAttempts;
    private ViewerSceneRequest? request;
    private ViewerSceneResult? result;
    private RenderScene? scene;
    private Camera camera = Camera.Default;
    private ViewerSelection selection = ViewerSelection.Empty;
    private ViewerRenderStatus renderStatus = ViewerRenderStatus.Uninitialized;
    private string? statusMessage;
    private bool isLoading;
    private bool hasUserCamera;
    private bool showRenderStats;
    private string? renderStatsText;
    private bool reduceMotion;
    private bool isAnimatingCamera;
    private CancellationTokenSource? cameraAnimationCancellation;
    private Task cameraAnimationTask = Task.CompletedTask;
    private string selectedOrientation = "3D";
    private ViewerSelectionAdapter? selectionAdapter;
    private Func<SceneTag?, bool>? tagValidator;
    private Picker? picker;

    /// <summary>
    /// Initializes one viewer instance.
    /// </summary>
    /// <param name="sceneService">The shared immutable scene service.</param>
    /// <param name="renderSession">The optional host render session.</param>
    /// <param name="selectionBus">The optional project selection bus.</param>
    public ViewerInstanceViewModel(
        ViewerSceneService? sceneService = null,
        IViewerRenderSession? renderSession = null,
        IProjectObjectSelection? selectionBus = null)
    {
        this.sceneService = sceneService ?? new ViewerSceneService();
        this.renderSession = renderSession;
        this.selectionBus = selectionBus;
        if (renderSession is not null)
        {
            renderStatus = renderSession.Status;
            renderSession.StatusChanged += OnRenderStatusChanged;
        }

        if (selectionBus is not null)
        {
            selectionBus.SelectionChanged += OnExternalSelectionChanged;
        }

        this.sceneService.EmbeddedQualityChanged += OnEmbeddedQualityChanged;

        ResetCameraCommand = new RelayCommand(ResetCamera);
        FrameAllCommand = new RelayCommand(FrameAll);
        FrameSelectionCommand = new RelayCommand(FrameSelection, () => Selection.Primary is not null);
        PickPrimaryCommand = new RelayCommand(() => Pick(0, 0, 1, false));
        ClearSelectionCommand = new RelayCommand(ClearSelection, () => !Selection.Tags.IsDefaultOrEmpty);
        ToggleProjectionCommand = new RelayCommand(ToggleProjection);
    }

    /// <summary>Gets the selected renderer status.</summary>
    public ViewerRenderStatus RenderStatus
    {
        get => renderStatus;
        private set
        {
            if (SetProperty(ref renderStatus, value))
            {
                OnPropertyChanged(nameof(RendererMode));
                OnPropertyChanged(nameof(IsFallback));
                OnPropertyChanged(nameof(ShowFallbackBanner));
                OnPropertyChanged(nameof(HelpText));
                OnPropertyChanged(nameof(SummaryText));
                OnPropertyChanged(nameof(AccessibleDescription));
            }
        }
    }

    /// <summary>
    /// Raised when a user camera gesture changes the camera.
    /// </summary>
    public event EventHandler<Camera>? CameraChanged;

    /// <summary>
    /// Raised when a clear single selection gesture activates one scene tag for navigation.
    /// </summary>
    public event EventHandler<SceneTag>? SelectionActivated;

    /// <summary>Gets a value indicating whether this instance has been disposed.</summary>
    public bool IsDisposed => disposed;

    /// <summary>Gets the number of Dispose calls received; intended for lifecycle tests.</summary>
    internal int DisposeAttempts => Volatile.Read(ref disposeAttempts);

    /// <summary>Gets the current scene request.</summary>
    public ViewerSceneRequest? Request
    {
        get => request;
        private set => SetProperty(ref request, value);
    }

    /// <summary>Gets the latest built result.</summary>
    public ViewerSceneResult? Result
    {
        get => result;
        private set => SetProperty(ref result, value);
    }

    /// <summary>Gets the current render scene.</summary>
    public RenderScene? Scene
    {
        get => scene;
        private set
        {
            if (SetProperty(ref scene, value))
            {
                picker = value is null ? null : new Picker(value);
                OnPropertyChanged(nameof(HasScene));
                OnPropertyChanged(nameof(SummaryText));
            }
        }
    }

    /// <summary>Gets a value indicating whether a scene is loaded.</summary>
    public bool HasScene => scene is not null;

    /// <summary>Gets or sets the camera.</summary>
    public Camera Camera
    {
        get => camera;
        private set
        {
            if (SetProperty(ref camera, value))
            {
                OnPropertyChanged(nameof(CameraSummary));
            }
        }
    }

    /// <summary>Gets the current typed selection.</summary>
    public ViewerSelection Selection
    {
        get => selection;
        private set
        {
            if (SetProperty(ref selection, value))
            {
                OnPropertyChanged(nameof(SelectedTag));
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(SelectionSummary));
                FrameSelectionCommand.NotifyCanExecuteChanged();
                ClearSelectionCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the primary selected tag.</summary>
    public SceneTag? SelectedTag => Selection.Primary;

    /// <summary>Gets a value indicating whether a selection exists.</summary>
    public bool HasSelection => Selection.Primary is not null;

    /// <summary>Gets the primary tag's domain, if any.</summary>
    public string? SelectedDomain => Selection.Primary?.Domain;

    /// <summary>Gets the primary tag's detail text, if any.</summary>
    public string? SelectedDetail => Selection.Primary?.Detail;

    /// <summary>Gets the inspector-friendly selection summary.</summary>
    public string SelectionSummary =>
        Selection.Primary is { } tag
            ? string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"Selected: {tag.Domain} {tag.ObjectId?.ToString("D") ?? tag.StableId ?? "item"}{(string.IsNullOrEmpty(tag.Detail) ? string.Empty : " (" + tag.Detail + ")")}")
            : "Nothing selected.";

    /// <summary>Gets a value indicating whether the scene is being built.</summary>
    public bool IsLoading
    {
        get => isLoading;
        private set
        {
            if (SetProperty(ref isLoading, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether render statistics are shown by the host.</summary>
    public bool ShowRenderStats
    {
        get => showRenderStats;
        set => SetProperty(ref showRenderStats, value);
    }

    /// <summary>Gets the latest render statistics summary, when available.</summary>
    public string? RenderStatsText
    {
        get => renderStatsText;
        private set => SetProperty(ref renderStatsText, value);
    }

    /// <summary>Gets the latest render statistics snapshot supplied by the host, for diagnostics.</summary>
    internal RenderStatistics? LastRenderStatistics { get; private set; }

    /// <summary>Updates the displayed render statistics from the host backend.</summary>
    public void UpdateRenderStatistics(RenderStatistics statistics)
    {
        ArgumentNullException.ThrowIfNull(statistics);
        LastRenderStatistics = statistics;
        var text = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{statistics.DrawCalls} draw(s), {statistics.InstancesDrawn} instance(s), {statistics.NodesCulled} culled, {statistics.UploadedBytes} B uploaded");
        if (statistics.FrameWidth > 0 && statistics.FrameHeight > 0)
        {
            text += string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $", {statistics.FrameWidth}×{statistics.FrameHeight}");
        }

        text += string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $", {statistics.LastFrameMilliseconds:0.##} ms");
        if (statistics.SceneMilliseconds > 0 ||
            statistics.CommandRecordingMilliseconds > 0 ||
            statistics.SubmitWaitMilliseconds > 0 ||
            statistics.ReadbackMilliseconds > 0)
        {
            text += string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $" (scene {statistics.SceneMilliseconds:0.##}, record {statistics.CommandRecordingMilliseconds:0.##}, wait {statistics.SubmitWaitMilliseconds:0.##}, readback {statistics.ReadbackMilliseconds:0.##})");
        }

        RenderStatsText = text;
    }

    /// <summary>Gets or sets a value indicating whether non-essential camera animation is disabled.</summary>
    public bool ReduceMotion
    {
        get => reduceMotion;
        set => SetProperty(ref reduceMotion, value);
    }

    /// <summary>Gets a value indicating whether a camera animation is currently running.</summary>
    public bool IsAnimatingCamera
    {
        get => isAnimatingCamera;
        private set => SetProperty(ref isAnimatingCamera, value);
    }

    /// <summary>Gets the currently active camera animation task, or a completed task.</summary>
    internal Task CameraAnimationTask => cameraAnimationTask;

    /// <summary>Gets the transient status or stale-selection notice.</summary>
    public string? StatusMessage
    {
        get => statusMessage;
        private set
        {
            if (SetProperty(ref statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    /// <summary>Gets a value indicating whether a status notice is present.</summary>
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    /// <summary>Gets the renderer mode label.</summary>
    public string RendererMode => RenderStatus.Selection?.StatusText
        ?? RenderStatus.StatusText;

    /// <summary>Gets a value indicating whether software fallback is active on a platform with a preferred GPU backend.</summary>
    public bool IsFallback => RenderStatus.IsFallback;

    /// <summary>Gets a value indicating whether the fallback/diagnostic banner should be shown.</summary>
    public bool ShowFallbackBanner => RenderStatus.IsFallback;

    /// <summary>Gets the status text for the compact footer.</summary>
    public string StatusText => IsLoading
        ? "Building scene…"
        : StatusMessage ?? RenderStatus.StatusText;

    /// <summary>Gets the accessible help text.</summary>
    public string HelpText => string.IsNullOrWhiteSpace(RenderStatus.HelpText)
        ? "Drag to orbit, right-drag to pan, wheel to zoom; arrows orbit, +/- zoom, R resets, F frames."
        : RenderStatus.HelpText + " Drag to orbit, right-drag to pan, wheel to zoom.";

    /// <summary>Gets the accessible summary text.</summary>
    public string SummaryText
    {
        get
        {
            var builder = new System.Text.StringBuilder();
            if (Result is { } current)
            {
                builder.Append(current.SummaryText);
                builder.Append(' ');
            }
            else
            {
                builder.Append("No scene loaded. ");
            }

            if (Selection.Primary is { } tag)
            {
                builder.Append(SelectionSummary).Append(' ');
            }

            builder.Append(RendererMode);
            return builder.ToString().Trim();
        }
    }

    /// <summary>Gets the combined accessible description.</summary>
    public string AccessibleDescription => SummaryText + ". " + HelpText;

    /// <summary>Gets the accessible control name for the current source/mode.</summary>
    public string AccessibilityName => Request?.Source switch
    {
        StructureSceneSource => "Site preview",
        TransitionSceneSource => "Path preview",
        ClusterSceneSource => "Cluster preview",
        EnergyShellSceneSource => "Radial shell preview",
        LatticePreviewSceneSource => "Lattice preview",
        _ => Request?.Presentation.Mode == ViewerSceneMode.EmbeddedPreview ? "3D preview" : "3D viewer",
    };

    /// <summary>Gets the camera summary text.</summary>
    public string CameraSummary => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"{Camera.Projection} at ({Camera.Position.X:0.##}, {Camera.Position.Y:0.##}, {Camera.Position.Z:0.##})");

    /// <summary>Gets the orientation choices for embedded previews.</summary>
    public IReadOnlyList<string> OrientationChoices { get; } = ["3D", "a–b", "a–c", "b–c"];

    /// <summary>Gets or sets the embedded orientation preset.</summary>
    public string SelectedOrientation
    {
        get => selectedOrientation;
        set
        {
            if (value is not null && SetProperty(ref selectedOrientation, value))
            {
                ApplyOrientation(value);
            }
        }
    }

    /// <summary>Gets the reset-camera command.</summary>
    public IRelayCommand ResetCameraCommand { get; }

    /// <summary>Gets the frame-all command.</summary>
    public IRelayCommand FrameAllCommand { get; }

    /// <summary>Gets the frame-selection command.</summary>
    public IRelayCommand FrameSelectionCommand { get; }

    /// <summary>Gets the pick-at-centre test command.</summary>
    public IRelayCommand PickPrimaryCommand { get; }

    /// <summary>Gets the clear-selection command.</summary>
    public IRelayCommand ClearSelectionCommand { get; }

    /// <summary>Gets the projection-toggle command.</summary>
    public IRelayCommand ToggleProjectionCommand { get; }

    /// <summary>Gets the current scene's deterministic bounds.</summary>
    public Bounds3 SceneBounds => scene is null ? Bounds3.Empty : ComputeSceneBounds(scene);

    /// <summary>
    /// Sets the optional host-local selection adapter and stale-tag validator.
    /// </summary>
    public void ConfigureSelection(
        ViewerSelectionAdapter? adapter,
        Func<SceneTag?, bool>? validator = null)
    {
        selectionAdapter = adapter;
        tagValidator = validator;
    }

    /// <summary>
    /// Replaces the scene request and cancels any older in-flight build.
    /// </summary>
    public async Task LoadAsync(ViewerSceneRequest? nextRequest, CancellationToken cancellationToken = default)
    {
        if (disposed)
        {
            return;
        }

        loadCancellation?.Cancel();
        loadCancellation?.Dispose();
        loadCancellation = cancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : new CancellationTokenSource();
        var token = loadCancellation.Token;
        var version = Interlocked.Increment(ref loadVersion);
        Request = nextRequest;
        if (nextRequest is null)
        {
            Result = null;
            Scene = null;
            Selection = ViewerSelection.Empty;
            StatusMessage = null;
            return;
        }

        IsLoading = true;
        StatusMessage = null;
        try
        {
            var built = await sceneService.GetSceneAsync(nextRequest, token).ConfigureAwait(true);
            if (disposed || version != Volatile.Read(ref loadVersion) || token.IsCancellationRequested)
            {
                return;
            }

            Result = built;
            Scene = built.Scene;
            if (built.Scene is not null)
            {
                if (!hasUserCamera)
                {
                    Camera = Camera.FrameBounds(ComputeSceneBounds(built.Scene), 1f);
                }

                PushRender();
                if (nextRequest.SelectedTag is { } selected)
                {
                    SetSelectedTag(selected, additive: false);
                }
                else if (Selection.Tags.Length > 0)
                {
                    Selection = ViewerSelection.Empty;
                    selectionAdapter?.Selected?.Invoke(null);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (version == Volatile.Read(ref loadVersion))
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>
    /// Loads a scene synchronously. Intended for small embedded previews and deterministic tests.
    /// </summary>
    public void LoadNow(ViewerSceneRequest? nextRequest)
    {
        if (disposed)
        {
            return;
        }

        loadCancellation?.Cancel();
        Interlocked.Increment(ref loadVersion);
        Request = nextRequest;
        if (nextRequest is null)
        {
            Result = null;
            Scene = null;
            Selection = ViewerSelection.Empty;
            StatusMessage = null;
            return;
        }

        var built = sceneService.GetScene(nextRequest);
        Result = built;
        Scene = built.Scene;
        if (built.Scene is not null)
        {
            if (!hasUserCamera)
            {
                Camera = Camera.FrameBounds(ComputeSceneBounds(built.Scene), 1f);
            }

            PushRender();
            if (nextRequest.SelectedTag is { } selected)
            {
                SetSelectedTag(selected, additive: false);
            }
        }
    }

    /// <summary>
    /// Captures the current scene through the host capture seam.
    /// </summary>
    public async Task<RenderFrameImage> CaptureAsync(
        RenderCaptureRequest request,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (renderSession is null)
        {
            throw new InvalidOperationException("No render session is attached to this viewer instance.");
        }

        if (scene is not null)
        {
            renderSession.Submit(scene, Camera, Request?.Presentation?.Background);
        }

        return await renderSession.CaptureAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Attaches a host-owned render session and subscribes to its status.
    /// </summary>
    public void AttachRenderSession(IViewerRenderSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (ReferenceEquals(renderSession, session))
        {
            return;
        }

        DetachRenderSession();
        renderSession = session;
        RenderStatus = session.Status;
        session.StatusChanged += OnRenderStatusChanged;
        if (scene is not null)
        {
            session.Submit(scene, Camera, Request?.Presentation?.Background);
        }
    }

    /// <summary>
    /// Detaches the current host render session without disposing it.
    /// </summary>
    public void DetachRenderSession()
    {
        if (renderSession is null)
        {
            return;
        }

        renderSession.StatusChanged -= OnRenderStatusChanged;
        renderSession = null;
        RenderStatus = ViewerRenderStatus.Uninitialized;
    }

    /// <summary>
    /// Gets the attached render session, if any.
    /// </summary>
    public IViewerRenderSession? RenderSession => renderSession;

    /// <summary>
    /// Completes a renderer status update from the host.
    /// </summary>
    public void UpdateRenderStatus(ViewerRenderStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        RenderStatus = status;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Interlocked.Increment(ref disposeAttempts);
        if (disposed)
        {
            return;
        }

        disposed = true;
        cameraAnimationCancellation?.Cancel();
        cameraAnimationCancellation?.Dispose();
        cameraAnimationCancellation = null;
        Interlocked.Increment(ref loadVersion);
        loadCancellation?.Cancel();
        loadCancellation?.Dispose();
        loadCancellation = null;
        if (renderSession is not null)
        {
            renderSession.StatusChanged -= OnRenderStatusChanged;
            renderSession = null;
        }

        if (selectionBus is not null)
        {
            selectionBus.SelectionChanged -= OnExternalSelectionChanged;
        }

        sceneService.EmbeddedQualityChanged -= OnEmbeddedQualityChanged;
        selectionAdapter = null;
        tagValidator = null;
        Request = null;
        Result = null;
        Scene = null;
        Selection = ViewerSelection.Empty;
        StatusMessage = null;
        RenderStatus = ViewerRenderStatus.Uninitialized;
    }

    private void RaiseCameraChanged() => CameraChanged?.Invoke(this, Camera);

    private void PushRender()
    {
        if (scene is not null)
        {
            renderSession?.Submit(scene, Camera, Request?.Presentation?.Background);
        }
    }

    private void OnRenderStatusChanged(object? sender, ViewerRenderStatus status)
    {
        if (sender is IViewerRenderSession source && !ReferenceEquals(source, renderSession))
        {
            return;
        }

        UpdateRenderStatus(status);
    }

    private void OnEmbeddedQualityChanged(object? sender, EventArgs args)
    {
        if (disposed ||
            Request is not { Presentation.Mode: ViewerSceneMode.EmbeddedPreview } currentRequest)
        {
            return;
        }

        LoadNow(currentRequest);
    }

    private void OnExternalSelectionChanged(object? sender, SceneTag? tag)
    {
        if (disposed || Equals(Selection.Primary, tag))
        {
            return;
        }

        if (tag is null)
        {
            Selection = Selection with { Tags = [] };
            return;
        }

        SetSelectedTag(tag, additive: false);
    }

    private void DropStaleSelection(SceneTag tag)
    {
        StatusMessage = $"The selected {tag.Domain} object no longer exists; selection cleared.";
        Selection = Selection with { Tags = [], Hovered = null };
        selectionAdapter?.Selected?.Invoke(null);
    }

    private static Bounds3 ComputeSceneBounds(RenderScene scene)
    {
        var bounds = scene.Box.ToCartesianBounds();
        foreach (var node in scene.Nodes)
        {
            if (node.Kind == SceneNodeKind.Label)
            {
                continue;
            }

            if (node.Instances is { } instances)
            {
                foreach (var instance in instances.Instances)
                {
                    var world = Vector3.Transform(instance.Translation, node.Transform.Matrix);
                    var radius = Math.Max(Math.Abs(instance.Scale.X), Math.Max(Math.Abs(instance.Scale.Y), Math.Abs(instance.Scale.Z)));
                    bounds = bounds.Include(world - new Vector3(radius));
                    bounds = bounds.Include(world + new Vector3(radius));
                }
            }
            else if (!node.Bounds.IsEmpty)
            {
                var center = Vector3.Transform(node.Bounds.Center, node.Transform.Matrix);
                bounds = bounds.Include(center - new Vector3(node.Bounds.Radius));
                bounds = bounds.Include(center + new Vector3(node.Bounds.Radius));
            }
        }

        return bounds.IsEmpty ? new Bounds3(new Vector3(-1f), new Vector3(1f)) : bounds;
    }

    private static Bounds3 BoundsOfTag(RenderScene scene, SceneTag tag)
    {
        var bounds = Bounds3.Empty;
        foreach (var node in scene.Nodes)
        {
            if (node.Instances is { } instances)
            {
                foreach (var instance in instances.Instances)
                {
                    var instanceTag = instance.Tag ?? node.Tag;
                    if (Equals(instanceTag, tag) || (tag.ObjectId is not null && instanceTag?.ObjectId == tag.ObjectId))
                    {
                        var world = Vector3.Transform(instance.Translation, node.Transform.Matrix);
                        bounds = bounds.Include(world - Vector3.One);
                        bounds = bounds.Include(world + Vector3.One);
                    }
                }
            }
            else if (Equals(node.Tag, tag) && !node.Bounds.IsEmpty)
            {
                bounds = bounds.Include(node.Bounds);
            }
        }

        return bounds;
    }
}
