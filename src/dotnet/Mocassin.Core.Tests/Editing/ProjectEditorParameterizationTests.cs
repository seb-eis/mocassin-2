// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Project;
using Mocassin.Core.Tests.TestSupport;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.Core.Tests.Editing;

[Trait("Tier", "PR-fast")]
public sealed class ProjectEditorParameterizationTests
{
    [Fact]
    public void AddUpdateAndRemoveParameterizationTemplate()
    {
        var editor = new ProjectEditor();
        var project = ParameterizationTestModels.CreateProject(
            ImmutableArray<Mocassin.Core.Model.ParameterizationTemplate>.Empty);

        var added = editor.AddParameterizationTemplate(
            project,
            ParameterizationTestModels.CreatePopulatedTemplate());
        Assert.True(added.IsSuccess);
        Assert.Single(added.Project.Parameterizations);

        var updatedTemplate = added.Project.Parameterizations.Single() with { Name = "Renamed parameters" };
        var updated = editor.UpdateParameterizationTemplate(added.Project, updatedTemplate);
        Assert.True(updated.IsSuccess);
        Assert.Equal("Renamed parameters", updated.Project.Parameterizations.Single().Name);

        var removed = editor.RemoveParameterizationTemplate(
            updated.Project,
            updated.Project.Parameterizations.Single().Id);
        Assert.True(removed.IsSuccess);
        Assert.Empty(removed.Project.Parameterizations);
    }

    [Fact]
    public void DuplicateTemplateNameIsAWarningAndStillCommits()
    {
        var editor = new ProjectEditor();
        var first = ParameterizationTestModels.CreatePopulatedTemplate();
        var project = ParameterizationTestModels.CreateProject(first);
        var second = ParameterizationTestModels.CreateEmptyTemplate(
            ParameterizationId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e82")),
            "CERIA PARAMETERS");

        var result = editor.AddParameterizationTemplate(project, second);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Change);
        Assert.Equal(2, result.Project.Parameterizations.Length);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.DuplicateName &&
                diagnostic.Severity == DiagnosticSeverity.Warning);
    }

    [Fact]
    public void InvalidTemplateIsRejectedAndTheProjectIsUnchanged()
    {
        var editor = new ProjectEditor();
        var project = ParameterizationTestModels.CreateProject(
            ImmutableArray<Mocassin.Core.Model.ParameterizationTemplate>.Empty);
        var invalid = ParameterizationTestModels.CreateEmptyTemplate() with
        {
            StablePairSets =
            [
                ParameterizationTestModels.CreatePairSet(
                    ParameterizationTestModels.PairEnergyIdA,
                    chiral: false,
                    [ParameterizationTestModels.Entry(
                        ParameterizationTestModels.ParticleA,
                        ParameterizationTestModels.ParticleB,
                        101.0)]),
            ],
        };

        var result = editor.AddParameterizationTemplate(project, invalid);

        Assert.False(result.IsSuccess);
        Assert.Same(project, result.Project);
        Assert.Null(result.Change);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.InvalidEnergy);
    }

    [Fact]
    public void DuplicateTemplateIdIsRejected()
    {
        var editor = new ProjectEditor();
        var template = ParameterizationTestModels.CreateEmptyTemplate();
        var project = ParameterizationTestModels.CreateProject(template);
        var duplicate = template with { Name = "Other" };

        var result = editor.AddParameterizationTemplate(project, duplicate);

        Assert.False(result.IsSuccess);
        Assert.Same(project, result.Project);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == ProjectDiagnosticCodes.DuplicateId);
    }

    [Fact]
    public void UpdatingAnUnknownTemplateReturnsAnError()
    {
        var editor = new ProjectEditor();
        var project = ParameterizationTestModels.CreateProject(
            ImmutableArray<Mocassin.Core.Model.ParameterizationTemplate>.Empty);

        var result = editor.UpdateParameterizationTemplate(
            project,
            ParameterizationTestModels.CreateEmptyTemplate());

        Assert.False(result.IsSuccess);
        Assert.Same(project, result.Project);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == ProjectDiagnosticCodes.UnknownReference);
    }

    [Fact]
    public void RemovingAnUnknownTemplateReturnsAnError()
    {
        var editor = new ProjectEditor();
        var project = ParameterizationTestModels.CreateProject(
            ImmutableArray<Mocassin.Core.Model.ParameterizationTemplate>.Empty);

        var result = editor.RemoveParameterizationTemplate(project, ParameterizationId.New());

        Assert.False(result.IsSuccess);
        Assert.Same(project, result.Project);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == ProjectDiagnosticCodes.UnknownReference);
    }

    [Fact]
    public void RemovingAReferencedTemplateIsRejected()
    {
        var editor = new ProjectEditor();
        var template = ParameterizationTestModels.CreatePopulatedTemplate();
        var job = new Mocassin.Core.Model.Jobs.JobTemplate(JobTemplateId.New(), "Job template");
        var build = new Mocassin.Core.Model.BuildTemplate(
            BuildTemplateId.New(),
            "Build template",
            job.Id,
            template.Id,
            "output");
        var project = new ProjectModel(
            ProjectSchema.SchemaUri,
            ProjectSchema.CurrentVersion,
            new ProjectMetadata(
                ParameterizationTestModels.ProjectIdValue,
                new string('a', 64),
                "Referenced parameterization",
                null,
                ParameterizationTestModels.CreatedUtc,
                ParameterizationTestModels.CreatedUtc),
            new Mocassin.Core.Model.ModelDefinition(),
            [template],
            [job],
            [build],
            Mocassin.Core.Model.ViewSettings.Default);

        var result = editor.RemoveParameterizationTemplate(project, template.Id);

        Assert.False(result.IsSuccess);
        Assert.Same(project, result.Project);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == ProjectDiagnosticCodes.UnknownReference &&
                diagnostic.Path?.Property == "parameterizationId");
    }

    [Fact]
    public void RemoveParameterizationTemplatesBuildsFinalCandidateOnceAndValidatesOnce()
    {
        var editor = new ProjectEditor();
        var first = ParameterizationTestModels.CreateEmptyTemplate(
            ParameterizationId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e80")),
            "First");
        var second = ParameterizationTestModels.CreateEmptyTemplate(
            ParameterizationId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e81")),
            "Second");
        var project = ParameterizationTestModels.CreateProject([first, second]);

        var result = editor.RemoveParameterizationTemplates(project, [first.Id, second.Id]);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Change);
        Assert.Empty(result.Project.Parameterizations);
        Assert.Same(project, result.Change.Before);
        Assert.Same(result.Project, result.Change.After);
        Assert.Equal("Remove parameterization templates", result.Change.Description);
    }

    [Fact]
    public void RemoveT1AndT2InvalidTogetherSucceedsWhenFinalCandidateIsErrorFree()
    {
        var editor = new ProjectEditor();
        var t1 = ParameterizationTestModels.CreateEmptyTemplate(
            ParameterizationId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e80")),
            "Invalid one") with
        { Name = string.Empty };
        var t2 = ParameterizationTestModels.CreateEmptyTemplate(
            ParameterizationId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e81")),
            "Invalid two") with
        { Name = string.Empty };
        var project = ParameterizationTestModels.CreateProject([t1, t2]);

        var single = editor.RemoveParameterizationTemplate(project, t1.Id);
        Assert.False(single.IsSuccess);
        Assert.Same(project, single.Project);

        var result = editor.RemoveParameterizationTemplates(project, [t1.Id, t2.Id]);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(static item => item.Message)));
        Assert.NotNull(result.Change);
        Assert.Empty(result.Project.Parameterizations);
    }

    [Fact]
    public void MixedValidAndInvalidBatchDeleteIsOrderIndependentAndOneUndo()
    {
        var editor = new ProjectEditor();
        var invalid = ParameterizationTestModels.CreateEmptyTemplate(
            ParameterizationId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e80")),
            "Invalid") with
        { Name = string.Empty };
        var valid = ParameterizationTestModels.CreateEmptyTemplate(
            ParameterizationId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e81")),
            "Valid");
        var project = ParameterizationTestModels.CreateProject([invalid, valid]);

        var forward = editor.RemoveParameterizationTemplates(project, [invalid.Id, valid.Id]);
        var reverse = editor.RemoveParameterizationTemplates(project, [valid.Id, invalid.Id]);

        Assert.True(forward.IsSuccess);
        Assert.True(reverse.IsSuccess);
        Assert.Empty(forward.Project.Parameterizations);
        Assert.Empty(reverse.Project.Parameterizations);
        Assert.Equal(
            ProjectHasher.ComputeDocument(forward.Project),
            ProjectHasher.ComputeDocument(reverse.Project));
        Assert.NotNull(forward.Change);
        Assert.NotNull(reverse.Change);
    }

    [Fact]
    public void RemoveBatchLeavingAnotherStructuralErrorIsRejectedWithNoChange()
    {
        var editor = new ProjectEditor();
        var t1 = ParameterizationTestModels.CreateEmptyTemplate(
            ParameterizationId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e80")),
            "Invalid one") with
        { Name = string.Empty };
        var t2 = ParameterizationTestModels.CreateEmptyTemplate(
            ParameterizationId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e81")),
            "Invalid two") with
        { Name = string.Empty };
        var t3 = ParameterizationTestModels.CreateEmptyTemplate(
            ParameterizationId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e82")),
            "Invalid three") with
        { Name = string.Empty };
        var project = ParameterizationTestModels.CreateProject([t1, t2, t3]);

        var result = editor.RemoveParameterizationTemplates(project, [t1.Id, t2.Id]);

        Assert.False(result.IsSuccess);
        Assert.Same(project, result.Project);
        Assert.Null(result.Change);
        Assert.Contains(result.Diagnostics, static item => item.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void RemoveBatchWithUnknownIdIsRejectedConsistentlyAndDoesNotMutate()
    {
        var editor = new ProjectEditor();
        var template = ParameterizationTestModels.CreateEmptyTemplate();
        var project = ParameterizationTestModels.CreateProject(template);
        var unknown = ParameterizationId.New();

        var result = editor.RemoveParameterizationTemplates(project, [template.Id, unknown]);

        Assert.False(result.IsSuccess);
        Assert.Same(project, result.Project);
        Assert.Null(result.Change);
        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == ProjectDiagnosticCodes.UnknownReference &&
                diagnostic.Path?.ObjectId == unknown.Value);
    }

    [Fact]
    public void RemoveParameterizationTemplatesRejectsEmptyAndDuplicateCallerInputs()
    {
        var editor = new ProjectEditor();
        var template = ParameterizationTestModels.CreateEmptyTemplate();
        var project = ParameterizationTestModels.CreateProject(template);

        Assert.Throws<ArgumentException>(() => editor.RemoveParameterizationTemplates(project, []));
        Assert.Throws<ArgumentException>(
            () => editor.RemoveParameterizationTemplates(project, [template.Id, template.Id]));

        Assert.Single(project.Parameterizations);
    }
}
