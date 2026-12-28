// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;
using Mocassin.Core.Tests.TestSupport;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.Core.Tests.Editing;

[Trait("Tier", "PR-fast")]
public sealed class ProjectEditorBuildTemplateTests
{
    [Fact]
    public void AddBuildTemplateAddsUnderUniqueIdAndRejectsDuplicateId()
    {
        var (project, job, parameterization) = CreateBaseProject();
        var editor = new ProjectEditor();
        var template = CreateTemplate(job.Id, parameterization.Id, "Build");

        var added = editor.AddBuildTemplate(project, template);

        Assert.True(added.IsSuccess, string.Join(" | ", added.Diagnostics.Select(static d => $"{d.Code}: {d.Message}")));
        Assert.NotNull(added.Change);
        Assert.Contains(added.Project.BuildTemplates, candidate => candidate.Id == template.Id);
        var duplicate = editor.AddBuildTemplate(added.Project, template with { Id = template.Id });
        Assert.False(duplicate.IsSuccess);
        Assert.Contains(duplicate.Diagnostics, diagnostic => diagnostic.Code == "PROJ003");
        Assert.Same(added.Project, duplicate.Project);
    }

    [Fact]
    public void UpdateBuildTemplateReplacesInPlaceRejectsUnknownAndSameValueIsNoOp()
    {
        var (project, job, parameterization) = CreateBaseProject();
        var editor = new ProjectEditor();
        var first = CreateTemplate(job.Id, parameterization.Id, "First");
        var second = CreateTemplate(job.Id, parameterization.Id, "Second");
        var loaded = project with { BuildTemplates = [first, second] };
        var renamed = first with { Name = "Renamed", OutputName = "renamed" };

        var updated = editor.UpdateBuildTemplate(loaded, renamed);

        Assert.True(updated.IsSuccess, string.Join(" | ", updated.Diagnostics.Select(static d => $"{d.Code}: {d.Message}")));
        Assert.NotNull(updated.Change);
        Assert.Equal("Renamed", updated.Project.BuildTemplates[0].Name);
        Assert.Equal(second.Id, updated.Project.BuildTemplates[1].Id);
        var same = editor.UpdateBuildTemplate(updated.Project, renamed);
        Assert.True(same.IsSuccess);
        Assert.Null(same.Change);
        Assert.Same(updated.Project, same.Project);
        var unknown = editor.UpdateBuildTemplate(updated.Project, renamed with { Id = BuildTemplateId.New() });
        Assert.False(unknown.IsSuccess);
        Assert.Contains(unknown.Diagnostics, diagnostic => diagnostic.Code == "PROJ010");
        Assert.Same(updated.Project, unknown.Project);
    }

    [Fact]
    public void UpdateBuildTemplateInvalidOutputNameRejectsWithProj020AndLeavesUndoUntouched()
    {
        var (project, job, parameterization) = CreateBaseProject();
        var editor = new ProjectEditor();
        var template = CreateTemplate(job.Id, parameterization.Id, "Build");
        var loaded = project with { BuildTemplates = [template] };

        foreach (var invalid in new[] { "", "  ", "../escape", "a/b", "a\\b", "parent..name" })
        {
            var result = editor.UpdateBuildTemplate(loaded, template with { OutputName = invalid });
            Assert.False(result.IsSuccess);
            Assert.Same(loaded, result.Project);
            Assert.Contains(result.Diagnostics, diagnostic =>
                diagnostic.Code == "PROJ020" &&
                diagnostic.Path is not null &&
                diagnostic.Path.Domain == "buildTemplate" &&
                diagnostic.Path.Property == "outputName");
        }
    }

    [Fact]
    public void RemoveBuildTemplateRemovesRecordAndRejectsUnknownId()
    {
        var (project, job, parameterization) = CreateBaseProject();
        var editor = new ProjectEditor();
        var template = CreateTemplate(job.Id, parameterization.Id, "Build");
        var loaded = project with { BuildTemplates = [template] };

        var removed = editor.RemoveBuildTemplate(loaded, template.Id);
        Assert.True(removed.IsSuccess);
        Assert.Empty(removed.Project.BuildTemplates);
        var unknown = editor.RemoveBuildTemplate(removed.Project, template.Id);
        Assert.False(unknown.IsSuccess);
        Assert.Contains(unknown.Diagnostics, diagnostic => diagnostic.Code == "PROJ010");
    }

    [Fact]
    public void RemoveBuildTemplatesBatchRemovesMultipleInOneUndoAndRejectsResidualError()
    {
        var (project, job, parameterization) = CreateBaseProject();
        var editor = new ProjectEditor();
        var first = CreateTemplate(job.Id, parameterization.Id, "First");
        var second = CreateTemplate(job.Id, parameterization.Id, "Second");
        var loaded = project with { BuildTemplates = [first, second] };

        var batch = editor.RemoveBuildTemplates(loaded, [first.Id, second.Id]);
        Assert.True(batch.IsSuccess);
        Assert.Empty(batch.Project.BuildTemplates);
        Assert.NotNull(batch.Change);

        var residualProject = project with { BuildTemplates = [first, second with { Name = "" }] };
        var residual = editor.RemoveBuildTemplates(residualProject, [first.Id]);
        Assert.False(residual.IsSuccess);
        Assert.Contains(residual.Diagnostics, diagnostic => diagnostic.Code == "PROJ020");
        Assert.Same(residualProject, residual.Project);
    }

    [Fact]
    public void RemoveBuildTemplatesValidatesArgumentsAndUnknownIdsWithoutMutation()
    {
        var (project, job, parameterization) = CreateBaseProject();
        var editor = new ProjectEditor();
        var template = CreateTemplate(job.Id, parameterization.Id, "Build");
        var loaded = project with { BuildTemplates = [template] };

        Assert.Throws<ArgumentException>(() => editor.RemoveBuildTemplates(loaded, default));
        Assert.Throws<ArgumentException>(() => editor.RemoveBuildTemplates(loaded, []));
        Assert.Throws<ArgumentException>(() => editor.RemoveBuildTemplates(loaded, [template.Id, template.Id]));
        var unknown = editor.RemoveBuildTemplates(loaded, [BuildTemplateId.New()]);
        Assert.False(unknown.IsSuccess);
        Assert.Same(loaded, unknown.Project);
        Assert.Contains(unknown.Diagnostics, diagnostic => diagnostic.Code == "PROJ010");
    }

    [Fact]
    public void RecoverBuildTemplatesAppliesUpdatesAndRemovalsAtomicallyInOneUndo()
    {
        var (project, job, parameterization) = CreateBaseProject();
        var editor = new ProjectEditor();
        var invalid = CreateTemplate(job.Id, parameterization.Id, "Invalid") with { OutputName = "../escape" };
        var removable = CreateTemplate(job.Id, parameterization.Id, "Remove me") with { Name = "" };
        var loaded = project with { BuildTemplates = [invalid, removable] };
        var repaired = invalid with { OutputName = "repaired" };

        var result = editor.RecoverBuildTemplates(loaded, [repaired], [removable.Id]);

        Assert.True(result.IsSuccess, string.Join(" | ", result.Diagnostics.Select(static d => $"{d.Code}: {d.Message}")));
        Assert.NotNull(result.Change);
        var template = Assert.Single(result.Project.BuildTemplates);
        Assert.Equal(invalid.Id, template.Id);
        Assert.Equal("repaired", template.OutputName);
    }

    [Fact]
    public void RecoverBuildTemplatesRejectsResidualErrorAndLeavesProjectUndoUntouched()
    {
        var (project, job, parameterization) = CreateBaseProject();
        var editor = new ProjectEditor();
        var valid = CreateTemplate(job.Id, parameterization.Id, "Valid");
        var loaded = project with
        {
            BuildTemplates = [valid],
            Metadata = project.Metadata with { Name = string.Empty },
        };
        var updated = valid with { Name = "Changed" };

        var result = editor.RecoverBuildTemplates(loaded, [updated], []);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code == "PROJ020" &&
            diagnostic.Path is not null &&
            diagnostic.Path.Domain == "project");
        Assert.Same(loaded, result.Project);
        Assert.Equal("Valid", Assert.Single(loaded.BuildTemplates).Name);
    }

    [Fact]
    public void RecoverBuildTemplatesValidatesDisjointDuplicateAndUnknownIds()
    {
        var (project, job, parameterization) = CreateBaseProject();
        var editor = new ProjectEditor();
        var template = CreateTemplate(job.Id, parameterization.Id, "Template");
        var loaded = project with { BuildTemplates = [template] };

        Assert.Throws<ArgumentException>(() => editor.RecoverBuildTemplates(loaded, default, default));
        Assert.Throws<ArgumentException>(() => editor.RecoverBuildTemplates(loaded, [], default));
        Assert.Throws<ArgumentException>(() => editor.RecoverBuildTemplates(loaded, default, []));
        Assert.Throws<ArgumentException>(() => editor.RecoverBuildTemplates(loaded, [template, template], default));
        Assert.Throws<ArgumentException>(() => editor.RecoverBuildTemplates(loaded, [null!], default));
        Assert.Throws<ArgumentException>(() => editor.RecoverBuildTemplates(loaded, default, [template.Id, template.Id]));
        var overlap = editor.RecoverBuildTemplates(loaded, [template], [template.Id]);
        Assert.False(overlap.IsSuccess);
        Assert.Contains(overlap.Diagnostics, diagnostic => diagnostic.Code == "PROJ020");
        Assert.Same(loaded, overlap.Project);
        var unknown = editor.RecoverBuildTemplates(loaded, [template with { Id = BuildTemplateId.New() }], default);
        Assert.False(unknown.IsSuccess);
        Assert.Contains(unknown.Diagnostics, diagnostic => diagnostic.Code == "PROJ010");
    }

    [Fact]
    public void RecoverBuildTemplatesPreservesNullElementAndRejectsProj002Residual()
    {
        var (project, job, parameterization) = CreateBaseProject();
        var editor = new ProjectEditor();
        var valid = CreateTemplate(job.Id, parameterization.Id, "Valid");
        var loaded = project with { BuildTemplates = [valid, null!] };
        var updated = valid with { Name = "Renamed" };

        var updateResult = editor.RecoverBuildTemplates(loaded, [updated], []);
        Assert.False(updateResult.IsSuccess);
        Assert.Contains(updateResult.Diagnostics, diagnostic =>
            diagnostic.Code == "PROJ002" &&
            diagnostic.Path is not null &&
            diagnostic.Path.Domain == "buildTemplate" &&
            diagnostic.Path.ObjectId == Guid.Empty);
        Assert.Same(loaded, updateResult.Project);
        Assert.Equal(2, updateResult.Project.BuildTemplates.Length);

        var removeResult = editor.RecoverBuildTemplates(loaded, default, [valid.Id]);
        Assert.False(removeResult.IsSuccess);
        Assert.Contains(removeResult.Diagnostics, diagnostic => diagnostic.Code == "PROJ002");
        Assert.Same(loaded, removeResult.Project);
    }

    [Fact]
    public void UpdateAndRemoveCannotSilentlyDropUnaddressedNullBuildTemplate()
    {
        var (project, job, parameterization) = CreateBaseProject();
        var editor = new ProjectEditor();
        var valid = CreateTemplate(job.Id, parameterization.Id, "Valid");
        var loaded = project with { BuildTemplates = [valid, null!] };

        var updated = editor.UpdateBuildTemplate(loaded, valid with { Name = "Renamed" });
        Assert.False(updated.IsSuccess);
        Assert.Contains(updated.Diagnostics, diagnostic => diagnostic.Code == "PROJ002");
        Assert.Same(loaded, updated.Project);

        var removed = editor.RemoveBuildTemplate(loaded, valid.Id);
        Assert.False(removed.IsSuccess);
        Assert.Contains(removed.Diagnostics, diagnostic => diagnostic.Code == "PROJ002");
        Assert.Same(loaded, removed.Project);
    }

    private static (ProjectModel Project, JobTemplate Job, ParameterizationTemplate Parameterization) CreateBaseProject()
    {
        var project = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
        var parameterization = ParameterizationTestModels.CreateEmptyTemplate();
        var job = new JobTemplate(JobTemplateId.New(), "Jobs")
        {
            Collections =
            [
                new JobCollection(
                    JobCollectionId.New(),
                    "Default",
                    SimulationTestModels.KineticId,
                    Configs:
                    [
                        new JobConfig(JobConfigId.New(), "Default", new LatticeRequest(10, 10, 10)),
                    ]),
            ],
        };
        var edited = project with
        {
            Parameterizations = [parameterization],
            JobTemplates = [job],
        };
        return (edited, job, parameterization);
    }

    private static BuildTemplate CreateTemplate(
        JobTemplateId jobTemplateId,
        ParameterizationId parameterizationId,
        string name) =>
        new(BuildTemplateId.New(), name, jobTemplateId, parameterizationId, "build");
}
