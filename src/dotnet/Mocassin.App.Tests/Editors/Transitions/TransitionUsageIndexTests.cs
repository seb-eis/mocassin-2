// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Usage;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// Pins the transition-graph edges added by 24B slice 1: group to state change, chain to group, transition to
/// chain, the reverse link, and the real kinetic/Metropolis navigation domains.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class TransitionUsageIndexTests
{
    [Fact]
    public async Task GroupChainAndTransitionEdgesPointAtTheirDirectOwner()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var stateChange = entry.Project.StateChanges.Single(candidate => candidate.Name == "O -> vacancy");
        var group = entry.Project.StateChangeGroups.Single(candidate => candidate.Name == "O vacancy");
        var chain = entry.Project.Chains.Single();
        var transition = entry.Project.KineticTransitions.Single();
        var index = ModelUsageIndex.Create(entry.Project);

        Assert.Contains(
            index.GetDependents(ModelObjectRef.StateChange(stateChange.Id)),
            usage => usage.Kind == ModelUsageKind.StateChangeGroup
                && usage.Reference.ObjectId == group.Id.Value);
        Assert.Contains(
            index.GetDependents(ModelObjectRef.StateChangeGroup(group.Id)),
            usage => usage.Kind == ModelUsageKind.TransitionChain
                && usage.Reference.ObjectId == chain.Id.Value);
        Assert.Contains(
            index.GetDependents(ModelObjectRef.TransitionChain(chain.Id)),
            usage => usage.Kind == ModelUsageKind.Transition
                && usage.Reference.ObjectId == transition.Id.Value
                && usage.Reference.Domain == ModelEditorDomains.KineticTransition);
    }

    [Fact]
    public async Task TheTransitiveGraphListsGroupsChainsTransitionsAndReverseLinks()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "vehicle5.mocprj");
        var forward = entry.Project.KineticTransitions.Single(candidate => candidate.Name == "Vehicle forward");
        var reverse = entry.Project.KineticTransitions.Single(candidate => candidate.Name == "Vehicle reverse");
        var stateChange = entry.Project.StateChanges.Single(candidate => candidate.Name == "A -> vacancy");
        var index = ModelUsageIndex.Create(entry.Project);

        Assert.Contains(
            index.GetDependents(ModelObjectRef.KineticTransition(reverse.Id)),
            usage => usage.Reference.ObjectId == forward.Id.Value
                && usage.Reference.Domain == ModelEditorDomains.KineticTransition);
        Assert.Contains(
            index.GetDependents(ModelObjectRef.KineticTransition(forward.Id)),
            usage => usage.Reference.ObjectId == reverse.Id.Value);

        var cascade = index.GetTransitiveDependents(ModelObjectRef.StateChange(stateChange.Id));
        Assert.Contains(cascade, usage => usage.Kind == ModelUsageKind.StateChangeGroup);
        Assert.Contains(cascade, usage => usage.Kind == ModelUsageKind.TransitionChain);
        Assert.Contains(cascade, usage => usage.Kind == ModelUsageKind.Transition);
        Assert.Contains(cascade, usage => usage.Reference.ObjectId == forward.Id.Value);
        Assert.Contains(cascade, usage => usage.Reference.ObjectId == reverse.Id.Value);
    }

    [Fact]
    public async Task MetropolisSiteAndTransitionEntriesUseTheRealMetropolisDomain()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
        var transition = entry.Project.MetropolisTransitions.Single();
        var index = ModelUsageIndex.Create(entry.Project);

        Assert.Contains(
            index.GetDependents(ModelObjectRef.CellSite(transition.SiteAId)),
            usage => usage.Kind == ModelUsageKind.Transition
                && usage.Reference.ObjectId == transition.Id.Value
                && usage.Reference.Domain == ModelEditorDomains.MetropolisTransition);
        Assert.Contains(
            index.GetDependents(ModelObjectRef.TransitionChain(transition.ChainId)),
            usage => usage.Kind == ModelUsageKind.Transition
                && usage.Reference.Domain == ModelEditorDomains.MetropolisTransition);
    }

    [Fact]
    public async Task UnrelatedStateChangesDoNotAppearInTheGraph()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var change = entry.Project.StateChanges.Single(candidate => candidate.Name == "O -> vacancy");
        var index = ModelUsageIndex.Create(entry.Project);

        var cascade = index.GetTransitiveDependents(ModelObjectRef.StateChange(change.Id));

        Assert.DoesNotContain(cascade, usage => usage.Kind == ModelUsageKind.ParticleSet);
        Assert.All(cascade, usage => Assert.NotEqual(ModelUsageKind.ParticleSet, usage.Kind));
    }
}
