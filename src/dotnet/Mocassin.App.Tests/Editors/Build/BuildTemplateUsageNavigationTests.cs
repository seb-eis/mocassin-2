// SPDX-License-Identifier: MIT

using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Icons;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildTemplateUsageNavigationTests
{
    [Fact]
    public async Task BuildTemplateUsageIsNavigableForJobTemplateAndParameterization()
    {
        using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
        var project = harness.Editor.Session.Project;
        var build = project.BuildTemplates[0];
        var index = ModelUsageIndex.Create(project);
        var jobUsage = Assert.Single(index.GetDependents(ModelObjectRef.JobTemplate(build.JobTemplateId)),
            usage => usage.Kind == ModelUsageKind.BuildTemplate);
        var paramUsage = Assert.Single(index.GetDependents(ModelObjectRef.ParameterizationTemplate(build.ParameterizationId)),
            usage => usage.Kind == ModelUsageKind.BuildTemplate);
        Assert.True(jobUsage.IsBlocking);
        Assert.True(jobUsage.IsNavigable);
        Assert.Equal(ModelObjectRef.BuildTemplate(build.Id), jobUsage.Reference);
        Assert.True(paramUsage.IsBlocking);
        Assert.True(paramUsage.IsNavigable);
        Assert.Equal(build.Id.Value, jobUsage.ToPath().ObjectId);
        Assert.Equal("buildTemplate", jobUsage.ToPath().Domain);
    }

    [Fact]
    public async Task BuildTemplateDiagnosticPathsSelectTemplateSwitchSectionAndFocusField()
    {
        using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
        var editor = harness.Editor;
        var template = editor.Session.Project.BuildTemplates[0];

        Assert.True(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, template.Id.Value, "name"), NavigationIntent.FocusProperty));
        Assert.Equal(template.Id.Value, editor.SelectedTemplateId);
        Assert.Equal("name", editor.PendingFocus);
        Assert.Equal(BuildWorkspaceSection.BuildTemplate, editor.SelectedSection);

        Assert.True(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, template.Id.Value, "outputName"), NavigationIntent.FocusProperty));
        Assert.Equal("outputName", editor.PendingFocus);
        Assert.True(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, template.Id.Value, "build"), NavigationIntent.FocusProperty));
        Assert.Equal(BuildWorkspaceSection.Build, editor.SelectedSection);
        Assert.Equal("build", editor.PendingFocus);
        Assert.True(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, template.Id.Value, "preflight"), NavigationIntent.FocusProperty));
        Assert.Equal("preflight", editor.PendingFocus);
        Assert.True(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, template.Id.Value, "outputPath"), NavigationIntent.FocusProperty));
        Assert.Equal("outputPath", editor.PendingFocus);
        Assert.True(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, template.Id.Value, "tasks"), NavigationIntent.FocusProperty));
        Assert.Equal("tasks", editor.PendingFocus);
        Assert.True(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, template.Id.Value, "deploy"), NavigationIntent.FocusProperty));
        Assert.Equal(BuildWorkspaceSection.DeployAndHistory, editor.SelectedSection);
        Assert.Equal("deploy", editor.PendingFocus);
        Assert.True(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, template.Id.Value, "history"), NavigationIntent.FocusProperty));
        Assert.Equal("history", editor.PendingFocus);
        Assert.True(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, template.Id.Value, "unknown"), NavigationIntent.FocusProperty));
        Assert.Equal("general", editor.PendingFocus);
        Assert.Equal(BuildWorkspaceSection.BuildTemplate, editor.SelectedSection);
    }

    [Fact]
    public async Task BuildTemplateGuidEmptyPathActivatesDocumentWithoutSelection()
    {
        using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
        var editor = harness.Editor;
        var template = editor.Session.Project.BuildTemplates[0];
        Assert.True(editor.RequestSelection(template.Id.Value));

        Assert.True(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, Guid.Empty, "templateList"), NavigationIntent.FocusProperty));
        Assert.Null(editor.SelectedTemplateId);
        Assert.Equal(BuildWorkspaceSection.BuildTemplate, editor.SelectedSection);
        Assert.Equal("templateList", editor.PendingFocus);
    }

    [Fact]
    public async Task DirectUnknownSelectObjectAndFocusPropertyReturnFalseWhileStaleActivateSucceeds()
    {
        using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
        var editor = harness.Editor;
        var template = editor.Session.Project.BuildTemplates[0];
        Assert.True(editor.RequestSelection(template.Id.Value));
        editor.SelectSection(BuildWorkspaceSection.Build);
        var stale = Guid.NewGuid();

        Assert.False(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, stale), NavigationIntent.SelectObject));
        Assert.False(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, stale, "name"), NavigationIntent.FocusProperty));
        Assert.True(editor.TryNavigate(new ModelPath(ModelEditorDomains.BuildTemplate, stale), NavigationIntent.Activate));
        Assert.Equal(template.Id.Value, editor.SelectedTemplateId);
        Assert.Equal(BuildWorkspaceSection.Build, editor.SelectedSection);
    }

    [Fact]
    public Task ExplorerBuildNodeAndModelMenuCommandActivateWorkspaceWithProjectId() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var temp = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = temp.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadAsync("tests", "contracts", "project-parameterization-warning.mocprj");
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    var provider = new ModelEditorExplorerNodeProvider(
                        ModelEditorDomains.AllBuildTemplates,
                        "build",
                        "Build",
                        "build",
                        "Create build recipes, build packages, deploy, and review build history.");
                    var root = Assert.Single(provider.CreateNodes(entry));
                    Assert.Equal("build", root.Key);
                    Assert.Equal(IconKeys.Build, root.IconKey);
                    var child = Assert.Single(root.Children!);
                    Assert.Equal("model.buildTemplate", child.Key);
                    Assert.Equal(IconKeys.Build, child.IconKey);

                    var command = shell.Commands.Find("model.open.buildTemplate");
                    Assert.NotNull(command);
                    Assert.Equal("Build", command!.Title);
                    Assert.Equal("Edit: Build", command.PaletteLabel);
                    Assert.True(command.Command.CanExecute(null));
                    await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)command.Command).ExecuteAsync(null);
                    HeadlessSession.Pump(window);
                    var document = Assert.IsType<BuildWorkspaceDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.Equal(DocumentKinds.BuildWorkspace, document.Key.Kind);
                    Assert.Equal(IconKeys.Build, ((AppIcon)document.Icon!).Key);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ProjectBuildTemplatesRouteOpensBuildWorkspaceListWithNoDuplicateProjectProvider() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var temp = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = temp.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadAsync("tests", "contracts", "project-parameterization-warning.mocprj");
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath("project", entry.Id, "buildTemplates"),
                        NavigationIntent.FocusProperty));
                    HeadlessSession.Pump(window);
                    var document = Assert.IsType<BuildWorkspaceDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.Equal(BuildWorkspaceSection.BuildTemplate, document.Build.SelectedSection);
                    Assert.Equal("templateList", document.Build.PendingFocus);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task UsageGoOpensBuildWorkspaceSelectingTemplate()
    {
        using var host = new ShellTestHost();
        var entry = await ProjectFixtures.LoadAsync("tests", "contracts", "project-parameterization-warning.mocprj");
        host.Workspace.Add(entry);
        var build = entry.Project.BuildTemplates[0];
        var job = entry.Project.JobTemplates[0];

        Assert.True(await host.Shell.Navigation.NavigateToAsync(
            new ModelPath(ModelEditorDomains.Parameterization, Guid.Empty),
            NavigationIntent.Activate));
        var parameterizationDocument = Assert.IsType<ModelEditorDocumentViewModel>(host.Shell.Documents.ActiveDocument);
        var parameterizationEditor = Assert.IsType<ParameterizationWorkspaceEditorViewModel>(parameterizationDocument.Editor);
        Assert.True(parameterizationEditor.RequestSelection(build.ParameterizationId.Value));
        parameterizationEditor.ShowUsagesCommand.Execute(null);
        var parameterizationUsage = Assert.Single(
            parameterizationEditor.SelectedUsages,
            usage => usage.Kind == ModelUsageKind.BuildTemplate);
        Assert.True(parameterizationUsage.IsNavigable);
        Assert.Null(parameterizationUsage.Property);

        parameterizationEditor.OpenUsageCommand.Execute(parameterizationUsage);

        var buildDocument = Assert.IsType<BuildWorkspaceDocumentViewModel>(host.Shell.Documents.ActiveDocument);
        Assert.Equal(build.Id.Value, buildDocument.Build.SelectedTemplateId);
        Assert.Equal(BuildWorkspaceSection.BuildTemplate, buildDocument.Build.SelectedSection);

        Assert.True(await host.Shell.Navigation.NavigateToAsync(
            new ModelPath(ModelEditorDomains.JobTemplate, job.Id.Value),
            NavigationIntent.SelectObject));
        var jobDocument = Assert.IsType<JobTemplateEditorDocumentViewModel>(host.Shell.Documents.ActiveDocument);
        var jobEditor = jobDocument.JobTemplates;
        Assert.True(jobEditor.SelectNode(JobTemplateNodeRef.Template(job.Id)));
        jobEditor.ShowUsagesCommand.Execute(null);
        var jobUsage = Assert.Single(
            jobEditor.SelectedUsages,
            usage => usage.Kind == ModelUsageKind.BuildTemplate);
        Assert.True(jobUsage.IsNavigable);
        Assert.Null(jobUsage.Property);

        jobEditor.OpenUsageCommand.Execute(jobUsage);

        var reopenedBuildDocument = Assert.IsType<BuildWorkspaceDocumentViewModel>(
            host.Shell.Documents.ActiveDocument);
        Assert.Same(buildDocument, reopenedBuildDocument);
        Assert.Equal(build.Id.Value, reopenedBuildDocument.Build.SelectedTemplateId);
        Assert.Equal(BuildWorkspaceSection.BuildTemplate, reopenedBuildDocument.Build.SelectedSection);
    }
}
