// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Icons;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Parameterization;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model.Transitions;
using Mocassin.Packages.Parameterization;
using Mocassin.Symmetry.Structure;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins workspace navigation: domain/command/explorer activation, every spec-09 property path selecting its
/// section/cell/row, Problems and usage navigation, Sites-detail dependents through centralized ToPath, stale and
/// malformed handling, and read-only degradation.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationWorkspaceNavigationTests
{
    [Fact]
    public Task DomainExplorerAndCommandOpenTheWorkspace() =>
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
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    var command = shell.Commands.Find("model.open.parameterization");
                    Assert.NotNull(command);
                    Assert.Equal("Parameterization templates", command!.Title);
                    var root = new ModelEditorExplorerNodeProvider(
                            ModelEditorDomains.AllParameterizations,
                            "parameterizations",
                            "Parameterizations",
                            "parameterizations",
                            "Manage parameterization templates and their values.")
                        .CreateNodes(entry)
                        .Single();
                    var child = Assert.Single(root.ChildNodes);
                    Assert.Equal("model.parameterization", child.Key);
                    Assert.Equal("Parameterization templates", child.Label);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Parameterization, Guid.Empty),
                        NavigationIntent.Activate));
                    var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.IsType<ParameterizationWorkspaceEditorViewModel>(document.Editor);
                    Assert.Equal(IconKeys.Parameterizations, document.Descriptor.IconKey);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ProductionFactoryWiresOpenProblemsToTheSharedChannel() =>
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
                    var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    var factory = host.Services.GetServices<IModelEditorFactory>()
                        .OfType<ParameterizationWorkspaceEditorViewModelFactory>()
                        .Single();
                    using var workspace = Assert.IsType<ParameterizationWorkspaceEditorViewModel>(
                        factory.Create(entry.Session, host.Services.GetRequiredService<IEditorPaneLayout>()));
                    Assert.True(workspace.DiagnosticSummary.OpenProblemsCommand.CanExecute(null));
                    var template = Assert.Single(entry.Project.Parameterizations);
                    var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
                    Assert.True(detail.Completeness.OpenProblemsCommand.CanExecute(null));
                    var problems = shell.Console.Channels.Single(channel => channel.Id == "problems");
                    Assert.NotSame(problems, shell.Console.ActiveChannel);

                    detail.Completeness.OpenProblemsCommand.Execute(null);

                    Assert.Same(problems, shell.Console.ActiveChannel);
                    Assert.True(shell.Regions.IsConsoleVisible);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task NameNavigationFocusesTheRenameField() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
                using var workspace = ParameterizationTestSupport.Create(entry);
                var template = Assert.Single(entry.Project.Parameterizations);
                var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
                var view = new ParameterizationTemplateDetailView { DataContext = detail };
                var window = new Window { Width = 1000, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    workspace.NavigateToDiagnostic(new ModelPath(
                        ModelEditorDomains.Parameterization,
                        template.Id.Value,
                        "name"));
                    HeadlessSession.Pump(window);
                    HeadlessSession.Pump(window);
                    var nameBox = view.GetVisualDescendants().OfType<TextBox>().Single(box =>
                        AutomationProperties.GetName(box) == "Parameterization template name");
                    Assert.True(nameBox.IsFocused);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task EverySitePairGroupAndRuleDiagnosticPathSelectsSectionAndCell()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;

        Assert.True(workspace.TryNavigate(
            new ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                $"siteEnergies/{site.Id.Value:D}/{oxygen.Value:D}/energyEv"),
            NavigationIntent.FocusProperty));
        Assert.Equal(ParameterizationSectionKind.SiteEnergies, detail.SelectedSectionKind);
        Assert.Equal(site.Id.Value, detail.SiteEnergies.Matrix.SelectedSiteId);
        Assert.Equal(oxygen, detail.SiteEnergies.Matrix.ActiveParticleId);
        Assert.Equal("matrix", workspace.PendingFocus);

        var pair = workspace.Source.DescribePairSets(entry.Project, workspace.Compilation!, detail.Template!)
            .First(candidate => candidate.RequiredSlotCount > 0);
        var pairSlot = workspace.Source.GetPairSetSlots(
            entry.Project,
            workspace.Compilation!,
            detail.Template!,
            pair.Kind,
            pair.EnergyId).RequiredSlots[0];
        var pairProperty = $"{(pair.Kind == ParameterizationValueKind.StablePair ? "stablePairSets" : "unstablePairSets")}/{pair.EnergyId}/entries/{pairSlot.CenterParticleId.Value:D}/{pairSlot.PartnerParticleId.Value:D}/energyEv";
        Assert.True(workspace.TryNavigate(
            new ModelPath(ModelEditorDomains.Parameterization, template.Id.Value, pairProperty),
            NavigationIntent.FocusProperty));
        var pairEditor = pair.Kind == ParameterizationValueKind.StablePair ? detail.StablePairs : detail.UnstablePairs;
        Assert.Equal(
            pair.Kind == ParameterizationValueKind.StablePair
                ? ParameterizationSectionKind.StablePairs
                : ParameterizationSectionKind.UnstablePairs,
            detail.SelectedSectionKind);
        Assert.Equal(pair.EnergyId, pairEditor.SelectedSet!.Entry.EnergyId);
        Assert.Equal("matrix", workspace.PendingFocus);

        var group = workspace.Source.DescribeGroupSets(entry.Project, workspace.Compilation!, detail.Template!).First();
        var groupSlot = workspace.Source.GetGroupSetSlots(
            entry.Project,
            workspace.Compilation!,
            detail.Template!,
            group.ClusterEnergyId,
            0,
            5).Slots[0];
        var groupProperty = $"groupSets/{group.ClusterEnergyId}/entries/{string.Join('/', groupSlot.OccupationParticleIds.Select(static id => id.Value.ToString("D")))}/energyEv";
        Assert.True(workspace.TryNavigate(
            new ModelPath(ModelEditorDomains.Parameterization, template.Id.Value, groupProperty),
            NavigationIntent.FocusProperty));
        Assert.Equal(ParameterizationSectionKind.GroupEnergies, detail.SelectedSectionKind);
        Assert.Equal(group.ClusterEnergyId, detail.Groups.SelectedGroup!.Entry.ClusterEnergyId);
        Assert.Equal(groupSlot.OccupationParticleIds.ToArray(), detail.Groups.SelectedRow!.OccupationParticleIds.ToArray());
        Assert.Equal("groupEnergy", workspace.PendingFocus);

        var ruleEntry = await ParameterizationTestSupport.LoadCeriaKmcAsync();
        using var ruleWorkspace = ParameterizationTestSupport.Create(ruleEntry);
        await ParameterizationTestSupport.CompileAsync(ruleWorkspace);
        await ParameterizationTestSupport.AddAsync(ruleWorkspace);
        var ruleTemplate = ruleWorkspace.SelectedTemplate!;
        var ruleDetail = ParameterizationTestSupport.RequireDetail(ruleWorkspace, ruleTemplate.Id.Value);
        var ruleSetEntry = ruleWorkspace.Source.DescribeRuleSets(
            ruleEntry.Project,
            ruleWorkspace.Compilation!,
            ruleDetail.Template!).First();
        var ruleSlot = ruleWorkspace.Source.GetRuleSetSlots(
            ruleEntry.Project,
            ruleWorkspace.Compilation!,
            ruleDetail.Template!,
            TransitionKind.Kinetic,
            ruleSetEntry.TransitionId,
            0,
            5).Slots[0];
        Assert.True(ruleWorkspace.TryNavigate(
            new ModelPath(
                ModelEditorDomains.Parameterization,
                ruleTemplate.Id.Value,
                $"transitionRuleSets/kinetic/{ruleSetEntry.TransitionId:D}/{ruleSlot.RuleGeometryId}/frequencyHz"),
            NavigationIntent.FocusProperty));
        Assert.Equal(ParameterizationSectionKind.TransitionFrequencies, ruleDetail.SelectedSectionKind);
        Assert.Equal(ruleSetEntry.TransitionId, ruleDetail.Frequencies.SelectedTransition!.Entry.TransitionId);
        Assert.Equal(ruleSlot.RuleGeometryId, ruleDetail.Frequencies.SelectedRule!.Entry.RuleGeometryId);
        Assert.Equal("frequency", ruleWorkspace.PendingFocus);
    }

    [Fact]
    public async Task ProblemsClickNavigationAndUsageNavigationReachTheTemplate()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);

        workspace.NavigateToDiagnostic(new ModelPath(
            ModelEditorDomains.Parameterization,
            template.Id.Value,
            "name"));
        Assert.Equal("name", workspace.PendingFocus);
        workspace.NavigateToDiagnostic(new ModelPath(
            ModelEditorDomains.Parameterization,
            template.Id.Value,
            "modelSignature"));
        Assert.Equal("modelSignature", workspace.PendingFocus);

        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var usage = Assert.Single(
            ModelUsageIndex.Create(entry.Project).GetDependents(ModelObjectRef.CellSite(site.Id)),
            candidate => candidate.Kind == Mocassin.App.ViewModels.Editors.Usage.ModelUsageKind.ParameterizationTemplate);
        Assert.True(workspace.TryNavigate(usage.ToPath(), NavigationIntent.SelectObject));
        Assert.Equal(ParameterizationSectionKind.SiteEnergies, detail.SelectedSectionKind);
        Assert.Equal(template.Id.Value, detail.ObjectId);
    }

    [Fact]
    public async Task UsageNavigationSelectsSiteEnergiesAndGroupEnergiesSections()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var index = ModelUsageIndex.Create(entry.Project);
        var cluster = entry.Project.Model.Clusters[0];
        var groupUsage = Assert.Single(
            index.GetDependents(ModelObjectRef.Cluster(cluster.Id)),
            candidate => candidate.Kind == Mocassin.App.ViewModels.Editors.Usage.ModelUsageKind.ParameterizationTemplate);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var siteUsage = Assert.Single(
            index.GetDependents(ModelObjectRef.CellSite(site.Id)),
            candidate => candidate.Kind == Mocassin.App.ViewModels.Editors.Usage.ModelUsageKind.ParameterizationTemplate);

        detail.SelectSection(ParameterizationSectionKind.SiteEnergies);
        Assert.True(workspace.TryNavigate(siteUsage.ToPath(), NavigationIntent.SelectObject));
        Assert.Equal(ParameterizationSectionKind.SiteEnergies, detail.SelectedSectionKind);
        Assert.Equal("siteEnergies", siteUsage.Property);
        Assert.True(workspace.TryNavigate(groupUsage.ToPath(), NavigationIntent.SelectObject));
        Assert.Equal(ParameterizationSectionKind.GroupEnergies, detail.SelectedSectionKind);
        Assert.Equal("groupSets", groupUsage.Property);
    }

    [Fact]
    public async Task SitesDetailOpenDependentTemplateUsageSelectsSiteEnergiesSection()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var sites = new SitesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new StructurePreviewService(),
            new StructureValidator(),
            new ManualTimeProvider(),
            new InlineUiDispatcher());
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        Assert.True(sites.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(sites.Detail);
        var templateUsage = Assert.Single(
            detail.Dependents,
            candidate => candidate.Kind == Mocassin.App.ViewModels.Editors.Usage.ModelUsageKind.ParameterizationTemplate);
        ModelPath? navigated = null;
        sites.NavigationRequested += (_, path) => navigated = path;

        detail.OpenDependentCommand.Execute(templateUsage);

        Assert.NotNull(navigated);
        Assert.Equal(ModelEditorDomains.Parameterization, navigated!.Domain);
        Assert.Equal(templateUsage.Reference.ObjectId, navigated.ObjectId);
        Assert.Equal("siteEnergies", navigated.Property);
        using var workspace = ParameterizationTestSupport.Create(entry);
        var template = Assert.Single(entry.Project.Parameterizations);
        Assert.True(workspace.TryNavigate(navigated, NavigationIntent.SelectObject));
        var workspaceDetail = Assert.IsType<ParameterizationTemplateDetailViewModel>(workspace.Detail);
        Assert.Equal(template.Id.Value, workspaceDetail.ObjectId);
        Assert.Equal(ParameterizationSectionKind.SiteEnergies, workspaceDetail.SelectedSectionKind);
    }

    [Fact]
    public async Task StaleTemplateOrRowIdReturnsFalseAndMalformedPathIsPredicted()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        Assert.True(workspace.RequestSelection(template.Id.Value));
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);

        Assert.False(workspace.TryNavigate(
            new ModelPath(ModelEditorDomains.Parameterization, Guid.NewGuid()),
            NavigationIntent.SelectObject));
        Assert.False(workspace.TryNavigate(
            new ModelPath(ModelEditorDomains.Parameterization, Guid.NewGuid()),
            NavigationIntent.FocusProperty));
        Assert.True(workspace.TryNavigate(
            new ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                "siteEnergies/not-a-guid"),
            NavigationIntent.FocusProperty));
        Assert.True(workspace.TryNavigate(
            new ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                "unknownSubPath/anything"),
            NavigationIntent.FocusProperty));
        Assert.False(workspace.TryNavigate(
            new ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                $"stablePairSets/{new string('a', 64)}/entries/{Guid.NewGuid():D}/{Guid.NewGuid():D}/energyEv"),
            NavigationIntent.FocusProperty));
        Assert.False(workspace.TryNavigate(
            new ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                $"groupSets/{new string('a', 64)}/entries/{Guid.NewGuid():D}/energyEv"),
            NavigationIntent.FocusProperty));
        Assert.False(workspace.TryNavigate(
            new ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                $"transitionRuleSets/kinetic/{Guid.NewGuid():D}/{new string('a', 64)}/frequencyHz"),
            NavigationIntent.FocusProperty));
        Assert.Equal(template.Id.Value, detail.ObjectId);
    }

    [Fact]
    public async Task ReadOnlyNavigationReportsUnavailableCellsWithoutFocusing()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(entry.Project, isReadOnly: true));

        Assert.True(workspace.TryNavigate(
            new ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                $"siteEnergies/{site.Id.Value:D}/{oxygen.Value:D}/energyEv"),
            NavigationIntent.FocusProperty));

        var detail = Assert.IsType<ParameterizationTemplateDetailViewModel>(workspace.Detail);
        Assert.Equal(site.Id.Value, detail.SiteEnergies.Matrix.SelectedSiteId);
        Assert.True(detail.SiteEnergies.Matrix.Matrix.IsReadOnly);
        Assert.Contains("Read-only:", detail.SiteEnergies.Matrix.StatusMessage, StringComparison.Ordinal);
        Assert.Null(workspace.PendingFocus);
    }
}
