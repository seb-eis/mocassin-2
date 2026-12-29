// SPDX-License-Identifier: MIT

using Mocassin.Core.Geometry;
using Mocassin.Core.Model;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Tests.TestSupport;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.Symmetry.Tests.Transitions;

[Trait("Tier", "PR-fast")]
public sealed class TransitionPreviewTests
{
    private static readonly Fractional3 stableA = new(0.25, 0.25, 0.25);
    private static readonly Fractional3 unstablePoint = new(0.5, 0.25, 0.25);
    private static readonly Fractional3 stableB = new(0.75, 0.25, 0.25);

    [Fact]
    public void ValidKineticPreviewDescribesPathMatricesAndCounts()
    {
        var model = TransitionTestModels.CreateModel();
        var project = TransitionTestModels.CreateProject(
            TransitionTestModels.WithKineticPath(model, stableA, unstablePoint, stableB));
        var transition = project.Model.KineticTransitions[0];
        var service = new TransitionPreviewService();

        var preview = service.TryCreatePreview(transition, project, 2, 3, 4, out var diagnostics);

        Assert.Empty(diagnostics);
        Assert.NotNull(preview);
        Assert.Equal(TransitionRef.From(transition.Id), preview.Transition);
        Assert.Equal(2, preview.CellCountA);
        Assert.Equal(3, preview.CellCountB);
        Assert.Equal(4, preview.CellCountC);
        Assert.Equal(3, preview.ResolvedPath.Length);
        Assert.Single(preview.ExpandedPaths);
        Assert.Equal(3, preview.StateChangeMatrices.Length);
        Assert.Equal(16, preview.StateChangeMatrices[0].Length);
        Assert.Equal(4, preview.ExpectedRuleCount);
        Assert.Equal(
            [
                TransitionTestModels.Oxygen.Id,
                TransitionTestModels.Vacancy.Id,
                TransitionTestModels.Cerium.Id,
                ParticleId.Void,
            ],
            preview.ParticleOrder.ToArray());
        Assert.Equal(SiteStability.Unstable, preview.ResolvedPath[1].Stability);
        Assert.Equal(1, preview.StateChangeMatrices[1].Count(static value => value != 0));
        Assert.Equal(1, preview.StateChangeMatrices[1][(0 * preview.ParticleOrder.Length) + 3]);
    }

    [Fact]
    public void ValidMetropolisPreviewSupportsSameSiteExchange()
    {
        var model = TransitionTestModels.CreateModel();
        var site = TransitionTestModels.SiteId(TransitionTestModels.Site2);
        var project = TransitionTestModels.CreateProject(
            TransitionTestModels.WithMetropolisTransition(model, site, site));
        var transition = project.Model.MetropolisTransitions[0];
        var service = new TransitionPreviewService();

        var preview = service.TryCreatePreview(transition, project, 1, 1, 1, out var diagnostics);

        Assert.Empty(diagnostics);
        Assert.NotNull(preview);
        Assert.Equal(2, preview.ReferencePath.Length);
        Assert.Equal(preview.ReferencePath[0], preview.ReferencePath[1]);
        Assert.Single(preview.ExpandedPaths);
        Assert.Equal(2, preview.StateChangeMatrices.Length);
        Assert.Equal(4, preview.ExpectedRuleCount);
        Assert.All(preview.StateChangeMatrices, static matrix => Assert.Equal(16, matrix.Length));
    }

    [Fact]
    public void SingleStablePairKineticPreviewMirrorsBothDirectionsLikeExplicitPair()
    {
        var explicitProject = TransitionTestModels.CreateProject(
            TransitionTestModels.WithKineticPath(
                TransitionTestModels.CreateModel(),
                stableA,
                unstablePoint,
                stableB));
        var singleGroup = TransitionTestModels.StableGroup with
        {
            StateChangeIds = [TransitionTestModels.Forward.Id],
        };
        var singleModel = TransitionTestModels.CreateModel() with
        {
            StateChangeGroups = [singleGroup, TransitionTestModels.UnstableGroup],
        };
        var singleProject = TransitionTestModels.CreateProject(
            TransitionTestModels.WithKineticPath(singleModel, stableA, unstablePoint, stableB));
        var service = new TransitionPreviewService();

        var explicitPreview = service.TryCreatePreview(
            explicitProject.Model.KineticTransitions[0],
            explicitProject,
            1,
            1,
            1,
            out var explicitDiagnostics);
        var singlePreview = service.TryCreatePreview(
            singleProject.Model.KineticTransitions[0],
            singleProject,
            1,
            1,
            1,
            out var singleDiagnostics);

        Assert.Empty(explicitDiagnostics);
        Assert.Empty(singleDiagnostics);
        Assert.NotNull(explicitPreview);
        Assert.NotNull(singlePreview);
        Assert.Equal(explicitPreview.ExpectedRuleCount, singlePreview!.ExpectedRuleCount);
        Assert.Equal(4, singlePreview.ExpectedRuleCount);
        Assert.Equal(explicitPreview.StateChangeMatrices.Length, singlePreview.StateChangeMatrices.Length);
        for (var position = 0; position < explicitPreview.StateChangeMatrices.Length; position++)
        {
            Assert.Equal(
                explicitPreview.StateChangeMatrices[position].ToArray(),
                singlePreview.StateChangeMatrices[position].ToArray());
        }

        var oxygen = singlePreview.ParticleOrder.IndexOf(TransitionTestModels.Oxygen.Id);
        var vacancy = singlePreview.ParticleOrder.IndexOf(TransitionTestModels.Vacancy.Id);
        var size = singlePreview.ParticleOrder.Length;
        Assert.Equal(1, singlePreview.StateChangeMatrices[0][(oxygen * size) + vacancy]);
        Assert.Equal(1, singlePreview.StateChangeMatrices[0][(vacancy * size) + oxygen]);
        Assert.Equal(1, singlePreview.StateChangeMatrices[2][(oxygen * size) + vacancy]);
        Assert.Equal(1, singlePreview.StateChangeMatrices[2][(vacancy * size) + oxygen]);
        Assert.Equal(1, singlePreview.StateChangeMatrices[1].Count(static value => value != 0));
    }

    [Fact]
    public void SingleStablePairMetropolisPreviewMirrorsBothDirectionsLikeExplicitPair()
    {
        var site = TransitionTestModels.SiteId(TransitionTestModels.Site2);
        var explicitProject = TransitionTestModels.CreateProject(
            TransitionTestModels.WithMetropolisTransition(
                TransitionTestModels.CreateModel(),
                site,
                site));
        var singleGroup = TransitionTestModels.StableGroup with
        {
            StateChangeIds = [TransitionTestModels.Forward.Id],
        };
        var singleModel = TransitionTestModels.CreateModel() with
        {
            StateChangeGroups = [singleGroup, TransitionTestModels.UnstableGroup],
        };
        var singleProject = TransitionTestModels.CreateProject(
            TransitionTestModels.WithMetropolisTransition(singleModel, site, site));
        var service = new TransitionPreviewService();

        var explicitPreview = service.TryCreatePreview(
            explicitProject.Model.MetropolisTransitions[0],
            explicitProject,
            1,
            1,
            1,
            out var explicitDiagnostics);
        var singlePreview = service.TryCreatePreview(
            singleProject.Model.MetropolisTransitions[0],
            singleProject,
            1,
            1,
            1,
            out var singleDiagnostics);

        Assert.Empty(explicitDiagnostics);
        Assert.Empty(singleDiagnostics);
        Assert.NotNull(explicitPreview);
        Assert.NotNull(singlePreview);
        Assert.Equal(4, singlePreview!.ExpectedRuleCount);
        Assert.Equal(explicitPreview.ExpectedRuleCount, singlePreview.ExpectedRuleCount);
        for (var position = 0; position < explicitPreview.StateChangeMatrices.Length; position++)
        {
            Assert.Equal(
                explicitPreview.StateChangeMatrices[position].ToArray(),
                singlePreview.StateChangeMatrices[position].ToArray());
        }
    }

    [Fact]
    public void InvalidPathReturnsNullWithDiagnostics()
    {
        var model = TransitionTestModels.CreateModel();
        var project = TransitionTestModels.CreateProject(
            TransitionTestModels.WithKineticPath(model, stableA, new Fractional3(0.1, 0.1, 0.1), stableB));
        var transition = project.Model.KineticTransitions[0];
        var service = new TransitionPreviewService();

        var preview = service.TryCreatePreview(transition, project, 1, 1, 1, out var diagnostics);

        Assert.Null(preview);
        Assert.Contains(diagnostics, static diagnostic => diagnostic.Code == "TRN020");
    }

    [Fact]
    public void NonPositiveCellCountsAreProgrammerErrors()
    {
        var model = TransitionTestModels.CreateModel();
        var project = TransitionTestModels.CreateProject(
            TransitionTestModels.WithKineticPath(model, stableA, unstablePoint, stableB));
        var transition = project.Model.KineticTransitions[0];
        var service = new TransitionPreviewService();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => service.TryCreatePreview(transition, project, 0, 1, 1, out _));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => service.TryCreatePreview(transition, project, 1, -1, 1, out _));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => service.TryCreatePreview(transition, project, 1, 1, 0, out _));
    }

    [Fact]
    public void CacheSeparatesCellCountsAndReturnsSamePreviewOnHit()
    {
        var model = TransitionTestModels.CreateModel();
        var project = TransitionTestModels.CreateProject(
            TransitionTestModels.WithKineticPath(model, stableA, unstablePoint, stableB));
        var transition = project.Model.KineticTransitions[0];
        var service = new TransitionPreviewService(cacheCapacity: 8);

        var first = service.TryCreatePreview(transition, project, 1, 1, 1, out _);
        var second = service.TryCreatePreview(transition, project, 1, 1, 1, out _);
        var differentCounts = service.TryCreatePreview(transition, project, 2, 1, 1, out _);

        Assert.Same(first, second);
        Assert.Equal(1, first!.CellCountA);
        Assert.Equal(2, differentCounts!.CellCountA);
        Assert.NotSame(first, differentCounts);
    }

    [Fact]
    public void InvalidCoreDefinitionReturnsNullPreview()
    {
        var model = TransitionTestModels.CreateModel();
        var mixedGroup = new StateChangeGroup(
            StateChangeGroupId.New(),
            "Mixed roles",
            [TransitionTestModels.Forward.Id, TransitionTestModels.Unstable.Id]);
        var chain = TransitionTestModels.Migration3 with
        {
            GroupIds = [mixedGroup.Id, TransitionTestModels.UnstableGroup.Id, TransitionTestModels.StableGroup.Id],
        };
        var transition = TransitionTestModels.KineticTransitionWith(model, stableA, unstablePoint, stableB) with
        {
            ChainId = chain.Id,
        };
        var project = TransitionTestModels.CreateProject(model with
        {
            StateChangeGroups = [mixedGroup, TransitionTestModels.UnstableGroup, TransitionTestModels.StableGroup],
            Chains = [chain],
            KineticTransitions = [transition],
            MetropolisTransitions = [],
        });
        var service = new TransitionPreviewService();

        var preview = service.TryCreatePreview(transition, project, 1, 1, 1, out var diagnostics);

        Assert.Null(preview);
        Assert.Contains(diagnostics, static diagnostic => diagnostic.Code == "TRN025");
    }

    [Fact]
    public void DefaultInMemoryCollectionsDoNotThrow()
    {
        var project = TransitionTestModels.CreateProject(new ModelDefinition
        {
            Particles = default,
            ParticleSets = default,
            Structure = StructureModel.Default,
            StateChanges = default,
            StateChangeGroups = default,
            Chains = default,
            KineticTransitions = default,
            MetropolisTransitions = default,
        });
        var transition = new KineticTransition(
            KineticTransitionId.New(),
            "Default arrays",
            TransitionChainId.New(),
            default,
            ReverseTransitionId: null);
        var service = new TransitionPreviewService();

        var preview = service.TryCreatePreview(transition, project, 1, 1, 1, out var diagnostics);

        Assert.Null(preview);
        Assert.NotEmpty(diagnostics);
    }

    [Fact]
    public void CacheKeySeparatesStructureTransitionAndVersionComponents()
    {
        var model = TransitionTestModels.CreateModel();
        var project = TransitionTestModels.CreateProject(
            TransitionTestModels.WithKineticPath(model, stableA, unstablePoint, stableB));
        var reference = TransitionRef.From(project.Model.KineticTransitions[0].Id);
        var service = new TransitionPreviewService();
        var key = service.CreateCacheKey(project, reference, 1, 1, 1);

        var structureChanged = project with
        {
            Model = project.Model with
            {
                Structure = project.Model.Structure with { Name = "Changed structure" },
            },
        };
        var renamedStateChange = project.Model.StateChanges.Single(static item => item.Name == "O -> vacancy") with
        {
            Name = "Renamed state change",
        };
        var stateChanged = project with
        {
            Model = project.Model with
            {
                StateChanges = [renamedStateChange, .. project.Model.StateChanges.Skip(1)],
            },
        };
        var otherVersions = new TransitionPreviewService(
            versions: new SymmetryVersionInfo("symmetry-2", "catalog-x", "sha-x"));

        Assert.NotEqual(key, service.CreateCacheKey(structureChanged, reference, 1, 1, 1));
        Assert.NotEqual(key, service.CreateCacheKey(stateChanged, reference, 1, 1, 1));
        Assert.NotEqual(key, otherVersions.CreateCacheKey(project, reference, 1, 1, 1));
    }

    [Fact]
    public void NestedDefaultCollectionsDoNotThrow()
    {
        var model = TransitionTestModels.CreateModel();
        var group = TransitionTestModels.StableGroup with { StateChangeIds = default };
        var chain = TransitionTestModels.Migration3 with
        {
            GroupIds = [group.Id, TransitionTestModels.UnstableGroup.Id, TransitionTestModels.StableGroup.Id],
        };
        var transition = TransitionTestModels.KineticTransitionWith(model, stableA, unstablePoint, stableB) with
        {
            ChainId = chain.Id,
        };
        var project = TransitionTestModels.CreateProject(model with
        {
            StateChangeGroups = [group, TransitionTestModels.UnstableGroup],
            Chains = [chain],
            KineticTransitions = [transition],
            MetropolisTransitions = [],
        });
        var service = new TransitionPreviewService();

        var preview = service.TryCreatePreview(transition, project, 1, 1, 1, out var diagnostics);

        Assert.Null(preview);
        Assert.NotEmpty(diagnostics);
    }

    [Fact]
    public void UnrelatedInvalidDefinitionsDoNotBlockAValidTransitionPreview()
    {
        var model = TransitionTestModels.CreateModel();
        var unrelated = new StateChange(
            StateChangeId.New(),
            "Unrelated broken change",
            ParticleId.New(),
            ParticleId.New());
        var unrelatedGroup = new StateChangeGroup(
            StateChangeGroupId.New(),
            "Unrelated broken group",
            [unrelated.Id]);
        var project = TransitionTestModels.CreateProject(
            TransitionTestModels.WithKineticPath(model, stableA, unstablePoint, stableB) with
            {
                StateChanges = [.. model.StateChanges, unrelated],
                StateChangeGroups = [.. model.StateChangeGroups, unrelatedGroup],
            });
        var service = new TransitionPreviewService();

        var preview = service.TryCreatePreview(
            project.Model.KineticTransitions[0],
            project,
            1,
            1,
            1,
            out var diagnostics);

        Assert.NotNull(preview);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void PreviewServiceImplementsTheContract()
    {
        Assert.IsAssignableFrom<ITransitionPreviewService>(new TransitionPreviewService());
    }
}
