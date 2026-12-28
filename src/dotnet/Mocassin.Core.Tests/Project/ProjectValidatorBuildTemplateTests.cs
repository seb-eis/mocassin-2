// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;
using Mocassin.Core.Tests.TestSupport;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.Core.Tests.Project;

[Trait("Tier", "PR-fast")]
public sealed class ProjectValidatorBuildTemplateTests
{
    [Fact]
    public void BuildTemplateNameAndOutputNameValidationUseProj020()
    {
        var (project, template) = CreateProject();

        var emptyName = ProjectValidator.Validate(project with
        {
            BuildTemplates = [template with { Name = " " }],
        });
        Assert.Contains(emptyName, diagnostic =>
            diagnostic.Code == "PROJ020" &&
            diagnostic.Path is not null &&
            diagnostic.Path.Domain == "buildTemplate" &&
            diagnostic.Path.Property == "name");

        var emptyOutput = ProjectValidator.Validate(project with
        {
            BuildTemplates = [template with { OutputName = "" }],
        });
        Assert.Contains(emptyOutput, diagnostic =>
            diagnostic.Code == "PROJ020" &&
            diagnostic.Path is not null &&
            diagnostic.Path.Property == "outputName");
    }

    [Fact]
    public void BuildTemplateOutputNameRejectsSeparatorsAndParentTraversal()
    {
        var (project, template) = CreateProject();

        foreach (var invalid in new[] { "a/b", "a\\b", "..", "../escape", "a..b" })
        {
            var diagnostics = ProjectValidator.Validate(project with
            {
                BuildTemplates = [template with { OutputName = invalid }],
            });
            Assert.Contains(diagnostics, diagnostic =>
                diagnostic.Code == "PROJ020" &&
                diagnostic.Path is not null &&
                diagnostic.Path.Domain == "buildTemplate" &&
                diagnostic.Path.Property == "outputName");
        }
    }

    [Fact]
    public void BuildTemplateMissingReferencesEmitProj010AndWrongDomainProj011()
    {
        var (project, template) = CreateProject();

        var missingJob = ProjectValidator.Validate(project with
        {
            BuildTemplates = [template with { JobTemplateId = JobTemplateId.Create(Guid.NewGuid()) }],
        });
        Assert.Contains(missingJob, diagnostic =>
            diagnostic.Code == "PROJ010" &&
            diagnostic.Path is not null &&
            diagnostic.Path.Property == "jobTemplateId");

        var wrongJob = ProjectValidator.Validate(project with
        {
            BuildTemplates =
            [
                template with
                {
                    JobTemplateId = JobTemplateId.Create(template.ParameterizationId.Value),
                },
            ],
        });
        Assert.Contains(wrongJob, diagnostic =>
            diagnostic.Code == "PROJ011" &&
            diagnostic.Path is not null &&
            diagnostic.Path.Property == "jobTemplateId");

        var missingParameterization = ProjectValidator.Validate(project with
        {
            BuildTemplates =
            [
                template with { ParameterizationId = ParameterizationId.Create(Guid.NewGuid()) },
            ],
        });
        Assert.Contains(missingParameterization, diagnostic =>
            diagnostic.Code == "PROJ010" &&
            diagnostic.Path is not null &&
            diagnostic.Path.Property == "parameterizationId");

        var wrongParameterization = ProjectValidator.Validate(project with
        {
            BuildTemplates =
            [
                template with
                {
                    ParameterizationId = ParameterizationId.Create(template.JobTemplateId.Value),
                },
            ],
        });
        Assert.Contains(wrongParameterization, diagnostic =>
            diagnostic.Code == "PROJ011" &&
            diagnostic.Path is not null &&
            diagnostic.Path.Property == "parameterizationId");
    }

    [Fact]
    public void BuildTemplateDuplicateIdAndNullElementUseProj003AndProj002()
    {
        var (project, template) = CreateProject();

        var duplicate = ProjectValidator.Validate(project with
        {
            BuildTemplates = [template, template],
        });
        Assert.Contains(duplicate, diagnostic =>
            diagnostic.Code == "PROJ003" &&
            diagnostic.Path is not null &&
            diagnostic.Path.Domain == "buildTemplate" &&
            diagnostic.Path.ObjectId == template.Id.Value);

        var nullElement = ProjectValidator.Validate(project with
        {
            BuildTemplates = [template, null!],
        });
        Assert.Contains(nullElement, diagnostic =>
            diagnostic.Code == "PROJ002" &&
            diagnostic.Path is not null &&
            diagnostic.Path.Domain == "buildTemplate" &&
            diagnostic.Path.ObjectId == Guid.Empty);
    }

    [Fact]
    public void ValidBuildTemplateWithStemOutputNameValidatesCleanly()
    {
        var (project, _) = CreateProject();

        var diagnostics = ProjectValidator.Validate(project);

        Assert.DoesNotContain(diagnostics, static diagnostic =>
            diagnostic.Severity == Mocassin.Core.Diagnostics.DiagnosticSeverity.Error);
    }

    private static (ProjectModel Project, BuildTemplate Template) CreateProject()
    {
        var baseProject = SimulationTestModels.CreateProject(SimulationTestModels.CreateKinetic());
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
        var template = new BuildTemplate(
            BuildTemplateId.New(),
            "Build",
            job.Id,
            parameterization.Id,
            "ceria-build");
        return (
            baseProject with
            {
                Parameterizations = [parameterization],
                JobTemplates = [job],
                BuildTemplates = [template],
            },
            template);
    }
}
