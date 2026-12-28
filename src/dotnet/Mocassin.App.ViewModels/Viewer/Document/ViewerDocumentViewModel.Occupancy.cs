// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.Input;
using Mocassin.Core.Ids;
using Mocassin.Packages.Visualization;

namespace Mocassin.App.ViewModels.Viewer.Document;

/// <summary>
/// One selectable job template for the full-viewer occupancy selector.
/// </summary>
/// <param name="Id">The template identifier.</param>
/// <param name="Name">The display name.</param>
internal sealed record ViewerOccupancyTemplateOption(Guid Id, string Name);

/// <summary>
/// Occupancy selection, validation, and apply behavior for the project-scoped viewer document.
/// </summary>
internal sealed partial class ViewerDocumentViewModel
{
    /// <summary>The default building-block occupancy mode label.</summary>
    public const string DefaultOccupancyMode = "Default building block";

    /// <summary>The selected job-lattice occupancy mode label.</summary>
    public const string JobLatticeOccupancyMode = "Selected job lattice";

    private string selectedOccupancyMode = DefaultOccupancyMode;
    private ViewerOccupancyTemplateOption? selectedOccupancyTemplate;
    private int occupancyCollectionIndex;
    private int occupancyConfigIndex;
    private int occupancyJobIndex;
    private ViewerOccupancyRequest occupancyRequest = new ViewerOccupancyRequest.Default();
    private string? occupancyError;

    /// <summary>Gets the available occupancy mode labels.</summary>
    public IReadOnlyList<string> OccupancyModes { get; } = [DefaultOccupancyMode, JobLatticeOccupancyMode];

    /// <summary>Gets or sets the selected occupancy mode.</summary>
    public string SelectedOccupancyMode
    {
        get => selectedOccupancyMode;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? DefaultOccupancyMode : value.Trim();
            if (SetProperty(ref selectedOccupancyMode, next))
            {
                if (string.Equals(next, JobLatticeOccupancyMode, StringComparison.Ordinal) &&
                    selectedOccupancyTemplate is null)
                {
                    selectedOccupancyTemplate = OccupancyTemplates.Count > 0 ? OccupancyTemplates[0] : null;
                    OnPropertyChanged(nameof(SelectedOccupancyTemplate));
                }

                OccupancyError = null;
                OnPropertyChanged(nameof(OccupancySummary));
                OnPropertyChanged(nameof(IsJobOccupancySelected));
            }
        }
    }

    /// <summary>Gets a value indicating whether the job-lattice occupancy controls are active.</summary>
    public bool IsJobOccupancySelected =>
        string.Equals(selectedOccupancyMode, JobLatticeOccupancyMode, StringComparison.Ordinal);

    /// <summary>Gets the project's job-template choices in authored order.</summary>
    public IReadOnlyList<ViewerOccupancyTemplateOption> OccupancyTemplates =>
        entry.Project.JobTemplates
            .Where(static template => template is not null)
            .Select(static template => new ViewerOccupancyTemplateOption(template.Id.Value, template.Name))
            .ToArray();

    /// <summary>Gets or sets the selected job template for job-lattice occupancy.</summary>
    public ViewerOccupancyTemplateOption? SelectedOccupancyTemplate
    {
        get => selectedOccupancyTemplate;
        set
        {
            if (SetProperty(ref selectedOccupancyTemplate, value))
            {
                OccupancyError = null;
                OnPropertyChanged(nameof(OccupancySummary));
            }
        }
    }

    /// <summary>Gets or sets the zero-based selected job collection index.</summary>
    public int OccupancyCollectionIndex
    {
        get => occupancyCollectionIndex;
        set => SetProperty(ref occupancyCollectionIndex, Math.Max(0, value));
    }

    /// <summary>Gets or sets the zero-based selected job configuration index.</summary>
    public int OccupancyConfigIndex
    {
        get => occupancyConfigIndex;
        set => SetProperty(ref occupancyConfigIndex, Math.Max(0, value));
    }

    /// <summary>Gets or sets the zero-based selected job index within the configuration.</summary>
    public int OccupancyJobIndex
    {
        get => occupancyJobIndex;
        set => SetProperty(ref occupancyJobIndex, Math.Max(0, value));
    }

    /// <summary>Gets the current occupancy summary used by the inspector and accessible text.</summary>
    public string OccupancySummary => occupancyRequest switch
    {
        ViewerOccupancyRequest.JobLattice job => string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"Job lattice '{SelectedTemplateName(job.JobTemplateId.Value)}' collection {job.CollectionIndex}, configuration {job.ConfigIndex}, job {job.JobIndex}"),
        _ => DefaultOccupancyMode,
    };

    /// <summary>Gets the last occupancy selector validation message.</summary>
    public string? OccupancyError
    {
        get => occupancyError;
        private set
        {
            if (SetProperty(ref occupancyError, value))
            {
                OnPropertyChanged(nameof(HasOccupancyError));
            }
        }
    }

    /// <summary>Gets a value indicating whether an occupancy validation message is present.</summary>
    public bool HasOccupancyError => !string.IsNullOrWhiteSpace(OccupancyError);

    /// <summary>Gets the command that applies the selected occupancy to the scene request.</summary>
    public IAsyncRelayCommand ApplyOccupancyCommand { get; private set; } = null!;

    /// <summary>Gets the current occupancy request selected in the full viewer.</summary>
    public ViewerOccupancyRequest CurrentOccupancy => occupancyRequest;

    private void InitializeOccupancy()
    {
        ApplyOccupancyCommand = new AsyncRelayCommand(ApplyOccupancyAsync);
        selectedOccupancyTemplate = OccupancyTemplates.Count > 0 ? OccupancyTemplates[0] : null;
    }

    private async Task ApplyOccupancyAsync()
    {
        if (string.Equals(selectedOccupancyMode, JobLatticeOccupancyMode, StringComparison.Ordinal))
        {
            if (selectedOccupancyTemplate is not { } template)
            {
                OccupancyError = "Select a job template before requesting job-lattice occupancy.";
                return;
            }

            if (OccupancyCollectionIndex < 0 || OccupancyConfigIndex < 0 || OccupancyJobIndex < 0)
            {
                OccupancyError = "Job collection, configuration, and job indices must be non-negative.";
                return;
            }

            if (!HasJobTemplate(template.Id))
            {
                OccupancyError = "The selected job template no longer exists; choose another template or default occupancy.";
                return;
            }

            occupancyRequest = new ViewerOccupancyRequest.JobLattice(
                new JobTemplateId(template.Id),
                OccupancyCollectionIndex,
                OccupancyConfigIndex,
                OccupancyJobIndex);
        }
        else
        {
            occupancyRequest = new ViewerOccupancyRequest.Default();
        }

        OccupancyError = null;
        OnPropertyChanged(nameof(OccupancySummary));
        OnPropertyChanged(nameof(CurrentOccupancy));
        if (initialized && !disposed)
        {
            await RefreshFromProjectAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    private bool HasJobTemplate(Guid templateId)
    {
        for (var index = 0; index < entry.Project.JobTemplates.Length; index++)
        {
            var candidate = entry.Project.JobTemplates[index];
            if (candidate is not null && candidate.Id.Value == templateId)
            {
                return true;
            }
        }

        return false;
    }

    private string SelectedTemplateName(Guid templateId)
    {
        for (var index = 0; index < entry.Project.JobTemplates.Length; index++)
        {
            var candidate = entry.Project.JobTemplates[index];
            if (candidate is not null && candidate.Id.Value == templateId)
            {
                return candidate.Name;
            }
        }

        return templateId.ToString("D", System.Globalization.CultureInfo.InvariantCulture);
    }
}
