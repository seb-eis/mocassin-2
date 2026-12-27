// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors;
using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateNavigationTests
{
    [Fact]
    public async Task EveryJobTemplateCollectionConfigPathSelectsAndFocusesOrFallsBack()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];

        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobTemplate, template.Id.Value),
            NavigationIntent.SelectObject));
        Assert.Equal(JobTemplateNodeRef.Template(template.Id), editor.SelectedNode);
        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobTemplate, template.Id.Value, "name"),
            NavigationIntent.FocusProperty));
        Assert.Equal("name", editor.FocusTarget);
        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobTemplate, template.Id.Value, $"collections/{collection.Id.Value:D}/name"),
            NavigationIntent.FocusProperty));
        Assert.Equal(JobTemplateNodeRef.Collection(collection.Id), editor.SelectedNode);
        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobTemplate, template.Id.Value, $"collections/{collection.Id.Value:D}/configs/{config.Id.Value:D}/dopings"),
            NavigationIntent.FocusProperty));
        Assert.Equal(JobTemplateNodeRef.Config(config.Id), editor.SelectedNode);
        Assert.Equal("dopings", editor.FocusTarget);
        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobCollection, collection.Id.Value, "baseSettings.temperatureK"),
            NavigationIntent.FocusProperty));
        Assert.Equal(JobTemplateNodeRef.Collection(collection.Id), editor.SelectedNode);
        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobConfig, config.Id.Value, "lattice"),
            NavigationIntent.FocusProperty));
        Assert.Equal(JobTemplateNodeRef.Config(config.Id), editor.SelectedNode);
        Assert.Equal("latticeA", editor.FocusTarget);
        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobConfig, config.Id.Value, "unknownBadProperty"),
            NavigationIntent.FocusProperty));
        Assert.Equal("general", editor.FocusTarget);
        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobTemplate, System.Guid.Empty, "templateList"),
            NavigationIntent.FocusProperty));
        Assert.Equal("template", editor.FocusTarget);
    }


    [Fact]
    public async Task TemplateGuidEmptyDocumentPathOpensWithoutNodeSelection()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(entry.Project.JobTemplates[0].Id)));
        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobTemplate, Guid.Empty),
            NavigationIntent.Activate));
        Assert.Null(editor.SelectedNode);
        Assert.Null(editor.Detail);
        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobTemplate, Guid.Empty, "templateList"),
            NavigationIntent.FocusProperty));
        Assert.Equal("template", editor.FocusTarget);
        Assert.Null(editor.SelectedNode);
        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobTemplate, Guid.Empty),
            NavigationIntent.FocusProperty));
    }

    [Fact]
    public async Task UsageAndDiagnosticPluralPropertyGrammarMatchesEverywhere()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var index = Mocassin.App.ViewModels.Editors.ModelUsageIndex.Create(entry.Project);
        var usages = index.GetDependents(Mocassin.App.ViewModels.Editors.ModelObjectRef.Simulation(entry.Project.Model.Simulations[0].Id))
            .Concat(index.GetDependents(Mocassin.App.ViewModels.Editors.ModelObjectRef.Doping(entry.Project.Model.Dopings[0].Id)))
            .Concat(index.GetDependents(Mocassin.App.ViewModels.Editors.ModelObjectRef.CellSite(entry.Project.JobTemplates[0].Collections!.Value[0].Optimizers!.Value[0].SiteId)))
            .Where(static usage => usage.Kind == Mocassin.App.ViewModels.Editors.Usage.ModelUsageKind.JobTemplate)
            .ToArray();
        Assert.NotEmpty(usages);
        Assert.All(usages, usage =>
        {
            Assert.NotNull(usage.Property);
            Assert.DoesNotContain("collection/", usage.Property, StringComparison.Ordinal);
            Assert.DoesNotContain("config/", usage.Property, StringComparison.Ordinal);
            Assert.StartsWith("collections/", usage.Property, StringComparison.Ordinal);
        });
        using var editor = JobTemplateTestSupport.Editor(entry);
        foreach (var usage in usages)
        {
            Assert.True(editor.TryNavigate(usage.ToPath(), NavigationIntent.FocusProperty));
            var expected = editor.SelectedNode;
            Assert.NotNull(expected);
        }
    }

    [Fact]
    public Task JobCollectionAndJobConfigDiagnosticDomainsRouteToTheEditor() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                    shell.Workspace.Add(entry);
                    var template = entry.Project.JobTemplates[0];
                    var collection = template.Collections!.Value[0];
                    var config = collection.Configs!.Value[0];

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.JobCollection, collection.Id.Value, "baseSettings.temperatureK"),
                        NavigationIntent.FocusProperty));
                    var document = Assert.IsType<JobTemplateEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.Equal(JobTemplateNodeRef.Collection(collection.Id), document.JobTemplates.SelectedNode);
                    Assert.Equal("temperatureK", document.JobTemplates.FocusTarget);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.JobConfig, config.Id.Value, "dopings"),
                        NavigationIntent.FocusProperty));
                    Assert.Equal(JobTemplateNodeRef.Config(config.Id), document.JobTemplates.SelectedNode);
                    Assert.Equal("dopings", document.JobTemplates.FocusTarget);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ProjectJobTemplatesRouteOpensEditorForJob020TemplateCapWithoutDuplicateProvider() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                    var source = entry.Project.JobTemplates[0];
                    var templates = ImmutableArray.CreateBuilder<JobTemplate>();
                    templates.Add(source);
                    for (var index = 0; index < 100; index++)
                    {
                        templates.Add(new JobTemplate(JobTemplateId.New(), $"Template {index + 1}")
                        {
                            Collections =
                            [
                                .. source.Collections!.Value.Select(collection => collection with
                                {
                                    Id = JobCollectionId.New(),
                                    Configs =
                                    [
                                        .. collection.Configs!.Value.Select(config =>
                                            config with { Id = JobConfigId.New() }),
                                    ],
                                }),
                            ],
                        });
                    }

                    var cappedEntry = new ProjectWorkspaceEntry(
                        entry.Project with { JobTemplates = templates.ToImmutable() },
                        entry.Path);
                    await cappedEntry.Session.ValidationCoordinator.RevalidateAsync();
                    Assert.Contains(
                        cappedEntry.Session.ValidationCoordinator.Diagnostics,
                        diagnostic => diagnostic.Code == "JOB020" &&
                            diagnostic.Path is not null && diagnostic.Path.Domain == "project" &&
                            diagnostic.Path.Property == "jobTemplates");
                    shell.Workspace.Add(cappedEntry);
                    HeadlessSession.Pump(window);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath("project", cappedEntry.Id, "jobTemplates"),
                        NavigationIntent.FocusProperty));
                    var document = Assert.IsType<JobTemplateEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.Equal("template", document.JobTemplates.FocusTarget);
                    var providers = host.Services.GetServices<INavigationTargetProvider>().ToArray();
                    Assert.Single(providers, provider => provider.Domains.Contains("project"));
                    var jobProvider = Assert.Single(providers, provider => provider.Domains.Contains("jobTemplate"));
                    Assert.Equal(
                        ["jobCollection", "jobConfig", "jobTemplate"],
                        jobProvider.Domains.OrderBy(static domain => domain, StringComparer.Ordinal));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task StaleIdsReturnFalseAndMalformedPropertyIsHarmless()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        Assert.False(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobTemplate, Guid.NewGuid()),
            NavigationIntent.SelectObject));
        Assert.False(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobCollection, Guid.NewGuid(), "name"),
            NavigationIntent.FocusProperty));
        Assert.False(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobConfig, Guid.NewGuid(), "lattice"),
            NavigationIntent.FocusProperty));
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.JobTemplate, template.Id.Value, "collections/not-a-guid/bad"),
            NavigationIntent.FocusProperty));
    }

    [Fact]
    public async Task DomainExplorerRootCommandAndDocumentFactoryAreRegistered()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var document = new Mocassin.App.ViewModels.Documents.JobTemplateEditorDocumentViewModel(
            ModelEditorDomains.JobTemplatesEditor,
            editor);
        Assert.Equal("Job templates", document.Title);
        Assert.Equal("jobTemplates", ((Mocassin.App.ViewModels.Icons.AppIcon)document.Icon!).Key);
    }
}
