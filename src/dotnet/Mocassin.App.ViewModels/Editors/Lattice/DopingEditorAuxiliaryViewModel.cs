// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using ProjectModel = Mocassin.Core.Project.Project;

using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Packages.Visualization;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// The doping document's auxiliary region: the read-only sequence plus the preview panel.
/// </summary>
internal sealed partial class DopingEditorAuxiliaryViewModel : ObservableObject, IDisposable
{
    private ProjectModel project;
    private readonly Func<Guid?>? selectedDopingId;
    private string? editError;
    private bool disposed;

    /// <summary>
    /// Initializes the auxiliary card.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="previewSource">The app-local preview source.</param>
    /// <param name="modelHasher">The app-local model-hash seam.</param>
    /// <param name="timeProvider">The debounce clock.</param>
    /// <param name="dispatcher">The UI dispatcher.</param>
    /// <param name="viewerSceneService">The optional shared viewer scene service.</param>
    /// <param name="selectedDopingId">The optional current-row doping id selector.</param>
    public DopingEditorAuxiliaryViewModel(
        ProjectModel project,
        ILatticePreviewSource previewSource,
        IProjectModelHasher modelHasher,
        TimeProvider timeProvider,
        IUiDispatcher dispatcher,
        ViewerSceneService? viewerSceneService = null,
        Func<Guid?>? selectedDopingId = null)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        this.selectedDopingId = selectedDopingId;
        OpenIn3DViewerCommand = new RelayCommand(OpenIn3DViewer, () => project.Dopings.Length > 0);
        Sequence = new DopingSequenceViewModel();
        Preview = new DopingPreviewViewModel(project, previewSource, modelHasher, timeProvider, dispatcher);
        EmbeddedViewer = new ViewerInstanceViewModel(
            viewerSceneService ?? new ViewerSceneService());
        Preview.PreviewChanged += OnPreviewChanged;
        Sequence.Refresh(project, Preview.Report);
    }

    /// <summary>Gets the sequence visual.</summary>
    public DopingSequenceViewModel Sequence { get; }

    /// <summary>Gets the preview panel.</summary>
    public DopingPreviewViewModel Preview { get; }

    /// <summary>Gets the embedded lattice-preview viewer.</summary>
    public ViewerInstanceViewModel EmbeddedViewer { get; }

    /// <summary>Gets the command that opens the full viewer with the selected doping.</summary>
    public IRelayCommand OpenIn3DViewerCommand { get; }

    /// <summary>Raised when the auxiliary card requests navigation to another editor or the full viewer.</summary>
    public event EventHandler<ModelPath>? NavigationRequested;

    /// <summary>Gets the accessible embedded-preview summary.</summary>
    public string PreviewSummaryText => EmbeddedViewer.SummaryText;

    /// <summary>Gets any fallback warning from the embedded preview-lattice build.</summary>
    public string? PreviewWarningText => EmbeddedViewer.Result?.Warnings.IsDefaultOrEmpty == false
        ? string.Join(" ", EmbeddedViewer.Result.Warnings)
        : null;

    /// <summary>Gets a value indicating whether the embedded preview is showing default-occupancy fallback.</summary>
    public bool HasPreviewWarning => !string.IsNullOrWhiteSpace(PreviewWarningText);

    /// <summary>Gets or sets the last add/duplicate/remove refusal.</summary>
    public string? EditError
    {
        get => editError;
        set
        {
            if (SetProperty(ref editError, value))
            {
                OnPropertyChanged(nameof(HasEditError));
            }
        }
    }

    /// <summary>Gets a value indicating whether an edit error is present.</summary>
    public bool HasEditError => !string.IsNullOrWhiteSpace(EditError);

    /// <summary>
    /// Refreshes the sequence and preview from a project snapshot.
    /// </summary>
    /// <param name="value">The current project.</param>
    public void Refresh(ProjectModel value)
    {
        ArgumentNullException.ThrowIfNull(value);
        project = value;
        Preview.RefreshProject(value);
        Sequence.Refresh(value, Preview.Report);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Preview.PreviewChanged -= OnPreviewChanged;
        Preview.Dispose();
        EmbeddedViewer.Dispose();
    }

    private void OpenIn3DViewer()
    {
        var id = selectedDopingId?.Invoke() ?? project.Dopings.FirstOrDefault()?.Id.Value;
        var path = id is { } value
            ? new ModelPath("viewer", value, ModelEditorDomains.Doping)
            : new ModelPath("viewer", project.Metadata.ProjectId);
        NavigationRequested?.Invoke(this, path);
    }

    private void OnPreviewChanged(object? sender, EventArgs args)
    {
        Sequence.Refresh(project, Preview.Report);
        RefreshEmbeddedPreview();
    }

    private void RefreshEmbeddedPreview()
    {
        if (Preview.Preview is not { } lattice)
        {
            EmbeddedViewer.LoadNow(null);
            OnPropertyChanged(nameof(PreviewSummaryText));
            OnPropertyChanged(nameof(PreviewWarningText));
            OnPropertyChanged(nameof(HasPreviewWarning));
            return;
        }

        var request = new ViewerModelRequest(
            project,
            null,
            new ViewerOccupancyRequest.PreviewLattice(lattice.Request, lattice.Dopings));
        var result = new ViewerModelService().Create(request);
        var source = new LatticePreviewSceneSource(
            project,
            result.Snapshot,
            result.Lattice,
            result.Diagnostics,
            result.UsesDefaultOccupancy,
            result.Warnings);
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowCell = true,
            ShowAtoms = true,
            ShowTransitions = false,
            ShowPairs = false,
            ShowClusters = false,
            Quality = 0,
            StyleOverrides = Mocassin.App.ViewModels.Viewer.Settings.ViewerStyleResolver.FromProject(project),
            Background = Mocassin.App.ViewModels.Viewer.Settings.ViewerStyleResolver.ResolveBackground(project.ViewSettings.Background),
        };
        EmbeddedViewer.LoadNow(new ViewerSceneRequest(source, presentation));
        OnPropertyChanged(nameof(PreviewSummaryText));
        OnPropertyChanged(nameof(PreviewWarningText));
        OnPropertyChanged(nameof(HasPreviewWarning));
    }
}
