// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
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
