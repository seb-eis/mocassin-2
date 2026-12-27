// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Structure;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal sealed class JobTemplateCollectionDetailViewModel : ModelDetailViewModel
{
    public const string DuplicateSeedHelpText =
        "Copy the inherited effective seed text into this collection as an explicit seed; this does not generate a random seed.";

    private readonly JobTemplateEditorViewModel editor;
    private readonly JobCollectionId collectionId;
    private string editName = string.Empty;
    private string committedName = string.Empty;
    private JobTemplateSimulationOption? selectedSimulation;
    private string jobCountText = string.Empty;
    private string rngSeed = string.Empty;
    private bool loading;
    private JobTemplateSiteOption? selectedOptimizerSite;
    private JobTemplateParticleOption? selectedOptimizerParticle;
    private JobTemplateOptimizerRowViewModel? selectedOptimizer;
    private string dualDofText = "—";
    private bool clearIncompatibleConfigOverridesStaged;
    private string localError = string.Empty;

    public JobTemplateCollectionDetailViewModel(
        JobTemplateEditorViewModel editor,
        JobCollectionId collectionId)
        : base(collectionId.Value)
    {
        this.editor = editor ?? throw new ArgumentNullException(nameof(editor));
        this.collectionId = collectionId;
        Settings = new JobTemplateSettingsFormViewModel();
        Settings.Changed += OnSettingsChanged;
        AddOptimizerCommand = new RelayCommand(
            AddOptimizer,
            () => CanEditForm && SelectedSimulation?.Kind != SimulationKind.Mmc &&
                SelectedOptimizerSite is not null && SelectedOptimizerParticle is not null);
        RemoveOptimizerCommand = new RelayCommand(RemoveOptimizer, () => CanEditForm && SelectedOptimizer is not null);
        ClearIncompatibleFieldsCommand = new RelayCommand(ClearIncompatibleBaseFields, () => CanEditForm && Settings.HasIncompatibleFields);
        ClearIncompatibleConfigOverridesCommand = new RelayCommand(
            StageClearIncompatibleConfigOverrides,
            () => CanEditForm && IncompatibleConfigs.Count > 0);
        DuplicateSeedCommand = new RelayCommand(DuplicateSeed, () => CanEditForm && string.IsNullOrEmpty(RngSeed));
        ApplyActionCommand = new RelayCommand(ApplyAction, () => CanApply && CanEditForm);
        RevertActionCommand = new RelayCommand(() => Revert(), () => CanRevert && CanEditForm);
        ReloadFromCurrent();
    }

    public JobTemplateEditorViewModel Editor => editor;
    public JobTemplateSettingsFormViewModel Settings { get; }
    public ObservableCollection<JobTemplateOptimizerRowViewModel> Optimizers { get; } = [];
    public ObservableCollection<JobTemplateSimulationOption> SimulationOptions { get; } = [];
    public ObservableCollection<JobTemplateSiteOption> SiteOptions { get; } = [];
    public ObservableCollection<JobTemplateParticleOption> ParticleOptions { get; } = [];
    public ObservableCollection<string> IncompatibleConfigs { get; } = [];
    public ObservableCollection<JobTemplateIncompatibleConfigRow> IncompatibleConfigRows { get; } = [];
    public IRelayCommand<JobConfigId> OpenConfigCommand => editor.OpenConfigFromCollectionCommand;
    public IRelayCommand AddOptimizerCommand { get; }
    public IRelayCommand RemoveOptimizerCommand { get; }
    public IRelayCommand ClearIncompatibleFieldsCommand { get; }
    public IRelayCommand ClearIncompatibleConfigOverridesCommand { get; }
    public IRelayCommand DuplicateSeedCommand { get; }
    public IRelayCommand ApplyActionCommand { get; }
    public IRelayCommand RevertActionCommand { get; }
    public bool IsRecoveryMode => editor.IsRecoveryMode;
    public bool CanEditForm => editor.CanEditJobTemplates;
    public override bool IsNewDetail => false;
    public override bool CanApply => base.CanApply && CanEditForm && SelectedSimulation is not null && !Settings.HasIncompatibleFields && !HasIncompatibleConfigs;
    public string CollectionIdText => ObjectId.ToString("D", CultureInfo.InvariantCulture);
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound view-model help property.")]
    public string DuplicateSeedHelp => DuplicateSeedHelpText;
    public string LocalError { get => localError; private set { if (SetProperty(ref localError, value)) { OnPropertyChanged(nameof(HasLocalError)); } } }
    public bool HasLocalError => !string.IsNullOrWhiteSpace(LocalError);
    public string EditNameText { get => editName; set { if (SetProperty(ref editName, value ?? string.Empty)) { MarkChanged(); } } }
    public string CommittedName => committedName;
    public string JobCountText { get => jobCountText; set { if (SetProperty(ref jobCountText, value ?? string.Empty)) { MarkChanged(); } } }
    public string RngSeed { get => rngSeed; set { if (SetProperty(ref rngSeed, value ?? string.Empty)) { MarkChanged(); DuplicateSeedCommand.NotifyCanExecuteChanged(); } } }
    public string DualDofText => dualDofText;
    public bool IsMmcCollection => SelectedSimulation?.Kind == SimulationKind.Mmc;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound view-model help property.")]
    public string MmcOptimizerNote => "MMC ignores selection optimizers; loaded rows remain visible and removable.";
    public bool HasIncompatibleConfigs => IncompatibleConfigs.Count > 0;
    public bool HasIncompatibleConfigOverridesStaged => clearIncompatibleConfigOverridesStaged;
    public string IncompatibleConfigsText => IncompatibleConfigs.Count == 0
        ? string.Empty
        : $"The selected simulation kind conflicts with overrides in: {string.Join(", ", IncompatibleConfigs)} (JOB015). Open the config or clear the incompatible config overrides explicitly before Apply.";
    public string SeedSourceText => editor.Source.ResolveSettingsHints(
        editor.ProjectSnapshot,
        CurrentCollection ?? new JobCollection(collectionId, string.Empty, SimulationId.New()),
        null).SeedSource;
    public string EffectiveSummaryText
    {
        get
        {
            var template = Editor.FindCurrentTemplateForCollection(collectionId);
            if (template is null)
            {
                return "—";
            }

            var summary = editor.Source.Describe(editor.ProjectSnapshot, template);
            var collection = summary.Collections.FirstOrDefault(c => c.Id == collectionId);
            return collection is null
                ? "—"
                : $"{collection.Configs.Length} configuration(s), {((long)(collection.EffectiveJobCount ?? 0) * collection.Configs.Length).ToString(CultureInfo.InvariantCulture)} job(s)";
        }
    }

    public JobTemplateSimulationOption? SelectedSimulation
    {
        get => selectedSimulation;
        set
        {
            if (SetProperty(ref selectedSimulation, value))
            {
                MarkChanged();
                RefreshForKind();
                OnPropertyChanged(nameof(CanApply));
                ApplyActionCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public JobTemplateSiteOption? SelectedOptimizerSite
    {
        get => selectedOptimizerSite;
        set
        {
            if (SetProperty(ref selectedOptimizerSite, value))
            {
                RebuildParticleOptions();
                SelectedOptimizerParticle = null;
                AddOptimizerCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public JobTemplateParticleOption? SelectedOptimizerParticle
    {
        get => selectedOptimizerParticle;
        set
        {
            if (SetProperty(ref selectedOptimizerParticle, value))
            {
                AddOptimizerCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public JobTemplateOptimizerRowViewModel? SelectedOptimizer
    {
        get => selectedOptimizer;
        set
        {
            if (SetProperty(ref selectedOptimizer, value))
            {
                RemoveOptimizerCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public JobCollection? CurrentCollection => editor.FindCurrentTemplateForCollection(collectionId) is { } template
        ? JobTemplateEditBuilder.FindCollection(template, collectionId)
        : null;

    public void ReloadFromCurrent()
    {
        loading = true;
        try
        {
            var collection = CurrentCollection;
            if (collection is null)
            {
                MarkRemoved();
                return;
            }

            committedName = collection.Name;
            editName = collection.Name;
            jobCountText = collection.JobCountPerConfig?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            rngSeed = collection.RngSeed ?? string.Empty;
            clearIncompatibleConfigOverridesStaged = false;
            SimulationOptions.Clear();
            if (!editor.ProjectSnapshot.Model.Simulations.IsDefault)
            {
                foreach (var simulation in editor.ProjectSnapshot.Model.Simulations
                             .Where(static s => s is not null)
                             .OrderBy(static s => s.Name, StringComparer.OrdinalIgnoreCase))
                {
                    SimulationOptions.Add(new JobTemplateSimulationOption(simulation.Id, simulation.Name, simulation.Kind));
                }
            }

            selectedSimulation = SimulationOptions.FirstOrDefault(option => option.Id == collection.SimulationId);
            Settings.CanEdit = CanEditForm;
            Settings.ClearExtensionsCommand.NotifyCanExecuteChanged();
            SiteOptions.Clear();
            if (!editor.ProjectSnapshot.Structure.Sites.IsDefault)
            {
                foreach (var site in editor.ProjectSnapshot.Structure.Sites
                             .Where(static s => s is not null && s.Stability == SiteStability.Stable)
                             .OrderBy(static s => s.Name, StringComparer.OrdinalIgnoreCase))
                {
                    SiteOptions.Add(new JobTemplateSiteOption(site.Id, site.Name, site.ParticleSetId.Value.ToString("D")));
                }
            }

            Optimizers.Clear();
            if (collection.Optimizers is { IsDefault: false } optimizers)
            {
                foreach (var optimizer in optimizers.Where(static o => o is not null))
                {
                    Optimizers.Add(new JobTemplateOptimizerRowViewModel(
                        optimizer,
                        editor.FindSiteName(optimizer.SiteId),
                        editor.FindParticleName(optimizer.ParticleId)));
                }
            }

            var selectedSimulationModel = selectedSimulation is null ? null : editor.FindSimulation(selectedSimulation.Id);
            var inheritedLayer = selectedSimulationModel is null
                ? null
                : editor.Source.ResolveSettingsHints(
                    editor.ProjectSnapshot,
                    collection with { SimulationId = selectedSimulationModel.Id },
                    null).Effective;
            Settings.Load(collection.BaseSettings, selectedSimulationModel?.Kind, inheritedLayer, "baseSettings");
            RefreshIncompatibleConfigs();
            RefreshOptimizerEffects();
            OnAllPropertiesChanged();
            HasUncommittedChanges = false;
            SelectedOptimizer = null;
            SelectedOptimizerSite = null;
            OnPropertyChanged(nameof(IsMmcCollection));
            OnPropertyChanged(nameof(MmcOptimizerNote));
            AddOptimizerCommand.NotifyCanExecuteChanged();
        }
        finally
        {
            loading = false;
        }
    }

    public void RefreshOptimizerEffects()
    {
        dualDofText = "—";
        var preview = editor.ExpansionPreview.Preview;
        if (preview is null)
        {
            return;
        }

        var collection = preview.Build.Collections.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, collectionId.Value.ToString("D"), StringComparison.Ordinal));
        if (collection is null)
        {
            return;
        }

        dualDofText = collection.UseDualDofCorrection ? "Dual-DOF correction active" : "Dual-DOF correction cleared";
        foreach (var row in Optimizers)
        {
            var effect = collection.Optimizers.FirstOrDefault(optimizer =>
                string.Equals(optimizer.SiteId, row.SiteId.Value.ToString("D"), StringComparison.Ordinal) &&
                string.Equals(optimizer.ParticleId, row.ParticleId.Value.ToString("D"), StringComparison.Ordinal));
            row.RemovedStartOptionsText = effect is null
                ? "Apply to refresh"
                : $"{effect.RemovedStartOptions?.ToString(CultureInfo.InvariantCulture) ?? "—"} removed ({effect.TargetCount} target(s))";
        }
    }

    protected override ProjectEditResult ApplyCore(ProjectEditor projectEditor, ProjectModel projectSnapshot)
    {
        if (!TryBuildCandidate(out var candidate, out var error))
        {
            return new ProjectEditResult(projectSnapshot, null, []);
        }

        return projectEditor.UpdateJobTemplate(projectSnapshot, candidate!);
    }

    protected override void RefreshOptionsCore(ProjectModel project)
    {
        if (!HasUncommittedChanges)
        {
            ReloadFromCurrent();
        }
        else
        {
            RefreshOptimizerEffects();
        }
    }

    protected override void OnCommitted(EditApplyResult result)
    {
        if (result.Outcome == EditApplyOutcome.Applied)
        {
            ReloadFromCurrent();
            editor.AfterCommitted(result);
        }
    }

    protected override void RevertCore() => ReloadFromCurrent();

    private void ApplyAction()
    {
        if (!CanEditForm)
        {
            return;
        }

        if (!TryBuildCandidate(out var candidate, out var error))
        {
            LocalError = error ?? "The collection could not be updated.";
            return;
        }

        LocalError = string.Empty;
        if (editor.IsRecoveryMode)
        {
            editor.StageTemplateUpdate(candidate!);
            return;
        }

        Commit();
    }

    private bool TryBuildCandidate(out JobTemplate? candidate, out string? error)
    {
        candidate = null;
        error = null;
        var template = editor.FindCurrentTemplateForCollection(collectionId);
        var collection = CurrentCollection;
        if (template is null || collection is null)
        {
            error = "The collection no longer exists.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(EditNameText))
        {
            error = "JOB007: Collection name must not be empty.";
            return false;
        }

        if (JobTemplateEditBuilder.Collections(template)
            .Any(candidate => candidate is not null && candidate.Id != collectionId &&
                string.Equals(candidate.Name, EditNameText, StringComparison.OrdinalIgnoreCase)))
        {
            error = $"JOB007: Collection name '{EditNameText}' is used more than once in the template.";
            return false;
        }

        if (SelectedSimulation is null)
        {
            error = "JOB002: Select an existing simulation.";
            return false;
        }

        if (Settings.HasIncompatibleFields)
        {
            error = "JOB015: " + Settings.IncompatibleFieldsSummary + " Clear the incompatible base settings before Apply.";
            return false;
        }

        if (!Settings.TryBuild(out var baseSettings, out var settingsError))
        {
            error = settingsError;
            return false;
        }

        int? jobCount = null;
        if (!string.IsNullOrWhiteSpace(JobCountText))
        {
            if (!NumericExpression.TryParse(JobCountText, out var parsed, out var parseError))
            {
                error = $"Job count: {parseError}";
                return false;
            }

            if (parsed != Math.Truncate(parsed) || parsed is < 1 or > 1000)
            {
                error = "JOB008: Job count per configuration must be within 1..1000.";
                return false;
            }

            jobCount = (int)parsed;
        }

        if (IncompatibleConfigs.Count > 0 && !clearIncompatibleConfigOverridesStaged)
        {
            error = "JOB015: " + IncompatibleConfigsText;
            return false;
        }

        var kind = SelectedSimulation.Kind;
        var configs = JobTemplateEditBuilder.Configs(collection);
        ImmutableArray<JobConfig> updatedConfigs;
        if (clearIncompatibleConfigOverridesStaged)
        {
            updatedConfigs = [.. configs.Select(config =>
                config is null ? config! : config with
                {
                    Overrides = JobTemplateSettingsFormViewModel.ClearKindIncompatible(config.Overrides, kind),
                })];
        }
        else
        {
            updatedConfigs = configs;
        }

        var updated = collection with
        {
            Name = EditNameText,
            SimulationId = SelectedSimulation.Id,
            BaseSettings = baseSettings,
            JobCountPerConfig = jobCount,
            RngSeed = string.IsNullOrEmpty(RngSeed) ? null : RngSeed,
            Optimizers = [.. Optimizers.Select(static row => row.Optimizer)],
            Configs = updatedConfigs,
        };
        candidate = JobTemplateEditBuilder.ReplaceCollection(template, updated);
        if (candidate is null)
        {
            error = "The collection could not be updated.";
            return false;
        }

        return true;
    }

    private void AddOptimizer()
    {
        if (SelectedSimulation?.Kind == SimulationKind.Mmc)
        {
            LocalError = MmcOptimizerNote;
            return;
        }

        if (SelectedOptimizerSite is not { } site || SelectedOptimizerParticle is not { } particle)
        {
            return;
        }

        var optimizer = new SelectionOptimizer(site.Id, particle.Id);
        if (Optimizers.Any(row => row.SiteId == optimizer.SiteId && row.ParticleId == optimizer.ParticleId))
        {
            LocalError = "JOB017: This (site, particle) optimizer is already present.";
            return;
        }

        LocalError = string.Empty;
        Optimizers.Add(new JobTemplateOptimizerRowViewModel(optimizer, site.Name, particle.Name));
        MarkChanged();
    }

    private void RemoveOptimizer()
    {
        if (SelectedOptimizer is not { } row)
        {
            return;
        }

        Optimizers.Remove(row);
        SelectedOptimizer = null;
        MarkChanged();
    }

    private void ClearIncompatibleBaseFields()
    {
        Settings.ClearIncompatibleFields();
        ClearIncompatibleFieldsCommand.NotifyCanExecuteChanged();
        MarkChanged();
        OnPropertyChanged(nameof(CanApply));
        ApplyActionCommand.NotifyCanExecuteChanged();
    }

    private void StageClearIncompatibleConfigOverrides()
    {
        if (SelectedSimulation is null || IncompatibleConfigs.Count == 0)
        {
            return;
        }

        clearIncompatibleConfigOverridesStaged = true;
        MarkChanged();
        RefreshIncompatibleConfigs();
        OnPropertyChanged(nameof(CanApply));
        ApplyActionCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IncompatibleConfigsText));
    }

    private void DuplicateSeed()
    {
        if (SelectedSimulation is null)
        {
            return;
        }

        var collection = CurrentCollection;
        var simulation = editor.FindSimulation(SelectedSimulation.Id);
        var seedText = !string.IsNullOrEmpty(collection?.RngSeed)
            ? collection.RngSeed
            : simulation?.RngSeed;
        if (string.IsNullOrEmpty(seedText))
        {
            seedText = editor.ProjectSnapshot.Metadata.MasterSeed;
        }

        RngSeed = seedText ?? string.Empty;
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (loading)
        {
            return;
        }

        MarkChanged();
        OnPropertyChanged(nameof(CanApply));
        ApplyActionCommand.NotifyCanExecuteChanged();
        ClearIncompatibleFieldsCommand.NotifyCanExecuteChanged();
        Settings.ClearExtensionsCommand.NotifyCanExecuteChanged();
    }

    private void RefreshForKind()
    {
        if (loading || SelectedSimulation is null)
        {
            return;
        }

        var simulation = editor.FindSimulation(SelectedSimulation.Id);
        var collection = CurrentCollection;
        var inherited = collection is null || simulation is null
            ? null
            : editor.Source.ResolveSettingsHints(
                editor.ProjectSnapshot,
                collection with { SimulationId = simulation.Id },
                null).Effective;
        Settings.RefreshKind(simulation?.Kind, inherited);
        RefreshIncompatibleConfigs();
        ClearIncompatibleFieldsCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsMmcCollection));
        OnPropertyChanged(nameof(MmcOptimizerNote));
        AddOptimizerCommand.NotifyCanExecuteChanged();
    }

    private void RefreshIncompatibleConfigs()
    {
        IncompatibleConfigs.Clear();
        IncompatibleConfigRows.Clear();
        if (SelectedSimulation is null)
        {
            return;
        }

        var template = Editor.FindCurrentTemplateForCollection(collectionId);
        var collection = CurrentCollection;
        if (template is null || collection is null)
        {
            return;
        }

        var kind = SelectedSimulation.Kind;
        foreach (var config in JobTemplateEditBuilder.Configs(collection))
        {
            if (config is null || clearIncompatibleConfigOverridesStaged)
            {
                continue;
            }

            var fields = JobTemplateSettingsFormViewModel.KindIncompatibleFieldNames(config.Overrides, kind);
            if (fields.Count > 0)
            {
                IncompatibleConfigs.Add(config.Name);
                IncompatibleConfigRows.Add(new JobTemplateIncompatibleConfigRow(config.Id, config.Name, string.Join(", ", fields)));
            }
        }

        OnPropertyChanged(nameof(HasIncompatibleConfigs));
        OnPropertyChanged(nameof(IncompatibleConfigsText));
        ClearIncompatibleConfigOverridesCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanApply));
        ApplyActionCommand.NotifyCanExecuteChanged();
    }

    private void RebuildParticleOptions()
    {
        ParticleOptions.Clear();
        if (SelectedOptimizerSite is not { } site || editor.ProjectSnapshot.Model.Structure.Sites.IsDefault)
        {
            return;
        }

        var cellSite = editor.ProjectSnapshot.Structure.Sites.FirstOrDefault(candidate => candidate?.Id == site.Id);
        if (cellSite is null || editor.ProjectSnapshot.Model.ParticleSets.IsDefault)
        {
            return;
        }

        var set = editor.ProjectSnapshot.Model.ParticleSets.FirstOrDefault(candidate => candidate?.Id == cellSite.ParticleSetId);
        if (set is null)
        {
            return;
        }

        foreach (var id in set.ParticleIds)
        {
            if (id == ParticleId.Void)
            {
                continue;
            }

            ParticleOptions.Add(new JobTemplateParticleOption(id, editor.FindParticleName(id)));
        }
    }

    private void MarkChanged()
    {
        if (loading)
        {
            return;
        }

        HasUncommittedChanges = true;
        OnPropertyChanged(nameof(SeedSourceText));
        OnPropertyChanged(nameof(EffectiveSummaryText));
        DuplicateSeedCommand.NotifyCanExecuteChanged();
        ApplyActionCommand.NotifyCanExecuteChanged();
    }

    private void OnAllPropertiesChanged()
    {
        OnPropertyChanged(nameof(EditNameText));
        OnPropertyChanged(nameof(CommittedName));
        OnPropertyChanged(nameof(JobCountText));
        OnPropertyChanged(nameof(RngSeed));
        OnPropertyChanged(nameof(SelectedSimulation));
        OnPropertyChanged(nameof(CollectionIdText));
        OnPropertyChanged(nameof(IsRecoveryMode));
        OnPropertyChanged(nameof(CanEditForm));
        OnPropertyChanged(nameof(SeedSourceText));
        OnPropertyChanged(nameof(EffectiveSummaryText));
        OnPropertyChanged(nameof(IncompatibleConfigsText));
        OnPropertyChanged(nameof(HasIncompatibleConfigs));
        OnPropertyChanged(nameof(DualDofText));
        OnPropertyChanged(nameof(DuplicateSeedHelp));
        OnPropertyChanged(nameof(IsMmcCollection));
        OnPropertyChanged(nameof(MmcOptimizerNote));
        OnPropertyChanged(nameof(CanApply));
        ApplyActionCommand.NotifyCanExecuteChanged();
        ClearIncompatibleFieldsCommand.NotifyCanExecuteChanged();
        Settings.ClearExtensionsCommand.NotifyCanExecuteChanged();
    }
}
