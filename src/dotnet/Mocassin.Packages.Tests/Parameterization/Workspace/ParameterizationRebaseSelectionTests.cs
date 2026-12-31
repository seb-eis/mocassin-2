// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Compilation.Compiler;
using Mocassin.Core.Model;
using Mocassin.Packages.Parameterization;

namespace Mocassin.Packages.Tests.Parameterization.Workspace;

/// <summary>
/// Pins the additive per-item nearest-geometry selection on the rebase options and builder.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationRebaseSelectionTests
{
    [Fact]
    public async Task DefaultNullSelectionCopiesEveryUniqueNearestMatch()
    {
        var (changedProject, changedModel, template, diff) = await CreateNearestScenarioAsync();
        var service = new ParameterizationService();

        var rebase = service.Rebase(
            changedProject,
            changedModel,
            template,
            new ParameterizationRebaseOptions
            {
                Strategy = ParameterizationRebaseStrategy.NearestGeometry,
                NearestDistanceToleranceFm = 5000,
            });

        var unique = rebase.Report.DescriptorMatchDetails;
        Assert.NotEmpty(unique);
        Assert.Equal(unique.Length, rebase.Report.DescriptorMatches);
        Assert.Equal(diff.Matched.Length + unique.Length, rebase.Report.CopiedValues);
        Assert.Equal(diff.Added.Length - unique.Length, rebase.Report.DefaultedValues);
        Assert.Equal(diff.Removed.Length - unique.Length, rebase.Report.DroppedValues);
    }

    [Fact]
    public async Task SelectedNearestSubsetCopiesOnlyChosenMatchesAndDropsOthers()
    {
        var (changedProject, changedModel, template, diff) = await CreateNearestScenarioAsync();
        var service = new ParameterizationService();
        var all = service.Rebase(
            changedProject,
            changedModel,
            template,
            new ParameterizationRebaseOptions
            {
                Strategy = ParameterizationRebaseStrategy.NearestGeometry,
                NearestDistanceToleranceFm = 5000,
            });
        Assert.True(all.Report.DescriptorMatchDetails.Length >= 2);
        var chosen = all.Report.DescriptorMatchDetails[0];
        var selection = new[] { chosen }
            .Select(static item => new ParameterizationDescriptorMatchKey(item.RemovedKey, item.AddedKey))
            .ToImmutableHashSet();

        var rebase = service.Rebase(
            changedProject,
            changedModel,
            template,
            new ParameterizationRebaseOptions
            {
                Strategy = ParameterizationRebaseStrategy.NearestGeometry,
                NearestDistanceToleranceFm = 5000,
                DescriptorMatchSelection = selection,
            });

        var detail = Assert.Single(rebase.Report.DescriptorMatchDetails);
        Assert.Equal(chosen.RemovedKey, detail.RemovedKey);
        Assert.Equal(chosen.AddedKey, detail.AddedKey);
        Assert.Equal(1, rebase.Report.DescriptorMatches);
        Assert.Equal(diff.Matched.Length + 1, rebase.Report.CopiedValues);
        Assert.Equal(diff.Added.Length - 1, rebase.Report.DefaultedValues);
        Assert.Equal(diff.Removed.Length - 1, rebase.Report.DroppedValues);
    }

    [Fact]
    public async Task EmptySelectionCopiesNoNearestMatchesAndReportsDefaults()
    {
        var (changedProject, changedModel, template, diff) = await CreateNearestScenarioAsync();
        var service = new ParameterizationService();

        var rebase = service.Rebase(
            changedProject,
            changedModel,
            template,
            new ParameterizationRebaseOptions
            {
                Strategy = ParameterizationRebaseStrategy.NearestGeometry,
                NearestDistanceToleranceFm = 5000,
                DescriptorMatchSelection = ImmutableHashSet<ParameterizationDescriptorMatchKey>.Empty,
            });

        Assert.Equal(0, rebase.Report.DescriptorMatches);
        Assert.Empty(rebase.Report.DescriptorMatchDetails);
        Assert.Equal(diff.Matched.Length, rebase.Report.CopiedValues);
        Assert.Equal(diff.Added.Length, rebase.Report.DefaultedValues);
        Assert.Equal(diff.Removed.Length, rebase.Report.DroppedValues);
    }

    [Fact]
    public async Task UnknownSelectionKeysMatchNothingAndReportCountsStayConsistent()
    {
        var (changedProject, changedModel, template, diff) = await CreateNearestScenarioAsync();
        var service = new ParameterizationService();
        var all = service.Rebase(
            changedProject,
            changedModel,
            template,
            new ParameterizationRebaseOptions
            {
                Strategy = ParameterizationRebaseStrategy.NearestGeometry,
                NearestDistanceToleranceFm = 5000,
            });
        var known = all.Report.DescriptorMatchDetails[0];
        var unknown = new ParameterizationDescriptorMatchKey(
            known.RemovedKey with { EntryId = "unknown-removed" },
            known.AddedKey with { EntryId = "unknown-added" });

        var rebase = service.Rebase(
            changedProject,
            changedModel,
            template,
            new ParameterizationRebaseOptions
            {
                Strategy = ParameterizationRebaseStrategy.NearestGeometry,
                NearestDistanceToleranceFm = 5000,
                DescriptorMatchSelection = ImmutableHashSet.Create(unknown),
            });

        Assert.Equal(0, rebase.Report.DescriptorMatches);
        Assert.Empty(rebase.Report.DescriptorMatchDetails);
        Assert.Equal(diff.Matched.Length, rebase.Report.CopiedValues);
        Assert.Equal(diff.Added.Length, rebase.Report.DefaultedValues);
        Assert.Equal(diff.Removed.Length, rebase.Report.DroppedValues);
    }

    [Fact]
    public async Task AmbiguousNearestCandidatesNeverCopyAndAreCounted()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.BariumZirconate);
        var template = ParameterizationTestSupport.WithAllExplicitValues(
            ParameterizationTestSupport.CreateTemplate(project, model),
            model);
        var changedProject = ParameterizationTestSupport.ChangeCellParameters(project, 0.05);
        var changedModel = ParameterizationTestSupport.Compile(changedProject);
        var service = new ParameterizationService();
        var diff = service.Diff(changedProject, changedModel, template);
        var removedPairs = diff.Removed.Count(static entry =>
            entry.Key.Kind is ParameterizationValueKind.StablePair or ParameterizationValueKind.UnstablePair);
        Assert.True(removedPairs > 0);

        var rebase = service.Rebase(
            changedProject,
            changedModel,
            template,
            new ParameterizationRebaseOptions
            {
                Strategy = ParameterizationRebaseStrategy.NearestGeometry,
                NearestDistanceToleranceFm = 100000,
            });

        Assert.True(rebase.Report.AmbiguousMatches > 0);
        Assert.Equal(rebase.Report.DescriptorMatches, rebase.Report.DescriptorMatchDetails.Length);
        Assert.Equal(diff.Matched.Length + rebase.Report.DescriptorMatches, rebase.Report.CopiedValues);
        Assert.Equal(diff.Added.Length - rebase.Report.DescriptorMatches, rebase.Report.DefaultedValues);
        Assert.Equal(diff.Removed.Length - rebase.Report.DescriptorMatches, rebase.Report.DroppedValues);
        Assert.All(
            rebase.Template.StablePairSets.Where(static set => set.CenterSiteId == set.PartnerSiteId),
            static set => Assert.Empty(set.Entries));
    }

    private static async Task<(
        Mocassin.Core.Project.Project Project,
        CompiledModel Model,
        ParameterizationTemplate Template,
        ParameterizationDiff Diff)> CreateNearestScenarioAsync()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.Vehicle5);
        var template = ParameterizationTestSupport.WithAllExplicitValues(
            ParameterizationTestSupport.CreateTemplate(project, model),
            model);
        var changedProject = ParameterizationTestSupport.ChangeCellParameters(project, 0.05);
        var changedModel = ParameterizationTestSupport.Compile(changedProject);
        var service = new ParameterizationService();
        var diff = service.Diff(changedProject, changedModel, template);
        return (changedProject, changedModel, template, diff);
    }
}
