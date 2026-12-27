// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.ViewModels.Editors.Simulations;

internal sealed partial class SimulationDetailViewModel
{
    private List<TransitionRef> stagedTransitions = [];
    private string sim003Message = string.Empty;
    private string sim038Message = string.Empty;
    private string sim039Message = string.Empty;
    private bool hasDuplicateReferences;
    private bool hasBlockingTransitionError;

    /// <summary>Gets the invalid-assignment remove command.</summary>
    public IRelayCommand<SimulationTransitionInvalidRowViewModel> RemoveInvalidReferenceCommand { get; private set; } = null!;

    /// <summary>Gets the validation SIM003 note.</summary>
    public string Sim003Message => sim003Message;

    /// <summary>Gets a value indicating whether the SIM003 note is present.</summary>
    public bool HasSim003Message => !string.IsNullOrWhiteSpace(Sim003Message);

    /// <summary>Gets the validation SIM038 note (KMC details only).</summary>
    public string Sim038Message => IsKmc ? sim038Message : string.Empty;

    /// <summary>Gets a value indicating whether the SIM038 note is present.</summary>
    public bool HasSim038Message => !string.IsNullOrWhiteSpace(Sim038Message);

    /// <summary>Gets the validation SIM039 note (KMC details only).</summary>
    public string Sim039Message => IsKmc ? sim039Message : string.Empty;

    /// <summary>Gets a value indicating whether the SIM039 note is present.</summary>
    public bool HasSim039Message => !string.IsNullOrWhiteSpace(Sim039Message);

    /// <summary>Gets the local no-transition warning text, or an empty string.</summary>
    public string NoTransitionsWarning => stagedTransitions.Count == 0
        ? "No transitions assigned — the simulation cannot be built until at least one transition is selected (SIM003)."
        : string.Empty;

    /// <summary>Gets a value indicating whether the local no-transition warning is present.</summary>
    public bool HasNoTransitionsWarning => stagedTransitions.Count == 0;

    /// <summary>Gets a value indicating whether the transition search field is shown.</summary>
    public bool HasTransitionSearch => TransitionOptions.Count > 10;

    /// <summary>Gets the transition match count announcement.</summary>
    public string TransitionMatchCountText => string.Create(
        CultureInfo.InvariantCulture,
        $"{VisibleTransitions.Count} of {TransitionOptions.Count} transition(s)");

    /// <summary>Gets a value indicating whether a duplicate reference is loaded.</summary>
    public bool HasDuplicateReferences => hasDuplicateReferences;

    /// <summary>Gets a value indicating whether an invalid transition reference blocks Apply.</summary>
    public bool HasBlockingTransitionError => hasBlockingTransitionError;

    /// <summary>Gets a value indicating whether any invalid reference row is present.</summary>
    public bool HasInvalidReferences => InvalidTransitionReferences.Count > 0;

    private void InitializeTransitionCommands()
    {
        RemoveInvalidReferenceCommand = new RelayCommand<SimulationTransitionInvalidRowViewModel>(
            row =>
            {
                if (row is not null)
                {
                    RemoveInvalidReference(row);
                }
            },
            _ => CanEditForm);
    }

    private void RefreshTransitions()
    {
        var previous = stagedTransitions.ToArray();
        var usages = ModelUsageIndex.Create(project);
        var matching = matchingTransitions().ToArray();
        TransitionOptions.Clear();
        foreach (var transition in matching)
        {
            var reference = transition.Reference;
            var chain = FindChain(transition.ChainId);
            var preview = transition.Reference.IsKinetic
                ? transitionPreview.TryCreatePreview(transition.Kinetic!, project, 1, 1, 1, out _)
                : transitionPreview.TryCreatePreview(transition.Metropolis!, project, 1, 1, 1, out _);
            var pathLength = transition.Reference.IsKinetic
                ? (transition.Kinetic!.ReferencePath.IsDefault ? 0 : transition.Kinetic.ReferencePath.Length)
                    .ToString(CultureInfo.InvariantCulture)
                : "2";
            var targetRef = transition.Reference.IsKinetic
                ? ModelObjectRef.KineticTransition(transition.Kinetic!.Id)
                : ModelObjectRef.MetropolisTransition(transition.Metropolis!.Id);
            var usage = usages.GetDependents(targetRef)
                .Count(static entry => entry.Kind == ModelUsageKind.Simulation);
            var isChecked = previous.Any(candidate => SameReference(candidate, reference));
            TransitionOptions.Add(new SimulationTransitionOptionViewModel(
                reference,
                transition.Name,
                chain is null ? "—" : $"{chain.Name} ({chain.Pattern})",
                pathLength,
                preview is null ? "—" : preview.ExpectedRuleCount.ToString(CultureInfo.InvariantCulture),
                usage,
                isChecked,
                OnTransitionToggled));
        }

        RefreshVisibleTransitions();
        RefreshInvalidReferences();
        OnPropertyChanged(nameof(HasTransitionSearch));
        OnPropertyChanged(nameof(NoTransitionsWarning));
        OnPropertyChanged(nameof(HasNoTransitionsWarning));
        OnPropertyChanged(nameof(HasBlockingTransitionError));
        Recompute();
    }

    private void RefreshVisibleTransitions()
    {
        var term = TransitionSearchText?.Trim() ?? string.Empty;
        IEnumerable<SimulationTransitionOptionViewModel> query = TransitionOptions;
        if (!string.IsNullOrEmpty(term))
        {
            query = query.Where(option =>
                option.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || option.Mechanism.Contains(term, StringComparison.OrdinalIgnoreCase)
                || option.ChainName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || option.Pattern.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        VisibleTransitions.Clear();
        foreach (var option in query)
        {
            VisibleTransitions.Add(option);
        }

        OnPropertyChanged(nameof(TransitionMatchCountText));
        OnPropertyChanged(nameof(HasTransitionSearch));
    }

    private void OnTransitionToggled(SimulationTransitionOptionViewModel option, bool isChecked)
    {
        if (!CanEditForm)
        {
            option.SetCheckedSilently(!isChecked);
            return;
        }

        if (isChecked)
        {
            if (!stagedTransitions.Any(candidate => SameReference(candidate, option.Reference)))
            {
                stagedTransitions.Add(option.Reference);
            }
        }
        else
        {
            stagedTransitions.RemoveAll(candidate => SameReference(candidate, option.Reference));
        }

        ApplyStagedChange();
    }

    private void SelectAllTransitions()
    {
        if (!CanEditForm)
        {
            return;
        }

        foreach (var option in VisibleTransitions)
        {
            if (!stagedTransitions.Any(candidate => SameReference(candidate, option.Reference)))
            {
                stagedTransitions.Add(option.Reference);
            }
        }

        ApplyStagedChange();
    }

    private void SelectNoneTransitions()
    {
        if (!CanEditForm)
        {
            return;
        }

        var visible = VisibleTransitions.Select(static option => option.Reference).ToArray();
        stagedTransitions.RemoveAll(candidate => visible.Any(reference => SameReference(candidate, reference)));
        ApplyStagedChange();
    }

    private void RemoveDuplicateTransitions()
    {
        if (!CanEditForm || !HasDuplicateReferences)
        {
            return;
        }

        var seen = new HashSet<(TransitionKind Kind, Guid Id)>();
        stagedTransitions = stagedTransitions
            .Where(candidate => seen.Add((candidate.Kind, candidate.Id)))
            .ToList();
        ApplyStagedChange();
    }

    private void RemoveInvalidReference(SimulationTransitionInvalidRowViewModel row)
    {
        if (!CanEditForm)
        {
            return;
        }

        if (row.IsDuplicate)
        {
            if (row.Reference is { } reference)
            {
                var seen = false;
                stagedTransitions = stagedTransitions
                    .Where(candidate =>
                    {
                        if (!SameReference(candidate, reference))
                        {
                            return true;
                        }

                        if (!seen)
                        {
                            seen = true;
                            return true;
                        }

                        return false;
                    })
                    .ToList();
            }
        }
        else
        {
            var index = stagedTransitions.FindIndex(candidate => SameReference(candidate, row.Reference));
            if (index >= 0)
            {
                stagedTransitions.RemoveAt(index);
            }
        }

        ApplyStagedChange();
    }

    private void ApplyStagedChange()
    {
        HasUncommittedChanges = true;
        foreach (var option in TransitionOptions)
        {
            option.SetCheckedSilently(stagedTransitions.Any(candidate => SameReference(candidate, option.Reference)));
        }

        RefreshInvalidReferences();
        OnPropertyChanged(nameof(StagedTransitions));
        OnPropertyChanged(nameof(NoTransitionsWarning));
        OnPropertyChanged(nameof(HasNoTransitionsWarning));
        OnPropertyChanged(nameof(HasBlockingTransitionError));
        Recompute();
    }

    private void RefreshInvalidReferences()
    {
        InvalidTransitionReferences.Clear();
        var expectedKind = kind == Core.Model.Simulations.SimulationKind.Kmc
            ? TransitionKind.Kinetic
            : TransitionKind.Metropolis;
        var knownKinetic = project.KineticTransitions.IsDefault
            ? new HashSet<Guid>()
            : project.KineticTransitions.Select(static transition => transition.Id.Value).ToHashSet();
        var knownMetropolis = project.MetropolisTransitions.IsDefault
            ? new HashSet<Guid>()
            : project.MetropolisTransitions.Select(static transition => transition.Id.Value).ToHashSet();
        var seen = new HashSet<(TransitionKind Kind, Guid Id)>();
        foreach (var reference in stagedTransitions)
        {
            var known = reference.IsKinetic
                ? knownKinetic.Contains(reference.Id)
                : knownMetropolis.Contains(reference.Id);
            var label = $"{ReferenceName(reference)} ({reference.Kind}: {reference.Id:D})";
            if (reference.Kind != expectedKind)
            {
                InvalidTransitionReferences.Add(new SimulationTransitionInvalidRowViewModel(
                    reference,
                    label,
                    "SIM002",
                    "Simulation references a transition of the wrong kind."));
            }
            else if (!known)
            {
                InvalidTransitionReferences.Add(new SimulationTransitionInvalidRowViewModel(
                    reference,
                    label,
                    "SIM001",
                    "Simulation references an unknown transition."));
            }
            else if (!seen.Add((reference.Kind, reference.Id)))
            {
                InvalidTransitionReferences.Add(new SimulationTransitionInvalidRowViewModel(
                    reference,
                    label,
                    "SIM022",
                    "Simulation references the same transition more than once.",
                    IsDuplicate: true));
            }
        }

        if (stagedTransitions.Count > 100)
        {
            InvalidTransitionReferences.Add(new SimulationTransitionInvalidRowViewModel(
                default,
                $"{stagedTransitions.Count} transitions",
                "SIM021",
                "Simulation references more than 100 transitions."));
        }

        hasDuplicateReferences = stagedTransitions
            .GroupBy(static reference => (reference.Kind, reference.Id))
            .Any(static group => group.Count() > 1);
        hasBlockingTransitionError = InvalidTransitionReferences.Count > 0;
        OnPropertyChanged(nameof(HasDuplicateReferences));
        OnPropertyChanged(nameof(HasInvalidReferences));
        OnPropertyChanged(nameof(HasBlockingTransitionError));
        RemoveDuplicatesCommand.NotifyCanExecuteChanged();
    }

    private IEnumerable<(TransitionRef Reference, string Name, TransitionChainId ChainId, KineticTransition? Kinetic, MetropolisTransition? Metropolis)> matchingTransitions()
    {
        if (kind == Core.Model.Simulations.SimulationKind.Kmc)
        {
            foreach (var transition in project.KineticTransitions.IsDefault
                         ? ImmutableArray<KineticTransition>.Empty
                         : project.KineticTransitions)
            {
                yield return (TransitionRef.From(transition.Id), transition.Name, transition.ChainId, transition, null);
            }
        }
        else
        {
            foreach (var transition in project.MetropolisTransitions.IsDefault
                         ? ImmutableArray<MetropolisTransition>.Empty
                         : project.MetropolisTransitions)
            {
                yield return (
                    TransitionRef.From(transition.Id),
                    transition.Name,
                    transition.ChainId,
                    null,
                    transition);
            }
        }
    }

    private TransitionChain? FindChain(TransitionChainId id) =>
        project.Chains.IsDefault
            ? null
            : project.Chains.FirstOrDefault(chain => chain.Id == id);

    private string ReferenceName(TransitionRef reference)
    {
        if (reference.IsKinetic)
        {
            var found = project.KineticTransitions.IsDefault
                ? null
                : project.KineticTransitions.FirstOrDefault(transition => transition.Id.Value == reference.Id);
            return found?.Name ?? "Unknown transition";
        }

        var other = project.MetropolisTransitions.IsDefault
            ? null
            : project.MetropolisTransitions.FirstOrDefault(transition => transition.Id.Value == reference.Id);
        return other?.Name ?? "Unknown transition";
    }

    private static bool SameReference(TransitionRef left, TransitionRef right) =>
        left.Kind == right.Kind && left.Id == right.Id;
    /// <summary>
    /// Shows the cross-editor dependency banner.
    /// </summary>
    public void ShowDependencyChanged()
    {
        DependencyChangedMessage =
            "A transition, site, or particle definition used by this simulation changed. Review the assignment and "
            + "compile the preview again.";
    }

    /// <summary>
    /// Clears the dependency banner.
    /// </summary>
    public void ClearDependencyChanged() => DependencyChangedMessage = string.Empty;

    /// <summary>
    /// Refreshes the transition-section validation notes from the shared validation state.
    /// </summary>
    /// <param name="diagnostics">The current validation diagnostics.</param>
    public void RefreshValidationNotes(ImmutableArray<Diagnostic> diagnostics)
    {
        var simulationId = ObjectId;
        sim003Message = diagnostics
            .Where(diagnostic => diagnostic.Code == "SIM003"
                && diagnostic.Path is { } path
                && path.Domain == ModelEditorDomains.Simulation
                && path.ObjectId == simulationId)
            .Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")
            .FirstOrDefault() ?? string.Empty;
        sim038Message = IsKmc
            ? diagnostics
                .Where(diagnostic => diagnostic.Code == "SIM038"
                    && diagnostic.Path is { } path
                    && path.Domain == ModelEditorDomains.Simulation
                    && path.ObjectId == simulationId)
                .Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")
                .FirstOrDefault() ?? string.Empty
            : string.Empty;
        sim039Message = IsKmc
            ? diagnostics
                .Where(diagnostic => diagnostic.Code == "SIM039"
                    && diagnostic.Path is { } path
                    && path.Domain == ModelEditorDomains.Model
                    && path.Property == "simulations")
                .Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")
                .FirstOrDefault() ?? string.Empty
            : string.Empty;
        OnPropertyChanged(nameof(Sim003Message));
        OnPropertyChanged(nameof(Sim038Message));
        OnPropertyChanged(nameof(Sim039Message));
        OnPropertyChanged(nameof(HasSim003Message));
        OnPropertyChanged(nameof(HasSim038Message));
        OnPropertyChanged(nameof(HasSim039Message));
        OnPropertyChanged(nameof(HasMissingMobileNote));
    }

}
