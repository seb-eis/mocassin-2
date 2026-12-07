// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Units;
using Mocassin.Symmetry.Energy;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// The per-site unstable-environment detail: custom/inherited state, cutoff, filters, copy-from-another-site, and
/// the sampled unstable–stable pair count.
/// </summary>
internal sealed class UnstableEnvironmentDetailViewModel : ModelDetailViewModel
{
    private readonly ProjectSession session;
    private readonly IEnergyPreviewService previewService;
    private readonly EnergyGeometryValidator geometryValidator;
    private readonly CellSite site;
    private ProjectModel project;
    private UnstableEnvironment? loadedEnvironment;
    private string cutoffText = string.Empty;
    private string? cutoffError;
    private string? statusMessage;
    private ReferenceOption<CellSiteId>? copySource;
    private long sampledImages;
    private long sampledTables;
    private bool loading;

    /// <summary>
    /// Initializes an unstable-environment detail.
    /// </summary>
    /// <param name="row">The selected site row.</param>
    /// <param name="session">The project session.</param>
    /// <param name="previewService">The shared pair preview service.</param>
    /// <param name="geometryValidator">The shared geometry validator.</param>
    public UnstableEnvironmentDetailViewModel(
        UnstableSiteRowModel row,
        ProjectSession session,
        IEnergyPreviewService previewService,
        EnergyGeometryValidator geometryValidator)
        : base(row.Site.Id.Value)
    {
        ArgumentNullException.ThrowIfNull(row);
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.geometryValidator = geometryValidator ?? throw new ArgumentNullException(nameof(geometryValidator));
        site = row.Site;
        project = session.Project;
        Filters = new EnergyFilterTableViewModel(stableEnvironment: false, fixedSiteA: site.Id);
        Filters.Changed += OnFiltersChanged;
        AddFilterCommand = Filters.AddCommand;
        RemoveFilterCommand = Filters.RemoveCommand;
        DuplicateFilterCommand = Filters.DuplicateCommand;
        CustomizeCommand = new RelayCommand(Customize, () => CanEditForm && !IsCustom);
        InheritCommand = new RelayCommand(Inherit, () => CanEditForm && IsCustom);
        CopyCommand = new RelayCommand(CopyFrom, () => CanEditForm && CopySource is not null);
        LoadFrom(row);
    }

    /// <summary>Gets the filter table.</summary>
    public EnergyFilterTableViewModel Filters { get; }

    /// <summary>Gets the add-filter command.</summary>
    public IRelayCommand AddFilterCommand { get; }

    /// <summary>Gets the remove-filter command.</summary>
    public IRelayCommand RemoveFilterCommand { get; }

    /// <summary>Gets the duplicate-filter command.</summary>
    public IRelayCommand DuplicateFilterCommand { get; }

    /// <summary>Gets the customize command.</summary>
    public IRelayCommand CustomizeCommand { get; }

    /// <summary>Gets the inherit command.</summary>
    public IRelayCommand InheritCommand { get; }

    /// <summary>Gets the copy command.</summary>
    public IRelayCommand CopyCommand { get; }

    /// <summary>Gets the site name.</summary>
    public string SiteName => site.Name;

    /// <summary>Gets a value indicating whether the site has a custom environment.</summary>
    public bool IsCustom => loadedEnvironment is not null;

    /// <summary>Gets the custom/inherited mode text.</summary>
    public string ModeText => IsCustom ? "Custom" : "Inherited";

    /// <summary>Gets or sets the cutoff text.</summary>
    public string CutoffText
    {
        get => cutoffText;
        set
        {
            if (!SetProperty(ref cutoffText, value ?? string.Empty) || loading)
            {
                return;
            }

            ValidateCutoff();
            HasUncommittedChanges = true;
            NotifyCanApplyChanged();
        }
    }

    /// <summary>Gets the cutoff error.</summary>
    public string? CutoffError
    {
        get => cutoffError;
        private set
        {
            if (SetProperty(ref cutoffError, value))
            {
                OnPropertyChanged(nameof(HasCutoffError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the cutoff has an error.</summary>
    public bool HasCutoffError => !string.IsNullOrWhiteSpace(CutoffError);

    /// <summary>Gets or sets the copy source.</summary>
    public ReferenceOption<CellSiteId>? CopySource
    {
        get => copySource;
        set
        {
            if (SetProperty(ref copySource, value))
            {
                CopyCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the copy-source options.</summary>
    public ObservableCollection<ReferenceOption<CellSiteId>> CopySources { get; } = [];

    /// <summary>Gets the sampled image count.</summary>
    public long SampledImages
    {
        get => sampledImages;
        private set
        {
            if (SetProperty(ref sampledImages, value))
            {
                OnPropertyChanged(nameof(SampledText));
            }
        }
    }

    /// <summary>Gets the sampled unique-table count.</summary>
    public long SampledTables
    {
        get => sampledTables;
        private set
        {
            if (SetProperty(ref sampledTables, value))
            {
                OnPropertyChanged(nameof(SampledText));
            }
        }
    }

    /// <summary>Gets the sampled-pair summary text.</summary>
    public string SampledText => IsCustom
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"{SampledImages} image(s), {SampledTables} unique pair table(s) for the effective unstable environment.")
        : "Inherited: samples unstable–stable pairs with the stable cutoff and no filters.";

    /// <summary>Gets a status message.</summary>
    public string? StatusMessage
    {
        get => statusMessage;
        private set
        {
            if (SetProperty(ref statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    /// <summary>Gets a value indicating whether a status message is present.</summary>
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    /// <summary>Gets a value indicating whether the form is editable.</summary>
    public bool CanEditForm => Coordinator?.CanEdit == true && !IsRemoved;

    /// <inheritdoc />
    public override bool CanApply =>
        base.CanApply && IsCustom && !HasCutoffError && Filters.IsFormValid;

    /// <inheritdoc />
    protected override string Description => "Update unstable environment";

    /// <summary>
    /// Refreshes the form from the current project snapshot.
    /// </summary>
    /// <param name="projectSnapshot">The current project.</param>
    /// <param name="markConflict">Whether a value change should mark the form conflicted.</param>
    public void RefreshFromProject(ProjectModel projectSnapshot, bool markConflict = true)
    {
        project = projectSnapshot;
        RefreshSiteOptions();
        var current = project.FindEnvironment(site.Id);
        if (!HasUncommittedChanges)
        {
            LoadFrom(new UnstableSiteRowModel(site, current));
        }
        else if (markConflict && current != loadedEnvironment)
        {
            MarkConflict();
        }

        RefreshSampledPairs();
    }

    /// <summary>
    /// Selects the filter row for a diagnostic centre site.
    /// </summary>
    /// <param name="siteAId">The centre-site id.</param>
    /// <returns><see langword="true"/> when a row was selected.</returns>
    public bool SelectFilterByCentre(Guid siteAId) => Filters.SelectBySiteA(siteAId);

    /// <inheritdoc />
    protected override ProjectEditResult ApplyCore(ProjectEditor editor, ProjectModel projectSnapshot)
    {
        if (!CanApply || !NumericExpression.TryParse(CutoffText, out var cutoff, out _))
        {
            return NoOp(projectSnapshot);
        }

        var environment = new UnstableEnvironment(
            site.Id,
            new LengthAngstrom(cutoff),
            Filters.BuildFilters(cutoff, includeDisabled: false));
        var candidate = projectSnapshot with
        {
            Model = projectSnapshot.Model with
            {
                UnstableEnvironments = Replace(projectSnapshot.Model.UnstableEnvironments, environment),
            },
        };
        var diagnostics = geometryValidator.Validate(candidate.Model);
        if (diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return new ProjectEditResult(projectSnapshot, null, diagnostics);
        }

        return editor.UpdateUnstableEnvironment(projectSnapshot, environment);
    }

    /// <inheritdoc />
    protected override void RevertCore()
    {
        if (Coordinator is null)
        {
            return;
        }

        project = Coordinator.Document.Project;
        LoadFrom(new UnstableSiteRowModel(site, project.FindEnvironment(site.Id)));
        HasUncommittedChanges = false;
        NotifyCanApplyChanged();
    }

    /// <inheritdoc />
    protected override void RefreshOptionsCore(ProjectModel projectSnapshot) =>
        RefreshFromProject(projectSnapshot);

    /// <inheritdoc />
    protected override void OnAttached()
    {
        OnPropertyChanged(nameof(CanEditForm));
        Filters.CanMutate = CanEditForm;
        Filters.RefreshCommands();
        NotifyCanApplyChanged();
        RefreshSampledPairs();
    }

    /// <inheritdoc />
    protected override void OnCanApplyChanged()
    {
        Filters.CanMutate = CanEditForm;
        Filters.RefreshCommands();
        CustomizeCommand.NotifyCanExecuteChanged();
        InheritCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
    }

    private void LoadFrom(UnstableSiteRowModel row)
    {
        loading = true;
        try
        {
            loadedEnvironment = row.Environment;
            cutoffText = (row.Environment?.Cutoff.Value
                ?? (project.Model.StableEnvironment ?? StableEnvironment.Default).Cutoff.Value)
                .ToString("0.######", CultureInfo.InvariantCulture);
            CutoffError = null;
            StatusMessage = null;
            RefreshSiteOptions();
            Filters.Load(row.Environment?.Filters ?? []);
            HasUncommittedChanges = false;
            OnPropertyChanged(nameof(CutoffText));
            OnPropertyChanged(nameof(IsCustom));
            OnPropertyChanged(nameof(ModeText));
            OnPropertyChanged(nameof(SampledText));
            OnPropertyChanged(nameof(CanEditForm));
            NotifyCanApplyChanged();
        }
        finally
        {
            loading = false;
        }

        RefreshSampledPairs();
    }

    private void RefreshSiteOptions()
    {
        Filters.SetProject(project);
        var selected = CopySource?.Value;
        CopySources.Clear();
        if (!project.Model.UnstableEnvironments.IsDefault)
        {
            foreach (var environment in project.Model.UnstableEnvironments)
            {
                if (environment.SiteId == site.Id)
                {
                    continue;
                }

                CopySources.Add(new ReferenceOption<CellSiteId>(
                    environment.SiteId,
                    project.Structure.Sites.FirstOrDefault(candidate => candidate.Id == environment.SiteId)?.Name
                        ?? environment.SiteId.Value.ToString("D", CultureInfo.InvariantCulture)));
            }
        }

        CopySource = selected is { } id
            ? CopySources.FirstOrDefault(option => option.Value == id)
            : CopySources.FirstOrDefault();
        CopyCommand.NotifyCanExecuteChanged();
    }

    private void ValidateCutoff()
    {
        if (!NumericExpression.TryParse(CutoffText, out var cutoff, out var error))
        {
            CutoffError = error;
            return;
        }

        if (cutoff <= 0d)
        {
            CutoffError = "Cutoff must be positive.";
            return;
        }

        CutoffError = null;
        Filters.Validate(cutoff);
    }

    private void OnFiltersChanged(object? sender, EventArgs args)
    {
        if (loading)
        {
            return;
        }

        HasUncommittedChanges = true;
        if (NumericExpression.TryParse(CutoffText, out var cutoff, out _))
        {
            Filters.Validate(cutoff);
        }

        NotifyCanApplyChanged();
    }

    private void Customize()
    {
        if (!CanEditForm || IsCustom)
        {
            return;
        }

        var stableCutoff = (project.Model.StableEnvironment ?? StableEnvironment.Default).Cutoff;
        var result = CommitOperation(
            "Add unstable environment",
            (editor, projectSnapshot) => editor.AddUnstableEnvironment(
                projectSnapshot,
                new UnstableEnvironment(site.Id, stableCutoff, [])));
        if (result.Outcome == EditApplyOutcome.Applied)
        {
            StatusMessage = "Custom environment created at the stable cutoff.";
        }
    }

    private void Inherit()
    {
        if (!CanEditForm || !IsCustom)
        {
            return;
        }

        var result = CommitOperation(
            "Remove unstable environment",
            (editor, projectSnapshot) => editor.RemoveUnstableEnvironment(projectSnapshot, site.Id));
        if (result.Outcome == EditApplyOutcome.Applied)
        {
            StatusMessage = "The site now inherits the stable cutoff.";
        }
    }

    private void CopyFrom()
    {
        if (!CanEditForm || CopySource is not { } source)
        {
            return;
        }

        var sourceEnvironment = project.FindEnvironment(source.Value);
        if (sourceEnvironment is null)
        {
            StatusMessage = "The selected source environment no longer exists.";
            return;
        }

        if (!IsCustom)
        {
            var result = CommitOperation(
                "Copy unstable environment",
                (editor, projectSnapshot) => editor.AddUnstableEnvironment(
                    projectSnapshot,
                    sourceEnvironment with { SiteId = site.Id }));
            if (result.Outcome != EditApplyOutcome.Applied)
            {
                return;
            }

            project = Coordinator!.Document.Project;
        }

        loading = true;
        try
        {
            loadedEnvironment = project.FindEnvironment(site.Id) ?? sourceEnvironment with { SiteId = site.Id };
            cutoffText = sourceEnvironment.Cutoff.Value.ToString("0.######", CultureInfo.InvariantCulture);
            Filters.Load(sourceEnvironment.Filters);
            CutoffError = null;
            HasUncommittedChanges = true;
            OnPropertyChanged(nameof(CutoffText));
            OnPropertyChanged(nameof(IsCustom));
            OnPropertyChanged(nameof(ModeText));
            OnPropertyChanged(nameof(SampledText));
            NotifyCanApplyChanged();
        }
        finally
        {
            loading = false;
        }

        RefreshSampledPairs();
        StatusMessage = $"Copied the environment from {CopySource.DisplayName}.";
    }

    private void RefreshSampledPairs()
    {
        var environment = loadedEnvironment;
        if (environment is null)
        {
            SampledImages = 0;
            SampledTables = 0;
            return;
        }

        var pairs = previewService.TryCreatePairPreview(project.Model, 1, 1, 1, out _);
        if (pairs is null)
        {
            SampledImages = 0;
            SampledTables = 0;
            return;
        }

        var own = pairs.Value
            .Where(pair => pair.SiteAId == site.Id && IsStable(pair.SiteBId))
            .ToArray();
        SampledImages = own.Sum(
            static pair => (long)Math.Max(1, pair.EquivalentImages.IsDefault ? 0 : pair.EquivalentImages.Length));
        SampledTables = own.Select(static pair => pair.EnergyId).Distinct(StringComparer.Ordinal).LongCount();
        OnPropertyChanged(nameof(SampledText));
    }

    private bool IsStable(CellSiteId siteId) =>
        !project.Structure.Sites.IsDefault
        && project.Structure.Sites.Any(site => site.Id == siteId && site.Stability == SiteStability.Stable);

    private static ImmutableArray<UnstableEnvironment> Replace(
        ImmutableArray<UnstableEnvironment> environments,
        UnstableEnvironment replacement)
    {
        if (environments.IsDefault)
        {
            return [replacement];
        }

        var builder = ImmutableArray.CreateBuilder<UnstableEnvironment>(environments.Length);
        var replaced = false;
        foreach (var environment in environments)
        {
            if (environment.SiteId == replacement.SiteId)
            {
                builder.Add(replacement);
                replaced = true;
            }
            else
            {
                builder.Add(environment);
            }
        }

        if (!replaced)
        {
            builder.Add(replacement);
        }

        return builder.ToImmutable();
    }

    private static ProjectEditResult NoOp(ProjectModel project) => new(project, null, []);
}
