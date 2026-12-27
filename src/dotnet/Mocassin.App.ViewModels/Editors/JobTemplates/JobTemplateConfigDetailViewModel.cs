// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.App.ViewModels.Editors.JobTemplates.Rows;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Projects.Validation;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal sealed class JobTemplateConfigDetailViewModel : ModelDetailViewModel
{
    private readonly JobTemplateEditorViewModel editor;
    private JobCollectionId collectionId;
    private string editName = string.Empty;
    private string committedName = string.Empty;
    private string latticeA = "10";
    private string latticeB = "10";
    private string latticeC = "10";
    private bool loading;
    private string previewStatus = "Compile to preview.";
    private string previewError = string.Empty;
    private string totalPositionsText = "—";
    private string energyTableMemoryText = "—";
    private string chargeBeforeText = "—";
    private string chargeAfterText = "—";
    private string neutralityText = "—";
    private string remainingPopulationsText = "—";
    private ImmutableArray<Diagnostic> previewDiagnostics = [];
    private JobTemplateDopingRowViewModel? selectedDoping;
    private JobTemplateDopingOption? selectedDopingToAdd;

    public JobTemplateConfigDetailViewModel(
        JobTemplateEditorViewModel editor,
        JobCollectionId collectionId,
        JobConfigId configId)
        : base(configId.Value)
    {
        this.editor = editor ?? throw new ArgumentNullException(nameof(editor));
        this.collectionId = collectionId;
        Settings = new JobTemplateSettingsFormViewModel();
        Settings.Changed += OnSettingsChanged;
        AddDopingCommand = new RelayCommand(AddDoping, () => CanEditForm && SelectedDopingToAdd is not null);
        RemoveDopingCommand = new RelayCommand(RemoveSelectedDoping, () => CanEditForm && SelectedDoping is not null);
        ClearIncompatibleFieldsCommand = new RelayCommand(ClearIncompatibleFields, () => CanEditForm && Settings.HasIncompatibleFields);
        ApplyActionCommand = new RelayCommand(ApplyAction, () => CanApply && CanEditForm);
        RevertActionCommand = new RelayCommand(() => Revert(), () => CanRevert && CanEditForm);
        ReloadFromCurrent();
    }

    public JobTemplateEditorViewModel Editor => editor;
    public JobTemplateSettingsFormViewModel Settings { get; }
    public ObservableCollection<JobTemplateDopingRowViewModel> Dopings { get; } = [];
    public ObservableCollection<JobTemplateDiagnosticRow> PreviewDiagnosticRows { get; } = [];
    public ObservableCollection<JobTemplateDopingOption> DopingOptions { get; } = [];
    public IRelayCommand AddDopingCommand { get; }
    public IRelayCommand RemoveDopingCommand { get; }
    public IRelayCommand ClearIncompatibleFieldsCommand { get; }
    public IAsyncRelayCommand CompileCommand => editor.CompileCommand;
    public IRelayCommand CancelCompileCommand => editor.CancelCompileCommand;
    public bool IsCompiling => editor.IsCompiling;
    public IRelayCommand ApplyActionCommand { get; }
    public IRelayCommand RevertActionCommand { get; }
    public bool IsRecoveryMode => editor.IsRecoveryMode;
    public bool CanEditForm => editor.CanEditJobTemplates;
    public override bool IsNewDetail => false;
    public override bool CanApply => base.CanApply && CanEditForm && !Settings.HasIncompatibleFields;
    public string ConfigIdText => ObjectId.ToString("D", CultureInfo.InvariantCulture);
    public string CollectionName => editor.FindCurrentTemplateForCollection(collectionId)?.Collections?.FirstOrDefault(c => c?.Id == collectionId)?.Name ?? "—";
    public string EditNameText { get => editName; set { if (SetProperty(ref editName, value ?? string.Empty)) { MarkChanged(); } } }
    public string CommittedName => committedName;
    public string LatticeA { get => latticeA; set { if (SetProperty(ref latticeA, value ?? string.Empty)) { MarkChanged(); RefreshPreview(); } } }
    public string LatticeB { get => latticeB; set { if (SetProperty(ref latticeB, value ?? string.Empty)) { MarkChanged(); RefreshPreview(); } } }
    public string LatticeC { get => latticeC; set { if (SetProperty(ref latticeC, value ?? string.Empty)) { MarkChanged(); RefreshPreview(); } } }

    public JobTemplateDopingRowViewModel? SelectedDoping
    {
        get => selectedDoping;
        set
        {
            if (SetProperty(ref selectedDoping, value))
            {
                RemoveDopingCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public JobTemplateDopingOption? SelectedDopingToAdd
    {
        get => selectedDopingToAdd;
        set
        {
            if (SetProperty(ref selectedDopingToAdd, value))
            {
                AddDopingCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string PreviewStatus { get => previewStatus; private set => SetProperty(ref previewStatus, value); }
    public string PreviewError { get => previewError; private set { if (SetProperty(ref previewError, value)) { OnPropertyChanged(nameof(HasPreviewError)); } } }
    public bool HasPreviewError => !string.IsNullOrWhiteSpace(PreviewError);
    public string PreviewPendingApplyText => HasUncommittedChanges ? "Pending apply" : string.Empty;
    public string TotalPositionsText { get => totalPositionsText; private set => SetProperty(ref totalPositionsText, value); }
    public string EstimatedEnergyTableMemoryText { get => energyTableMemoryText; private set => SetProperty(ref energyTableMemoryText, value); }
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound view-model label.")]
    public string EnergyTableMemoryLabel => "Estimated energy-table memory (advisory)";
    public string ChargeBeforeText { get => chargeBeforeText; private set => SetProperty(ref chargeBeforeText, value); }
    public string ChargeAfterText { get => chargeAfterText; private set => SetProperty(ref chargeAfterText, value); }
    public string NeutralityText { get => neutralityText; private set => SetProperty(ref neutralityText, value); }
    public string RemainingPopulationsText { get => remainingPopulationsText; private set => SetProperty(ref remainingPopulationsText, value); }
    public ImmutableArray<Diagnostic> PreviewDiagnostics => previewDiagnostics;

    public JobConfig? CurrentConfig => editor.FindCurrentConfig(collectionId, JobConfigId.Create(ObjectId));

    public void ReloadFromCurrent()
    {
        loading = true;
        try
        {
            var config = CurrentConfig;
            if (config is null)
            {
                MarkRemoved();
                return;
            }

            collectionId = editor.FindCollectionIdForConfig(config.Id) ?? collectionId;
            committedName = config.Name;
            editName = config.Name;
            latticeA = config.Lattice.A.ToString(CultureInfo.InvariantCulture);
            latticeB = config.Lattice.B.ToString(CultureInfo.InvariantCulture);
            latticeC = config.Lattice.C.ToString(CultureInfo.InvariantCulture);
            Settings.CanEdit = CanEditForm;
            Settings.ClearExtensionsCommand.NotifyCanExecuteChanged();
            var template = editor.FindCurrentTemplateForCollection(collectionId);
            var collection = template is null ? null : JobTemplateEditBuilder.FindCollection(template, collectionId);
            var simulation = collection is null ? null : editor.FindSimulation(collection.SimulationId);
            var inheritedLayer = collection is not null
                ? editor.Source.ResolveSettingsHints(editor.ProjectSnapshot, collection, null).Effective
                : null;
            Settings.Load(config.Overrides, simulation?.Kind, inheritedLayer, "overrides");
            Dopings.Clear();
            foreach (var doping in (config.Dopings ?? []).Where(static d => d is not null)
                         .OrderBy(d => editor.DopingPriority(d.DopingId))
                         .ThenBy(static d => d.DopingId.Value))
            {
                var definition = editor.FindDoping(doping.DopingId);
                Dopings.Add(new JobTemplateDopingRowViewModel(
                    doping.DopingId,
                    definition?.Name ?? $"Unknown doping ({doping.DopingId.Value:D})",
                    definition?.Priority ?? int.MaxValue,
                    doping.Fraction,
                    OnDopingFractionChanged));
            }

            RebuildDopingOptions();
            OnAllPropertiesChanged();
            HasUncommittedChanges = false;
        }
        finally
        {
            loading = false;
        }

        RefreshPreview();
    }

    public void RefreshPreview()
    {
        if (loading)
        {
            return;
        }

        PreviewError = string.Empty;
        if (editor.IsRecoveryMode)
        {
            PreviewStatus = "Recovery mode — Apply recovery to preview.";
            TotalPositionsText = "—";
            EstimatedEnergyTableMemoryText = "—";
            ClearPreviewOutputs();
            return;
        }

        if (!TryBuildLattice(out var request, out var latticeError))
        {
            PreviewError = latticeError ?? string.Empty;
            PreviewStatus = "Invalid lattice request.";
            TotalPositionsText = "—";
            EstimatedEnergyTableMemoryText = "—";
            ClearPreviewOutputs();
            return;
        }

        if (!TryBuildDopings(out var dopings, out var dopingError))
        {
            PreviewError = dopingError ?? string.Empty;
            PreviewStatus = "Invalid doping values.";
            ClearPreviewOutputs();
            return;
        }

        if (editor.Compilation is not { IsSuccess: true } compilation)
        {
            PreviewStatus = "Compile to preview.";
            TotalPositionsText = "—";
            EstimatedEnergyTableMemoryText = "—";
            ClearPreviewOutputs();
            return;
        }

        var statistics = editor.Source.TryCreateStatistics(
            editor.ProjectSnapshot,
            new ValidationOptions
            {
                IncludeStatistics = true,
                CellCountA = request.A,
                CellCountB = request.B,
                CellCountC = request.C,
            },
            out _);
        TotalPositionsText = statistics is null
            ? "—"
            : statistics.EstimatedPositions.ToString(CultureInfo.InvariantCulture);
        EstimatedEnergyTableMemoryText = statistics is null
            ? "—"
            : $"{statistics.EstimatedMemoryBytes} bytes (advisory)";

        var preview = editor.Source.TryCreateConfigPreview(
            editor.ProjectSnapshot,
            compilation,
            JobConfigId.Create(ObjectId),
            request,
            dopings,
            out var diagnostics);
        previewDiagnostics = diagnostics.IsDefault ? [] : diagnostics;
        PreviewDiagnosticRows.Clear();
        foreach (var diagnostic in previewDiagnostics)
        {
            PreviewDiagnosticRows.Add(new JobTemplateDiagnosticRow(diagnostic));
        }

        if (preview is null)
        {
            PreviewStatus = "Preview failed.";
            ClearApplicationOutputs();
            return;
        }

        PreviewStatus = previewDiagnostics.Any(static d => d.Severity == DiagnosticSeverity.Warning)
            ? "Preview ready with warnings."
            : "Preview ready.";
        var report = preview.Report;
        ChargeBeforeText = report.TotalChargeBefore.ToString("R", CultureInfo.InvariantCulture);
        ChargeAfterText = report.TotalChargeAfter.ToString("R", CultureInfo.InvariantCulture);
        NeutralityText = report.IsChargeNeutral ? "Charge neutral" : "Not charge neutral";
        RemainingPopulationsText = string.Join(
            "; ",
            preview.RemainingPopulations.Select(site =>
                $"{editor.FindSiteName(site.SiteId)}: {string.Join(", ", site.Particles.Select(p => $"{editor.FindParticleName(p.ParticleId)}={p.Count}"))}"));
        foreach (var row in Dopings)
        {
            var application = report.Applications.FirstOrDefault(app => app.DopingId == row.DopingId);
            row.RequestedPrimary = application?.RequestedPrimary ?? 0;
            row.AppliedPrimary = application?.AppliedPrimary ?? 0;
            row.AppliedDependent = application?.AppliedDependent ?? 0;
            row.EffectiveFractionText = application is null
                ? "—"
                : application.EffectiveFraction.ToString("R", CultureInfo.InvariantCulture);
            row.StatusText = application is null ? "Not applied" : "Previewed";
            var contribution = ChargeContribution(row.DopingId, row.AppliedPrimary, row.AppliedDependent);
            row.ChargeContributionText = contribution is { } value
                ? $"ΔQ {value.ToString("0.####", CultureInfo.InvariantCulture)}"
                : "—";
            var definition = editor.FindDoping(row.DopingId);
            row.NeutralityContributionText = application is null
                ? "—"
                : definition?.ChargeCompensation == true
                    ? "Compensated pair"
                    : contribution is > 0 or < 0 ? "Uncompensated" : "Neutral";
        }
    }

    protected override ProjectEditResult ApplyCore(ProjectEditor projectEditor, ProjectModel projectSnapshot)
    {
        if (!TryBuildCandidate(projectSnapshot, out var candidate, out var error))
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
            RefreshPreview();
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

        if (editor.IsRecoveryMode)
        {
            if (!TryBuildCandidate(editor.ProjectSnapshot, out var candidate, out var error))
            {
                SetError(error);
                return;
            }

            editor.StageTemplateUpdate(candidate!);
            return;
        }

        if (!TryBuildCandidate(editor.ProjectSnapshot, out _, out var buildError))
        {
            SetError(buildError);
            return;
        }

        Commit();
    }

    private bool TryBuildCandidate(ProjectModel project, out JobTemplate? candidate, out string? error)
    {
        candidate = null;
        error = null;
        if (!TryBuildLattice(out var lattice, out var latticeError))
        {
            error = latticeError;
            return false;
        }

        if (Settings.HasIncompatibleFields)
        {
            error = "JOB015: " + Settings.IncompatibleFieldsSummary + " Clear incompatible fields before Apply.";
            return false;
        }

        if (!Settings.TryBuild(out var overrides, out var settingsError))
        {
            error = settingsError;
            return false;
        }

        if (!TryBuildDopings(out var dopings, out var dopingError))
        {
            error = dopingError;
            return false;
        }

        var template = editor.FindCurrentTemplateForCollection(collectionId);
        var config = CurrentConfig;
        if (template is null || config is null)
        {
            error = "The configuration no longer exists.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(EditNameText))
        {
            error = "JOB007: Configuration name must not be empty.";
            return false;
        }

        var siblingCollection = JobTemplateEditBuilder.FindCollection(template, collectionId);
        if (siblingCollection is not null &&
            JobTemplateEditBuilder.Configs(siblingCollection)
                .Any(candidate => candidate is not null && candidate.Id != config.Id &&
                    string.Equals(candidate.Name, EditNameText, StringComparison.OrdinalIgnoreCase)))
        {
            error = $"JOB007: Configuration name '{EditNameText}' is used more than once in the collection.";
            return false;
        }

        var updated = config with
        {
            Name = EditNameText,
            Lattice = lattice,
            Overrides = overrides,
            Dopings = dopings,
        };
        candidate = JobTemplateEditBuilder.ReplaceConfig(template, collectionId, updated);
        if (candidate is null)
        {
            error = "The configuration could not be updated.";
            return false;
        }

        return true;
    }

    private bool TryBuildLattice(out LatticeRequest request, out string? error)
    {
        request = new LatticeRequest(0, 0, 0);
        error = null;
        if (!TryParseDimension(LatticeA, "Lattice A", out var a, out error) ||
            !TryParseDimension(LatticeB, "Lattice B", out var b, out error) ||
            !TryParseDimension(LatticeC, "Lattice C", out var c, out error))
        {
            return false;
        }

        request = new LatticeRequest(a, b, c);
        return true;
    }

    private static bool TryParseDimension(string text, string label, out int value, out string? error)
    {
        value = 0;
        error = null;
        if (!NumericExpression.TryParse(text, out var parsed, out var parseError))
        {
            error = $"{label}: {parseError}";
            return false;
        }

        if (parsed != Math.Truncate(parsed) || parsed is < 1 or > 256)
        {
            error = $"JOB004: {label} must be a whole number within 1..256.";
            return false;
        }

        value = (int)parsed;
        return true;
    }

    private bool TryBuildDopings(out ImmutableArray<DopingValue> values, out string? error)
    {
        values = [];
        error = null;
        var builder = ImmutableArray.CreateBuilder<DopingValue>();
        foreach (var row in Dopings)
        {
            if (!NumericExpression.TryParse(row.FractionText, out var fraction, out var parseError))
            {
                error = $"{row.Name} fraction: {parseError}";
                return false;
            }

            if (!double.IsFinite(fraction) || fraction is < 0 or > 1)
            {
                error = "JOB005: Doping fraction must be finite and within 0..1.";
                return false;
            }

            builder.Add(new DopingValue(row.DopingId, fraction));
        }

        values = builder.ToImmutable();
        return true;
    }

    private void ClearIncompatibleFields()
    {
        Settings.ClearIncompatibleFields();
        ClearIncompatibleFieldsCommand.NotifyCanExecuteChanged();
        MarkChanged();
        RefreshPreview();
        OnPropertyChanged(nameof(CanApply));
        ApplyActionCommand.NotifyCanExecuteChanged();
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (loading)
        {
            return;
        }

        MarkChanged();
        RefreshPreview();
        OnPropertyChanged(nameof(CanApply));
        ApplyActionCommand.NotifyCanExecuteChanged();
        ClearIncompatibleFieldsCommand.NotifyCanExecuteChanged();
        Settings.ClearExtensionsCommand.NotifyCanExecuteChanged();
    }

    private double? ChargeContribution(DopingId dopingId, int appliedPrimary, int appliedDependent)
    {
        var doping = editor.FindDoping(dopingId);
        if (doping is null)
        {
            return null;
        }

        var model = editor.ProjectSnapshot.Model;
        var primary = model.OccupationExchanges.IsDefault
            ? null
            : model.OccupationExchanges.FirstOrDefault(exchange => exchange is not null && exchange.Id == doping.PrimaryExchangeId);
        if (primary is null)
        {
            return null;
        }

        var primaryDelta = ParticleCharge(primary.TargetParticleId) - ParticleCharge(primary.SourceParticleId);
        var dependentDelta = 0d;
        if (appliedDependent > 0 && doping.DependentExchangeId is { } dependentId)
        {
            var dependent = model.OccupationExchanges.IsDefault
                ? null
                : model.OccupationExchanges.FirstOrDefault(exchange => exchange is not null && exchange.Id == dependentId);
            if (dependent is not null)
            {
                dependentDelta = ParticleCharge(dependent.TargetParticleId) - ParticleCharge(dependent.SourceParticleId);
            }
        }

        return (appliedPrimary * primaryDelta) + (appliedDependent * dependentDelta);
    }

    private double ParticleCharge(ParticleId id)
    {
        var particles = editor.ProjectSnapshot.Model.Particles;
        if (particles.IsDefault)
        {
            return 0d;
        }

        var particle = particles.FirstOrDefault(candidate => candidate is not null && candidate.Id == id);
        return particle?.Charge.Value ?? 0d;
    }

    private void AddDoping()
    {
        if (SelectedDopingToAdd is not { } option || Dopings.Any(row => row.DopingId == option.Id))
        {
            return;
        }

        var id = option.Id;
        var definition = editor.FindDoping(id);
        Dopings.Add(new JobTemplateDopingRowViewModel(
            id,
            definition?.Name ?? option.Name,
            definition?.Priority ?? int.MaxValue,
            0.0,
            OnDopingFractionChanged));
        SelectedDopingToAdd = null;
        RebuildDopingOptions();
        MarkChanged();
        RefreshPreview();
    }

    private void RemoveSelectedDoping()
    {
        if (SelectedDoping is not { } row)
        {
            return;
        }

        Dopings.Remove(row);
        SelectedDoping = null;
        RebuildDopingOptions();
        MarkChanged();
        RefreshPreview();
    }

    private void RebuildDopingOptions()
    {
        DopingOptions.Clear();
        if (editor.ProjectSnapshot.Model.Dopings.IsDefault)
        {
            return;
        }

        foreach (var doping in editor.ProjectSnapshot.Model.Dopings
                     .Where(d => d is not null && Dopings.All(r => r.DopingId != d.Id))
                     .OrderBy(static d => d.Priority)
                     .ThenBy(static d => d.Id.Value))
        {
            DopingOptions.Add(new JobTemplateDopingOption(doping.Id, doping.Name));
        }
    }

    private void OnDopingFractionChanged()
    {
        if (loading)
        {
            return;
        }

        MarkChanged();
        RefreshPreview();
    }

    private void MarkChanged()
    {
        if (loading)
        {
            return;
        }

        HasUncommittedChanges = true;
        OnPropertyChanged(nameof(PreviewPendingApplyText));
        ApplyActionCommand.NotifyCanExecuteChanged();
    }

    private void ClearPreviewOutputs()
    {
        ChargeBeforeText = "—";
        ChargeAfterText = "—";
        NeutralityText = "—";
        RemainingPopulationsText = "—";
        ClearApplicationOutputs();
    }

    private void ClearApplicationOutputs()
    {
        foreach (var row in Dopings)
        {
            row.RequestedPrimary = 0;
            row.AppliedPrimary = 0;
            row.AppliedDependent = 0;
            row.EffectiveFractionText = "—";
            row.StatusText = "—";
            row.ChargeContributionText = "—";
            row.NeutralityContributionText = "—";
        }
    }

    private void OnAllPropertiesChanged()
    {
        OnPropertyChanged(nameof(EditNameText));
        OnPropertyChanged(nameof(CommittedName));
        OnPropertyChanged(nameof(LatticeA));
        OnPropertyChanged(nameof(LatticeB));
        OnPropertyChanged(nameof(LatticeC));
        OnPropertyChanged(nameof(CollectionName));
        OnPropertyChanged(nameof(ConfigIdText));
        OnPropertyChanged(nameof(IsRecoveryMode));
        OnPropertyChanged(nameof(CanEditForm));
        OnPropertyChanged(nameof(PreviewPendingApplyText));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(IsCompiling));
        ApplyActionCommand.NotifyCanExecuteChanged();
        ClearIncompatibleFieldsCommand.NotifyCanExecuteChanged();
        Settings.ClearExtensionsCommand.NotifyCanExecuteChanged();
    }
}
