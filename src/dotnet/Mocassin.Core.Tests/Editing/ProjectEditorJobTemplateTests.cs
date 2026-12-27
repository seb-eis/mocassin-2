// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;
using Mocassin.Core.Tests.TestSupport;

namespace Mocassin.Core.Tests.Editing;

[Trait("Tier", "PR-fast")]
public sealed class ProjectEditorJobTemplateTests
{
    [Fact]
    public void AddJobTemplateAddsAValidTemplateAndRejectsInvalidTemplatesWithJobDiagnostics()
    {
        var editor = new ProjectEditor();
        var project = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var template = CreateValidTemplate("Valid template", "collection-1");

        var added = editor.AddJobTemplate(project, template);

        Assert.True(added.IsSuccess);
        Assert.Contains(added.Project.JobTemplates, candidate => candidate.Id == template.Id);
        Assert.Single(added.Project.JobTemplates);
        Assert.NotNull(added.Change);

        var invalid = new JobTemplate(JobTemplateId.New(), "Invalid template")
        {
            Collections = [],
        };
        var rejected = editor.AddJobTemplate(project, invalid);

        Assert.False(rejected.IsSuccess);
        Assert.Same(project, rejected.Project);
        Assert.Contains(rejected.Diagnostics, diagnostic => diagnostic.Code == "JOB001");
    }

    [Fact]
    public void AddJobTemplateRejectsTheTemplateCapAndDoesNotMutateOnFailure()
    {
        var editor = new ProjectEditor();
        var baseProject = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var templates = ImmutableArray.CreateBuilder<JobTemplate>();
        for (var index = 0; index < 100; index++)
        {
            templates.Add(CreateValidTemplate($"Template {index + 1}", $"collection-{index}"));
        }

        var project = baseProject with { JobTemplates = templates.ToImmutable() };
        var extra = CreateValidTemplate("Extra template", "extra-collection");
        var undoProject = project;

        var result = editor.AddJobTemplate(project, extra);

        Assert.False(result.IsSuccess);
        Assert.Same(undoProject, result.Project);
        Assert.Equal(100, result.Project.JobTemplates.Length);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "JOB020");
    }


    [Fact]
    public void UpdateJobTemplateSameValueIsNoOpAndInvalidLeavesProjectUndoUntouched()
    {
        var editor = new ProjectEditor();
        var project = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var template = CreateValidTemplate("Original", "collection-1");
        var added = editor.AddJobTemplate(project, template);
        Assert.True(added.IsSuccess);

        var same = editor.UpdateJobTemplate(added.Project, template);
        Assert.True(same.IsSuccess);
        Assert.Null(same.Change);
        Assert.Same(added.Project, same.Project);

        var invalid = editor.UpdateJobTemplate(added.Project, template with { Collections = [] });
        Assert.False(invalid.IsSuccess);
        Assert.Same(added.Project, invalid.Project);
    }

    [Fact]
    public void UpdateRemovePreserveCanonicalDopingPriorityAndExtensionsOnWrite()
    {
        var editor = new ProjectEditor();
        var project = LatticeTestModels.CreateProject(LatticeTestModels.CreateLatticeModel());
        var simulation = new Mocassin.Core.Model.Simulations.KineticSimulation
        {
            Id = SimulationTestModels.KineticId,
            Name = "KMC",
            TransitionIds = [],
        };
        project = project with { Model = project.Model with { Simulations = [simulation] } };
        var extensions = ImmutableArray.Create(
            new JobExtension("zeta", System.Text.Json.JsonElement.Parse("{\"b\":1,\"a\":2}")),
            new JobExtension("alpha", System.Text.Json.JsonElement.Parse("{\"z\":1}")));
        var config = new JobConfig(
            JobConfigId.New(),
            "Default",
            new LatticeRequest(10, 10, 10),
            Overrides: new JobSettings { Extensions = extensions },
            Dopings:
            [
                new DopingValue(LatticeTestModels.IsovalentDoping.Id, 0.2),
                new DopingValue(LatticeTestModels.CeriaReductionDoping.Id, 0.1),
            ]);
        var template = new JobTemplate(JobTemplateId.New(), "Ordering")
        {
            Collections =
            [
                new JobCollection(JobCollectionId.New(), "Default", simulation.Id, Configs: [config]),
            ],
        };

        var added = editor.AddJobTemplate(project, template with
        {
            Collections = [template.Collections!.Value[0] with { Configs = [config with { Dopings = [], Overrides = null }] }],
        });
        Assert.True(added.IsSuccess, string.Join(" | ", added.Diagnostics.Select(static d => $"{d.Code}: {d.Message}")));
        var updated = editor.UpdateJobTemplate(added.Project, template);
        Assert.True(updated.IsSuccess, string.Join(" | ", updated.Diagnostics.Select(static d => $"{d.Code}: {d.Message}")));
        var reloaded = ProjectJson.Deserialize(ProjectJson.SerializeToUtf8Bytes(updated.Project, indented: false));
        var canonical = Assert.Single(reloaded.JobTemplates);
        var canonicalConfig = canonical.Collections!.Value[0].Configs!.Value[0];
        Assert.Equal(
            [LatticeTestModels.CeriaReductionDoping.Id, LatticeTestModels.IsovalentDoping.Id],
            canonicalConfig.Dopings!.Value.Select(static doping => doping.DopingId).ToArray());
        Assert.Equal(
            ["alpha", "zeta"],
            canonicalConfig.Overrides!.Extensions!.Value.Select(static extension => extension.Id).ToArray());
        var removed = editor.RemoveJobTemplate(reloaded, canonical.Id);
        Assert.True(removed.IsSuccess);
        Assert.Empty(removed.Project.JobTemplates);
    }

    [Fact]
    public void RemoveJobTemplatesValidatesArgumentsAndUnknownIdsWithoutMutation()
    {
        var editor = new ProjectEditor();
        var project = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var template = CreateValidTemplate("Template", "collection");
        var loaded = project with { JobTemplates = [template] };

        Assert.Throws<ArgumentException>(() => editor.RemoveJobTemplates(loaded, default));
        Assert.Throws<ArgumentException>(() => editor.RemoveJobTemplates(loaded, []));
        Assert.Throws<ArgumentException>(() => editor.RemoveJobTemplates(loaded, [template.Id, template.Id]));
        var unknown = editor.RemoveJobTemplates(loaded, [JobTemplateId.New()]);
        Assert.False(unknown.IsSuccess);
        Assert.Same(loaded, unknown.Project);
        Assert.Contains(unknown.Diagnostics, static diagnostic => diagnostic.Code == "PROJ010");
    }

    [Fact]
    public void UpdateJobTemplateReplacesExistingAndRejectsUnknownOrInvalidCandidates()
    {
        var editor = new ProjectEditor();
        var project = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var template = CreateValidTemplate("Original", "collection-1");
        var added = editor.AddJobTemplate(project, template);
        Assert.True(added.IsSuccess);
        var renamed = template with { Name = "Renamed" };

        var updated = editor.UpdateJobTemplate(added.Project, renamed);

        Assert.True(updated.IsSuccess, string.Join(" | ", updated.Diagnostics.Select(static d => $"{d.Code}: {d.Message}")));
        Assert.NotNull(updated.Change);
        Assert.Equal("Renamed", Assert.Single(updated.Project.JobTemplates).Name);
        Assert.True(editor.UpdateJobTemplate(updated.Project, renamed).Change is null);
        var unknown = editor.UpdateJobTemplate(
            updated.Project,
            renamed with { Id = JobTemplateId.New() });
        Assert.False(unknown.IsSuccess);
        Assert.Contains(unknown.Diagnostics, diagnostic => diagnostic.Code == "PROJ010");
        var invalid = editor.UpdateJobTemplate(updated.Project, renamed with { Collections = [] });
        Assert.False(invalid.IsSuccess);
        Assert.Contains(invalid.Diagnostics, diagnostic => diagnostic.Code == "JOB001");
        Assert.Same(updated.Project, invalid.Project);
    }

    [Fact]
    public void RemoveJobTemplateRemovesUnreferencedAndCoreRejectsDanglingBuildTemplateReference()
    {
        var editor = new ProjectEditor();
        var project = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var template = CreateValidTemplate("Removable", "collection-1");
        var added = editor.AddJobTemplate(project, template);
        Assert.True(added.IsSuccess);

        var removed = editor.RemoveJobTemplate(added.Project, template.Id);
        Assert.True(removed.IsSuccess);
        Assert.Empty(removed.Project.JobTemplates);
        Assert.Contains(
            editor.RemoveJobTemplate(removed.Project, template.Id).Diagnostics,
            diagnostic => diagnostic.Code == "PROJ010");

        var parameterization = ParameterizationTestModels.CreateEmptyTemplate();
        var referenced = added.Project with
        {
            Parameterizations = [parameterization],
            BuildTemplates =
            [
                new Mocassin.Core.Model.BuildTemplate(
                    BuildTemplateId.New(),
                    "Build",
                    template.Id,
                    parameterization.Id,
                    "out"),
            ],
        };
        var blocked = editor.RemoveJobTemplate(referenced, template.Id);
        Assert.False(blocked.IsSuccess);
        Assert.Contains(blocked.Diagnostics, diagnostic => diagnostic.Code == "PROJ010");
        Assert.Same(referenced, blocked.Project);
    }

    [Fact]
    public void UpdateJobTemplateRejectsMultiNodePartialRepairWhileAnotherErrorRemains()
    {
        var editor = new ProjectEditor();
        var project = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var invalid = CreateMultiNodeInvalidTemplate("Invalid", "duplicate", "duplicate");
        var added = editor.AddJobTemplate(project, invalid);
        Assert.False(added.IsSuccess);
        var loaded = project with { JobTemplates = [invalid] };
        var partial = invalid with
        {
            Collections =
            [
                invalid.Collections!.Value[0] with { Name = "fixed-name" },
                invalid.Collections!.Value[1],
            ],
        };

        var rejected = editor.UpdateJobTemplate(loaded, partial);

        Assert.False(rejected.IsSuccess);
        Assert.Contains(rejected.Diagnostics, diagnostic => diagnostic.Code == "JOB004");
        Assert.Same(loaded, rejected.Project);
        var repaired = editor.UpdateJobTemplate(loaded, MakeMultiNodeInvalidValid(invalid));
        Assert.True(repaired.IsSuccess);
        Assert.Equal("Recovered", Assert.Single(repaired.Project.JobTemplates).Name);
    }

    [Fact]
    public void RemoveJobTemplatesBatchRemovesMultipleInvalidTemplatesInOneUndoAndRejectsResidualError()
    {
        var editor = new ProjectEditor();
        var project = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var first = new JobTemplate(JobTemplateId.New(), "First invalid") { Collections = [] };
        var second = new JobTemplate(JobTemplateId.New(), "Second invalid") { Collections = [] };
        var loaded = project with { JobTemplates = [first, second] };

        var residual = editor.RemoveJobTemplates(loaded, [first.Id]);
        Assert.False(residual.IsSuccess);
        Assert.Contains(residual.Diagnostics, diagnostic => diagnostic.Code == "JOB001");
        Assert.Same(loaded, residual.Project);

        var batch = editor.RemoveJobTemplates(loaded, [first.Id, second.Id]);
        Assert.True(batch.IsSuccess);
        Assert.Empty(batch.Project.JobTemplates);
        Assert.NotNull(batch.Change);
        Assert.Throws<ArgumentException>(() => editor.RemoveJobTemplates(loaded, default));
        Assert.Throws<ArgumentException>(() => editor.RemoveJobTemplates(loaded, [first.Id, first.Id]));
        Assert.Contains(
            editor.RemoveJobTemplates(loaded, [JobTemplateId.New()]).Diagnostics,
            diagnostic => diagnostic.Code == "PROJ010");
    }

    [Fact]
    public void RecoverJobTemplatesAppliesUpdatesAndRemovalsAtomicallyInOneUndo()
    {
        var editor = new ProjectEditor();
        var project = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var invalid = CreateMultiNodeInvalidTemplate("Recover me", "duplicate", "duplicate");
        var removable = new JobTemplate(JobTemplateId.New(), "Remove me") { Collections = [] };
        var loaded = project with { JobTemplates = [invalid, removable] };
        var repaired = MakeMultiNodeInvalidValid(invalid);

        var result = editor.RecoverJobTemplates(loaded, [repaired], [removable.Id]);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Change);
        var template = Assert.Single(result.Project.JobTemplates);
        Assert.Equal(invalid.Id, template.Id);
        Assert.Equal("Recovered", template.Name);
    }

    [Fact]
    public void RecoverJobTemplatesReplacesTemplatesInPlacePreservesOrderAndUndoesOnce()
    {
        var editor = new ProjectEditor();
        var project = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var first = CreateValidTemplate("First", "alpha");
        var second = CreateValidTemplate("Second", "beta");
        var ordered = project with { JobTemplates = [first, second] };
        var updated = second with { Name = "Second renamed" };

        var result = editor.RecoverJobTemplates(ordered, [updated], []);
        Assert.True(result.IsSuccess);
        Assert.Equal(first.Id, result.Project.JobTemplates[0].Id);
        Assert.Equal(second.Id, result.Project.JobTemplates[1].Id);
        Assert.Equal("Second renamed", result.Project.JobTemplates[1].Name);
        var defaultUpdates = editor.RecoverJobTemplates(ordered, default, [second.Id]);
        Assert.True(defaultUpdates.IsSuccess);
        Assert.Equal(first.Id, Assert.Single(defaultUpdates.Project.JobTemplates).Id);
        var defaultRemovals = editor.RecoverJobTemplates(ordered, [updated], default);
        Assert.True(defaultRemovals.IsSuccess);
        Assert.Equal(2, defaultRemovals.Project.JobTemplates.Length);
    }

    [Fact]
    public void RecoverJobTemplatesRejectsResidualUnrelatedErrorAndLeavesProjectUndoUntouched()
    {
        var editor = new ProjectEditor();
        var baseProject = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var valid = CreateValidTemplate("Valid", "collection");
        var loaded = baseProject with
        {
            JobTemplates = [valid],
            Metadata = baseProject.Metadata with { Name = string.Empty },
        };
        var updated = valid with { Name = "Changed" };

        var rejected = editor.RecoverJobTemplates(loaded, [updated], []);

        Assert.False(rejected.IsSuccess);
        Assert.Contains(rejected.Diagnostics, diagnostic =>
            diagnostic.Code == "PROJ020" &&
            diagnostic.Path is not null && diagnostic.Path.Domain == "project");
        Assert.Same(loaded, rejected.Project);
        Assert.Equal("Valid", Assert.Single(loaded.JobTemplates).Name);
    }

    [Fact]
    public void RecoverJobTemplatesPreservesNullEntriesAndDoesNotBypassProjectValidation()
    {
        var editor = new ProjectEditor();
        var project = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var valid = CreateValidTemplate("Valid", "collection");
        var loaded = project with { JobTemplates = [valid, null!] };
        var updated = valid with { Name = "Renamed" };

        var updatedResult = editor.RecoverJobTemplates(loaded, [updated], []);
        Assert.False(updatedResult.IsSuccess);
        Assert.Contains(updatedResult.Diagnostics, diagnostic =>
            diagnostic.Code == "PROJ002" &&
            diagnostic.Path is not null && diagnostic.Path.Domain == "jobTemplate" && diagnostic.Path.ObjectId == Guid.Empty);
        Assert.Same(loaded, updatedResult.Project);
        Assert.Equal(2, updatedResult.Project.JobTemplates.Length);

        var removeResult = editor.RecoverJobTemplates(loaded, default, [valid.Id]);
        Assert.False(removeResult.IsSuccess);
        Assert.Contains(removeResult.Diagnostics, static diagnostic => diagnostic.Code == "PROJ002");
        Assert.Same(loaded, removeResult.Project);
    }

    [Fact]
    public void RecoverJobTemplatesValidatesDisjointDuplicateAndUnknownIds()
    {
        var editor = new ProjectEditor();
        var project = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var template = CreateValidTemplate("Template", "collection");
        var loaded = project with { JobTemplates = [template] };

        Assert.Throws<ArgumentException>(() => editor.RecoverJobTemplates(loaded, default, default));
        Assert.Throws<ArgumentException>(() => editor.RecoverJobTemplates(loaded, [], default));
        Assert.Throws<ArgumentException>(() => editor.RecoverJobTemplates(loaded, default, []));
        Assert.Throws<ArgumentException>(() => editor.RecoverJobTemplates(loaded, [template, template], default));
        Assert.Throws<ArgumentException>(() => editor.RecoverJobTemplates(loaded, [null!], default));
        Assert.Throws<ArgumentException>(() => editor.RecoverJobTemplates(loaded, default, [template.Id, template.Id]));
        var overlap = editor.RecoverJobTemplates(loaded, [template], [template.Id]);
        Assert.False(overlap.IsSuccess);
        Assert.Contains(overlap.Diagnostics, diagnostic => diagnostic.Code == "PROJ020");
        var unknown = editor.RecoverJobTemplates(loaded, [template with { Id = JobTemplateId.New() }], default);
        Assert.False(unknown.IsSuccess);
        Assert.Contains(unknown.Diagnostics, diagnostic => diagnostic.Code == "PROJ010");
    }

    private static JobTemplate CreateMultiNodeInvalidTemplate(
        string name,
        string firstCollection,
        string secondCollection) =>
        new(JobTemplateId.New(), name)
        {
            Collections =
            [
                new JobCollection(
                    JobCollectionId.New(),
                    firstCollection,
                    SimulationTestModels.KineticId,
                    Configs:
                    [
                        new JobConfig(JobConfigId.New(), "bad", new LatticeRequest(0, 10, 10)),
                    ]),
                new JobCollection(
                    JobCollectionId.New(),
                    secondCollection,
                    SimulationTestModels.KineticId,
                    Configs:
                    [
                        new JobConfig(JobConfigId.New(), "ok", new LatticeRequest(10, 10, 10)),
                    ]),
            ],
        };

    private static JobTemplate MakeMultiNodeInvalidValid(JobTemplate template) =>
        template with
        {
            Name = "Recovered",
            Collections =
            [
                template.Collections!.Value[0] with
                {
                    Name = "alpha",
                    Configs =
                    [
                        template.Collections!.Value[0].Configs!.Value[0] with { Lattice = new LatticeRequest(10, 10, 10) },
                    ],
                },
                template.Collections!.Value[1] with { Name = "beta" },
            ],
        };

    private static JobTemplate CreateValidTemplate(string name, string collectionName) =>
        new(JobTemplateId.New(), name)
        {
            Collections =
            [
                new JobCollection(
                    JobCollectionId.New(),
                    collectionName,
                    SimulationTestModels.KineticId,
                    Configs:
                    [
                        new JobConfig(
                            JobConfigId.New(),
                            "Default",
                            new LatticeRequest(10, 10, 10),
                            Dopings: []),
                    ]),
            ],
        };
}
