// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.Packages.Parameterization;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// The selectable sections of the parameterization template detail.
/// </summary>
internal enum ParameterizationSectionKind
{
    /// <summary>The site-energy matrix section.</summary>
    SiteEnergies,

    /// <summary>The stable pair-energy editor.</summary>
    StablePairs,

    /// <summary>The unstable pair-energy editor.</summary>
    UnstablePairs,

    /// <summary>The group-energy editor.</summary>
    GroupEnergies,

    /// <summary>The transition-rule frequency editor.</summary>
    TransitionFrequencies,

    /// <summary>The completeness and quality panel.</summary>
    Completeness,
}

/// <summary>
/// One section selector option.
/// </summary>
/// <param name="Kind">The section kind.</param>
/// <param name="Label">The visible label.</param>
internal sealed record ParameterizationSectionOption(ParameterizationSectionKind Kind, string Label);

/// <summary>
/// The template detail pane: overview/rename form, section selector, hosted value editors, quality panel, and
/// template-level facts.
/// </summary>
internal sealed partial class ParameterizationTemplateDetailViewModel : ModelDetailViewModel
{
    private readonly ParameterizationWorkspaceEditorViewModel workspace;
    private ParameterizationTemplate? template;
    private ParameterizationWorkspaceReport? report;
    private string staleDiffText = string.Empty;
    private string editNameText = string.Empty;
    private string committedName = string.Empty;
    private ParameterizationSectionKind selectedSectionKind = ParameterizationSectionKind.SiteEnergies;

    /// <summary>
    /// Initializes the detail for one template id.
    /// </summary>
    /// <param name="workspace">The owning workspace editor.</param>
    /// <param name="templateId">The template identifier.</param>
    public ParameterizationTemplateDetailViewModel(
        ParameterizationWorkspaceEditorViewModel workspace,
        Guid templateId)
        : base(templateId)
    {
        this.workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        template = workspace.FindTemplate(templateId);
        committedName = template?.Name ?? string.Empty;
        editNameText = committedName;
        SiteEnergies = new SiteEnergiesSectionViewModel(
            workspace.Session,
            workspace.Clipboard,
            workspace.Storage,
            id => workspace.SelectSiteFromSection(id),
            path => workspace.RequestNavigation(path),
            workspace);
        StablePairs = new PairEnergyEditorViewModel(this, ParameterizationValueKind.StablePair);
        UnstablePairs = new PairEnergyEditorViewModel(this, ParameterizationValueKind.UnstablePair);
        Groups = new GroupEnergyEditorViewModel(this);
        Frequencies = new TransitionFrequencyEditorViewModel(this);
        Completeness = new CompletenessPanelViewModel(this);
        Sections =
        [
            new(ParameterizationSectionKind.SiteEnergies, "Site energies"),
            new(ParameterizationSectionKind.StablePairs, "Stable pair energies"),
            new(ParameterizationSectionKind.UnstablePairs, "Unstable pair energies"),
            new(ParameterizationSectionKind.GroupEnergies, "Group energies"),
            new(ParameterizationSectionKind.TransitionFrequencies, "Transition rule frequencies"),
            new(ParameterizationSectionKind.Completeness, "Completeness and quality"),
        ];
        SelectSection(ParameterizationSectionKind.SiteEnergies);
        RefreshFromWorkspace();
    }

    /// <summary>Gets the workspace editor.</summary>
    public ParameterizationWorkspaceEditorViewModel Workspace => workspace;

    /// <summary>Gets the current template value.</summary>
    public ParameterizationTemplate? Template => template;

    /// <summary>Gets the current project snapshot.</summary>
    public ProjectModel Project => workspace.Session.Project;

    /// <summary>Gets the current quality report.</summary>
    public ParameterizationWorkspaceReport? CurrentReport => report;

    /// <summary>Gets a value indicating whether the template is Current against the compiled model.</summary>
    public bool IsCurrentTemplate => template is not null && workspace.GetSignatureStatus(template) == ParameterizationSignatureStatus.Current;

    /// <summary>Gets the site-energy section.</summary>
    public SiteEnergiesSectionViewModel SiteEnergies { get; }

    /// <summary>Gets the stable pair edition.</summary>
    public PairEnergyEditorViewModel StablePairs { get; }

    /// <summary>Gets the unstable pair editor.</summary>
    public PairEnergyEditorViewModel UnstablePairs { get; }

    /// <summary>Gets the group editor.</summary>
    public GroupEnergyEditorViewModel Groups { get; }

    /// <summary>Gets the transition-frequency editor.</summary>
    public TransitionFrequencyEditorViewModel Frequencies { get; }

    /// <summary>Gets the completeness panel.</summary>
    public CompletenessPanelViewModel Completeness { get; }

    /// <summary>Gets the section options.</summary>
    public IReadOnlyList<ParameterizationSectionOption> Sections { get; }

    /// <summary>Gets or sets the selected section kind.</summary>
    public ParameterizationSectionKind SelectedSectionKind
    {
        get => selectedSectionKind;
        set
        {
            if (SetProperty(ref selectedSectionKind, value))
            {
                OnPropertyChanged(nameof(SelectedSection));
                OnPropertyChanged(nameof(SelectedSectionLabel));
            }
        }
    }

    /// <summary>Gets the selected section view model.</summary>
    public object SelectedSection => SelectedSectionKind switch
    {
        ParameterizationSectionKind.StablePairs => StablePairs,
        ParameterizationSectionKind.UnstablePairs => UnstablePairs,
        ParameterizationSectionKind.GroupEnergies => Groups,
        ParameterizationSectionKind.TransitionFrequencies => Frequencies,
        ParameterizationSectionKind.Completeness => Completeness,
        _ => SiteEnergies,
    };

    /// <summary>Gets the selected section label.</summary>
    public string SelectedSectionLabel =>
        Sections.FirstOrDefault(section => section.Kind == SelectedSectionKind)?.Label ?? "Site energies";

    /// <summary>Gets the editable template name text.</summary>
    public string EditNameText
    {
        get => editNameText;
        set
        {
            if (SetProperty(ref editNameText, value ?? string.Empty))
            {
                HasUncommittedChanges = !string.Equals(editNameText, committedName, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>Gets the template id text.</summary>
    public string TemplateIdText => template?.Id.Value.ToString("D", CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>Gets the created timestamp text.</summary>
    public string CreatedText => template?.CreatedUtc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Gets the session-local modified timestamp text.</summary>
    public string ModifiedText => template is not null && workspace.TryGetSessionModified(template.Id, out var modified)
        ? modified.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture) + " (session)"
        : "— (not persisted)";

    /// <summary>Gets the signature status.</summary>
    public ParameterizationSignatureStatus SignatureStatus => template is null
        ? ParameterizationSignatureStatus.Unknown
        : workspace.GetSignatureStatus(template);

    /// <summary>Gets the signature status text.</summary>
    public string SignatureStatusText => SignatureStatus switch
    {
        ParameterizationSignatureStatus.Current => "Current",
        ParameterizationSignatureStatus.Stale => "Stale",
        ParameterizationSignatureStatus.Incompatible => "Incompatible",
        _ => "Unknown",
    };

    /// <summary>Gets the template model signature text.</summary>
    public string TemplateSignatureText => template?.ModelSignature ?? string.Empty;

    /// <summary>Gets the compiled model signature text.</summary>
    public string CompiledSignatureText => workspace.Compilation?.ModelSignature ?? "not compiled";

    /// <summary>Gets the build-template usage text.</summary>
    public string UsageText
    {
        get
        {
            if (template is null)
            {
                return "—";
            }

            var names = workspace.Usages.GetDependents(
                    Mocassin.App.ViewModels.Editors.ModelObjectRef.ParameterizationTemplate(template.Id))
                .Where(static entry => entry.Kind == Mocassin.App.ViewModels.Editors.Usage.ModelUsageKind.BuildTemplate)
                .Select(static entry => entry.DisplayName)
                .ToArray();
            return names.Length == 0 ? "No build templates" : string.Join(", ", names);
        }
    }

    /// <summary>Gets the completeness summary text.</summary>
    public string CompletenessSummaryText => report?.Summary is { } summary
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"{summary.SetValueCount}/{summary.RequiredSlotCount} required values set ({summary.UnsetValueCount} unset)")
        : "Completeness unavailable until the model is compiled";

    /// <summary>Gets a value indicating whether the template can be renamed in the workspace.</summary>
    public bool CanRenameTemplate =>
        workspace.CanEdit &&
        template is not null &&
        SignatureStatus != ParameterizationSignatureStatus.Incompatible &&
        !workspace.HasStructuralProjectErrors &&
        !workspace.IsCompiling;

    /// <inheritdoc />
    public override bool CanApply => base.CanApply && CanRenameTemplate;

    /// <summary>Gets the retained rebase status text for the template, if any.</summary>
    public string RebaseStatusText
    {
        get
        {
            if (template is null)
            {
                return string.Empty;
            }

            var diagnostics = workspace.GetRetainedRebaseDiagnostics(template.Id);
            return diagnostics.IsDefaultOrEmpty
                ? string.Empty
                : string.Join(
                    Environment.NewLine,
                    diagnostics.Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
        }
    }

    /// <summary>Gets a value indicating whether a retained rebase status is present.</summary>
    public bool HasRebaseStatus => !string.IsNullOrWhiteSpace(RebaseStatusText);

    /// <summary>Gets a value indicating whether the template is Incompatible.</summary>
    public bool IsIncompatible => SignatureStatus == ParameterizationSignatureStatus.Incompatible;

    /// <summary>Gets a value indicating whether a Stale template should show the rebase entry.</summary>
    public bool IsStale => SignatureStatus == ParameterizationSignatureStatus.Stale;

    /// <summary>Gets the stale diff count summary.</summary>
    public string StaleDiffText => staleDiffText;

    /// <summary>Gets a value indicating whether a stale diff summary is present.</summary>
    public bool HasStaleDiff => !string.IsNullOrWhiteSpace(staleDiffText);

    /// <summary>Gets the stale banner text.</summary>
    public string StaleBannerText => IsStale
        ? $"The template model signature is stale against the compiled model. {(HasStaleDiff ? StaleDiffText + " " : string.Empty)}Review rebase before editing pair, group, or frequency values."
        : string.Empty;

    /// <summary>Gets the incompatible banner text.</summary>
    public string IncompatibleBannerText
    {
        get
        {
            if (SignatureStatus != ParameterizationSignatureStatus.Incompatible)
            {
                return string.Empty;
            }

            var baseline = "This template is incompatible (structural errors or malformed signature). Editing is disabled; delete it when permitted by Core validation.";
            if (template is null || !workspace.IsBuildReferenced(template.Id))
            {
                return baseline;
            }

            return $"{baseline} It is referenced by build template(s) {string.Join(", ", workspace.BuildTemplateNamesFor(template.Id))}; build-template editing and unlinking are deferred to 26C, so this template cannot be repaired or deleted in this workspace.";
        }
    }

    /// <summary>Gets a value indicating whether the template detail is editable (non-incompatible, no structural errors).</summary>
    public bool CanEditOverview => CanRenameTemplate;

    /// <summary>Gets the rebase command.</summary>
    public IAsyncRelayCommand RebaseCommand => workspace.RebaseCommand;

    /// <summary>Gets the compile command.</summary>
    public IAsyncRelayCommand CompileCommand => workspace.CompileCommand;

    /// <summary>Selects one section.</summary>
    /// <param name="kind">The section kind.</param>
    public void SelectSection(ParameterizationSectionKind kind)
    {
        SelectedSectionKind = kind;
        OnPropertyChanged(nameof(SelectedSection));
        OnPropertyChanged(nameof(SelectedSectionLabel));
    }

    /// <summary>Selects the site-energy section and an optional site/particle.</summary>
    public bool SelectSiteEnergy(Guid siteId, Mocassin.Core.Ids.ParticleId? particleId, bool focus)
    {
        SelectSection(ParameterizationSectionKind.SiteEnergies);
        return SiteEnergies.SelectSite(siteId, particleId, focus);
    }

    /// <summary>Selects a pair set in the stable or unstable editor.</summary>
    public bool SelectPairSet(ParameterizationValueKind kind, string energyId)
    {
        SelectSection(kind == ParameterizationValueKind.StablePair
            ? ParameterizationSectionKind.StablePairs
            : ParameterizationSectionKind.UnstablePairs);
        var editor = kind == ParameterizationValueKind.StablePair ? StablePairs : UnstablePairs;
        var row = editor.Sets.FirstOrDefault(candidate =>
            string.Equals(candidate.Entry.EnergyId, energyId, StringComparison.Ordinal));
        if (row is null)
        {
            return false;
        }

        editor.SelectedSet = row;
        return true;
    }

    /// <summary>Selects a group set and optional page index.</summary>
    public bool SelectGroupSet(string clusterEnergyId)
    {
        SelectSection(ParameterizationSectionKind.GroupEnergies);
        var row = Groups.Groups.FirstOrDefault(candidate =>
            string.Equals(candidate.Entry.ClusterEnergyId, clusterEnergyId, StringComparison.Ordinal));
        if (row is null)
        {
            return false;
        }

        Groups.SelectedGroup = row;
        return true;
    }

    /// <summary>Selects a transition rule set.</summary>
    public bool SelectTransitionRuleSet(Guid transitionId)
    {
        SelectSection(ParameterizationSectionKind.TransitionFrequencies);
        var row = Frequencies.Transitions.FirstOrDefault(candidate =>
            candidate.Entry.TransitionId == transitionId);
        if (row is null)
        {
            return false;
        }

        Frequencies.SelectedTransition = row;
        return true;
    }

    /// <summary>
    /// Refreshes the detail from the current workspace snapshot.
    /// </summary>
    public void RefreshFromWorkspace()
    {
        var current = workspace.FindTemplate(ObjectId);
        if (current is null)
        {
            template = null;
            return;
        }

        var previousCommitted = template?.Name;
        template = current;
        if (!HasUncommittedChanges)
        {
            committedName = current.Name;
            if (!string.Equals(editNameText, current.Name, StringComparison.Ordinal))
            {
                editNameText = current.Name;
                OnPropertyChanged(nameof(EditNameText));
            }
        }
        else if (previousCommitted is not null &&
                 !string.Equals(previousCommitted, current.Name, StringComparison.Ordinal) &&
                 !string.Equals(editNameText, current.Name, StringComparison.Ordinal))
        {
            MarkConflict();
        }

        if (workspace.Compilation is { IsSuccess: true } compilation)
        {
            report = workspace.Source.Inspect(
                workspace.Session.Project,
                compilation,
                current,
                workspace.GetRetainedRebaseDiagnostics(current.Id));
        }
        else
        {
            report = workspace.Source.Inspect(
                workspace.Session.Project,
                ParameterizationWorkspaceCompilation.Failed(workspace.CompileDiagnostics),
                current,
                workspace.GetRetainedRebaseDiagnostics(current.Id));
        }

        staleDiffText = string.Empty;
        if (workspace.Compilation is { IsSuccess: true } active &&
            workspace.GetSignatureStatus(current) == ParameterizationSignatureStatus.Stale)
        {
            try
            {
                var diff = workspace.Source.Diff(workspace.Session.Project, active, current);
                staleDiffText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{diff.Matched.Length} matched, {diff.Added.Length} added, {diff.Removed.Length} removed, {diff.GeometryChanges.Length} geometry changed.");
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                staleDiffText = string.Empty;
            }
        }

        SiteEnergies.Refresh(workspace.Session.Project, current);
        SiteEnergies.ApplyDiagnostics(workspace.DiagnosticSummary.Diagnostics);
        StablePairs.Refresh();
        UnstablePairs.Refresh();
        Groups.Refresh();
        Frequencies.Refresh();
        Completeness.Refresh();
        NotifyOverview();
        NotifyCanApplyChanged();
        ApplyCommand.NotifyCanExecuteChanged();
    }

    /// <inheritdoc />
    protected override string Description => "Rename parameterization template";

    /// <inheritdoc />
    protected override ProjectEditResult ApplyCore(ProjectEditor editor, ProjectModel project)
    {
        if (template is null)
        {
            return new ProjectEditResult(project, null, []);
        }

        if (!workspace.CanEditTemplate(template))
        {
            var gateDiagnostics = workspace.IsIncompatible(template)
                ? workspace.GetStructuralDiagnostics(template)
                    .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                    .ToImmutableArray()
                : ImmutableArray<Diagnostic>.Empty;
            if (gateDiagnostics.IsDefaultOrEmpty &&
                workspace.HasStructuralProjectErrors)
            {
                gateDiagnostics = workspace.GetProjectDiagnostics(project)
                    .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                    .ToImmutableArray();
            }

            if (gateDiagnostics.IsDefaultOrEmpty)
            {
                gateDiagnostics =
                [
                    new Diagnostic(
                        ProjectDiagnosticCodes.InvalidMetadata,
                        DiagnosticSeverity.Error,
                        "This template is incompatible; editing is disabled. Delete it when permitted by Core validation.",
                        new ModelPath(
                            ModelEditorDomains.Parameterization,
                            template.Id.Value,
                            "modelSignature")),
                ];
            }

            return new ProjectEditResult(project, null, gateDiagnostics);
        }

        var renamed = ParameterizationTemplateEditor.Rename(template, editNameText);
        if (!renamed.IsSuccess)
        {
            return new ProjectEditResult(project, null, renamed.Diagnostics);
        }

        var preflight = workspace.Preflight(project, renamed.Template, 4096);
        if (preflight.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return new ProjectEditResult(project, null, preflight);
        }

        return editor.UpdateParameterizationTemplate(project, renamed.Template);
    }

    /// <inheritdoc />
    protected override void RevertCore()
    {
        if (template is not null)
        {
            committedName = template.Name;
            EditNameText = template.Name;
            HasUncommittedChanges = false;
        }
    }

    /// <inheritdoc />
    protected override void OnCommitted(EditApplyResult result)
    {
        if (result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied)
        {
            committedName = editNameText;
            HasUncommittedChanges = false;
            workspace.ClearMessage();
        }

        base.OnCommitted(result);
    }

    /// <inheritdoc />
    protected override void RefreshOptionsCore(ProjectModel projectSnapshot)
    {
        RefreshFromWorkspace();
    }

    /// <summary>Gets the selected-section inspector context lines.</summary>
    public IReadOnlyList<string> GetInspectorLines()
    {
        var lines = new List<string> { $"Selected section: {SelectedSectionLabel}" };
        switch (SelectedSectionKind)
        {
            case ParameterizationSectionKind.SiteEnergies:
                lines.AddRange(SiteEnergies.GetInspectorDetails(SiteEnergies.Table.SelectedRow?.ObjectId));
                break;
            case ParameterizationSectionKind.StablePairs:
                lines.Add(StablePairs.SelectedSetHeader);
                if (StablePairs.SelectedSet is { } stable)
                {
                    lines.Add($"Selected pair set: {stable.Entry.EnergyId} ({stable.StatusText})");
                }

                break;
            case ParameterizationSectionKind.UnstablePairs:
                lines.Add(UnstablePairs.SelectedSetHeader);
                if (UnstablePairs.SelectedSet is { } unstable)
                {
                    lines.Add($"Selected pair set: {unstable.Entry.EnergyId} ({unstable.StatusText})");
                }

                break;
            case ParameterizationSectionKind.GroupEnergies:
                if (Groups.SelectedGroup is { } group)
                {
                    lines.Add($"Selected group table: {group.ClusterName} at {group.CenterSiteName} ({group.SlotText})");
                }
                else
                {
                    lines.Add("Selected group table: none");
                }

                break;
            case ParameterizationSectionKind.TransitionFrequencies:
                if (Frequencies.SelectedTransition is { } transition)
                {
                    lines.Add($"Selected transition: {transition.TransitionName} ({transition.RuleText})");
                }
                else
                {
                    lines.Add("Selected transition: all transitions");
                }

                if (Frequencies.SelectedRule is { } rule)
                {
                    lines.Add($"Selected rule: {rule.Entry.RuleGeometryId} ({rule.StatusText})");
                }

                break;
            case ParameterizationSectionKind.Completeness:
                lines.Add($"Problems: {Completeness.Problems.Count}; compiled: {(Completeness.IsCompiled ? "yes" : "no")}");
                break;
        }

        return lines;
    }

    /// <summary>Disposes child sections.</summary>
    public void Dispose()
    {
        SiteEnergies.Dispose();
    }

    private void NotifyOverview()
    {
        foreach (var property in new[]
                 {
                     nameof(Template),
                     nameof(CurrentReport),
                     nameof(IsCurrentTemplate),
                     nameof(TemplateIdText),
                     nameof(CreatedText),
                     nameof(ModifiedText),
                     nameof(SignatureStatus),
                     nameof(SignatureStatusText),
                     nameof(TemplateSignatureText),
                     nameof(CompiledSignatureText),
                     nameof(UsageText),
                     nameof(CompletenessSummaryText),
                     nameof(CanRenameTemplate),
                     nameof(IsStale),
                     nameof(IsIncompatible),
                     nameof(StaleDiffText),
                     nameof(HasStaleDiff),
                     nameof(StaleBannerText),
                     nameof(IncompatibleBannerText),
                     nameof(CanEditOverview),
                     nameof(CanRenameTemplate),
                     nameof(CanApply),
                     nameof(RebaseStatusText),
                     nameof(HasRebaseStatus),
                 })
        {
            OnPropertyChanged(property);
        }

        NotifyCanApplyChanged();
        ApplyCommand.NotifyCanExecuteChanged();
    }
}
