// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.App.ViewModels.Shell;
using ProjectModel = Mocassin.Core.Project.Project;

using Mocassin.App.ViewModels.Editors.Lattice.Preview;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// The doping document's full-width auxiliary card: the read-only sequence plus the preview panel.
/// </summary>
internal sealed partial class DopingEditorAuxiliaryViewModel : ObservableObject, IDisposable
{
    private ProjectModel project;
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
    public DopingEditorAuxiliaryViewModel(
        ProjectModel project,
        ILatticePreviewSource previewSource,
        IProjectModelHasher modelHasher,
        TimeProvider timeProvider,
        IUiDispatcher dispatcher)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        Sequence = new DopingSequenceViewModel();
        Preview = new DopingPreviewViewModel(project, previewSource, modelHasher, timeProvider, dispatcher);
        Preview.PreviewChanged += OnPreviewChanged;
        Sequence.Refresh(project, Preview.Report);
    }

    /// <summary>Gets the sequence visual.</summary>
    public DopingSequenceViewModel Sequence { get; }

    /// <summary>Gets the preview panel.</summary>
    public DopingPreviewViewModel Preview { get; }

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
    }

    private void OnPreviewChanged(object? sender, EventArgs args) =>
        Sequence.Refresh(project, Preview.Report);
}
