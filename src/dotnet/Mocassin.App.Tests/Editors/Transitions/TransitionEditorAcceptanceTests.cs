// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Transitions.Chains;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;
using Mocassin.App.ViewModels.Editors.Transitions.StateChanges;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// The end-to-end 24B acceptance path: author the ceria oxygen KMC migration from the transition-free ceria
/// project through the GUI editors, compare it by name/value to the transitions sample, and undo every edit.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class TransitionEditorAcceptanceTests
{
    [Fact]
    public async Task CeriaKmcMigrationCanBeAuthoredInTheGuiAndUndone()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "ceria", "ceria.mocprj");
        var expected = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        Assert.Empty(entry.Project.StateChanges);
        Assert.Empty(entry.Project.StateChangeGroups);
        Assert.Empty(entry.Project.Chains);
        Assert.Empty(entry.Project.KineticTransitions);

        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var vacancy = entry.Project.Particles.Single(particle => particle.Name == "Vacancy").Id;
        using var stateChanges = new StateChangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var vacancyChange = stateChanges.AddStateChange("O -> vacancy", oxygen, vacancy);
        var voidChange = stateChanges.AddStateChange("O -> void", oxygen, ParticleId.Void);
        Assert.NotNull(vacancyChange);
        Assert.NotNull(voidChange);

        using var groups = new StateChangeGroupEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var vacancyGroup = groups.MakeGroupFromSelection(
            "O vacancy",
            ImmutableArray.Create(vacancyChange!.Value.Value));
        var unstableGroup = groups.MakeGroupFromSelection(
            "O unstable",
            ImmutableArray.Create(voidChange!.Value.Value));
        Assert.NotNull(vacancyGroup);
        Assert.NotNull(unstableGroup);

        using var chains = new TransitionChainEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService());
        chains.AddCommand.Execute(null);
        var chain = Assert.IsType<TransitionChainDetailViewModel>(chains.Detail);
        chain.Name = "3-site migration";
        chain.SelectedPattern = TransitionPattern.Migration3;
        chain.AddPosition();
        var groupIds = new[] { vacancyGroup!.Value, unstableGroup!.Value, vacancyGroup.Value };
        for (var index = 0; index < groupIds.Length; index++)
        {
            chain.Positions[index].GroupPicker.Selected = chain.Positions[index].GroupPicker.FilteredOptions
                .Single(option => option.Value == groupIds[index]);
        }

        Assert.True(chain.CanApply);
        Assert.Equal(EditApplyOutcome.Applied, chain.Commit().Outcome);

        using var kinetic = new KineticTransitionEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());
        kinetic.AddCommand.Execute(null);
        var kmc = Assert.IsType<KineticTransitionDetailViewModel>(kinetic.Detail);
        kmc.Name = "O migration";
        kmc.AddPointCommand.Execute(null);
        kmc.AddPointCommand.Execute(null);
        kmc.AddPointCommand.Execute(null);
        var path = new[]
        {
            new Fractional3(0.25, 0.25, 0.25),
            new Fractional3(0.0, 0.25, 0.25),
            new Fractional3(0.25, 0.25, 0.75),
        };
        for (var index = 0; index < path.Length; index++)
        {
            kmc.Points[index].AText = path[index].A.ToString(System.Globalization.CultureInfo.InvariantCulture);
            kmc.Points[index].BText = path[index].B.ToString(System.Globalization.CultureInfo.InvariantCulture);
            kmc.Points[index].CText = path[index].C.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        Assert.Equal("96", kmc.Summary.ExpandedPathsText);
        Assert.Equal("384", kmc.Summary.ExpectedRulesText);
        Assert.Equal("OK", kmc.Summary.ValidationText);
        Assert.True(kmc.CanApply);
        Assert.Equal(EditApplyOutcome.Applied, kmc.Commit().Outcome);
        var authored = entry.Session.Project;

        var expectedModel = expected.Project.Model;
        Assert.Equal(
            expectedModel.StateChanges.Select(static change => (change.Name, change.DonorParticleId, change.AcceptorParticleId)),
            authored.Model.StateChanges.Select(static change => (change.Name, change.DonorParticleId, change.AcceptorParticleId)));
        Assert.Equal(
            expectedModel.StateChangeGroups.Select(group =>
                (group.Name, Members: group.StateChangeIds.Select(id => expectedModel.StateChanges.Single(change => change.Id == id).Name).ToArray())),
            authored.Model.StateChangeGroups.Select(group =>
                (group.Name, Members: group.StateChangeIds.Select(id => authored.Model.StateChanges.Single(change => change.Id == id).Name).ToArray())));
        Assert.Equal(
            expectedChainGroupNames(),
            authored.Model.Chains.Single().GroupIds.Select(id =>
                authored.Model.StateChangeGroups.Single(group => group.Id == id).Name).ToArray());
        var expectedChain = expectedModel.Chains.Single();
        var authoredChain = authored.Model.Chains.Single();
        Assert.Equal(expectedChain.Name, authoredChain.Name);
        Assert.Equal(expectedChain.Pattern, authoredChain.Pattern);
        Assert.Equal(expectedChain.GroupIds.Length, authoredChain.GroupIds.Length);
        Assert.Equal(expectedChain.Linkers.ToArray(), authoredChain.Linkers.ToArray());
        Assert.Equal(expectedChain.GeneratesReverse, authoredChain.GeneratesReverse);
        string[] expectedChainGroupNames() => expectedModel.Chains.Single().GroupIds
            .Select(id => expectedModel.StateChangeGroups.Single(group => group.Id == id).Name)
            .ToArray();

        var expectedTransition = expectedModel.KineticTransitions.Single();
        var authoredTransition = authored.Model.KineticTransitions.Single();
        Assert.Equal(expectedTransition.Name, authoredTransition.Name);
        Assert.Equal(expectedTransition.ReferencePath.ToArray(), authoredTransition.ReferencePath.ToArray());
        Assert.Null(authoredTransition.ReverseTransitionId);

        var preview = new TransitionPreviewService().TryCreatePreview(
            authoredTransition,
            authored,
            1,
            1,
            1,
            out _);
        Assert.NotNull(preview);
        Assert.Equal(3, preview!.ResolvedPath.Length);
        Assert.All(
            preview.StateChangeMatrices,
            matrix => Assert.Equal(
                preview.ParticleOrder.Length * preview.ParticleOrder.Length,
                matrix.Length));

        while (entry.Session.EditCoordinator.CanUndo)
        {
            Assert.True(entry.Session.EditCoordinator.Undo());
        }

        Assert.Empty(entry.Session.Project.StateChanges);
        Assert.Empty(entry.Session.Project.StateChangeGroups);
        Assert.Empty(entry.Session.Project.Chains);
        Assert.Empty(entry.Session.Project.KineticTransitions);
    }
}
