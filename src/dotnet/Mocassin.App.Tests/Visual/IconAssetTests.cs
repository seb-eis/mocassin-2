// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Icons;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Documents;
using Mocassin.App.Views.Settings;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Projects.Templates;
using AvaloniaPath = Avalonia.Controls.Shapes.Path;

namespace Mocassin.App.Tests.Visual;

/// <summary>
/// Realized coverage for the vendored icon subset, its mapping, fill roles, missing marker, and provenance.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class IconAssetTests
{
    private static readonly string[] geometryNames = ["Build", "BuildingBlock", "Chains", "Clusters", "Dopings", "DummyPositions", "Energy", "JobTemplates", "Json", "KmcTransitions", "Lattice", "Missing", "MmcTransitions", "Model", "OccupationExchanges", "Overview", "Parameterizations", "ParticleSets", "Particles", "Project", "Simulations", "SiteEnergies", "Sites", "StableEnvironment", "StateChangeGroups", "StateChanges", "Structure", "Transitions", "UnstableEnvironments", "Welcome"];

    private static readonly IReadOnlyDictionary<string, string> expectedChecksums =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["arrows-down-up"] = "64046920e174a406b080ec61e040bf73bf231be019d92ce8caec14d2035e167d",
            ["hammer"] = "286bddc0b30f4b0b0864cf8ca871b07a9c0a16d1df1f743b2cbabb15b6d9140d",
            ["arrows-left-right"] = "84c43373542a3ac2e7de3d22ddef0c8eb61ef6ba7a270c6aca5aa493dd40f8b4",
            ["atom"] = "fcaf798c130924dd93a3de5c66ee492143ba2a2c72cd3f606a3087c597d59961",
            ["brackets-curly"] = "170562ad2b247d86bf2b5fd727cf3f96681b0cbef92aab49346ec6e235802ca9",
            ["circles-three"] = "21915c91ae1c546d8219f70046eacbdb9e96d04d8c2f135c7134e8d8ba77195b",
            ["cube"] = "7c0f13cb492d0dd212e48ab259dabec4627df32d71aa00ce31b3228c0f35112b",
            ["cube-focus"] = "b7fa0ddf7a385c3ad752a31fac52fddf98884d777c820a66d9dcbb0a8680c480",
            ["diamond"] = "7f9ebf5bb51a955c248da77b9b8a50226a7ecd81706b59e78233d7ad2a9d9d45",
            ["dots-three"] = "ca4e748007101155641ec3041cd129bb03a8030d0eed16e313b9dd75e6beac77",
            ["flask"] = "6fe1929c860962cadddc917a3d119145444537ccaee6a9d618e7d856c16f8501",
            ["grid-four"] = "9e48ec8047eb0f26a0a59ffa2dbd6cb33d972390d52197ddc37e3a56859e879c",
            ["clipboard-text"] = "1b1116133ad78d227c8d77f52856bde049dc02a351a1810d5dc91b2475cb873f",
            ["hand-waving"] = "07c4c9d18c9a4c86508fde52cddaf95aa1499552c99bfeebc404d5b991fdf41f",
            ["info"] = "438a1f319d53d86e840af73fb7b1d224c9224a437b9fa449a4e2cb45a82a3552",
            ["lightning"] = "3a50c776266b21812f8ec5b5a841a81f54aa942569a31eb03a36fb0a5bfbe66e",
            ["link"] = "526d89480e3064c614b7d46a93888c187696d7776f684527d48eb94e2d7cd5d4",
            ["list-checks"] = "b2d11fc95de627d6abe9feeced5f7e0cdce3ccdf8d9f9d2334d596b8b5cc5cc4",
            ["map-pin"] = "523f024fa467fc285d95c1db4ed6c32b640513c79780d14310bebf342b6f94fb",
            ["play-circle"] = "378c08eea12bc0dc63ee7914bcfe8b9764716abb7f760fe044c90381a3e9c3c2",
            ["push-pin"] = "64c2dc8e17ac0dc1107990c1843654804f7960c35c49acdb5df5c45286910de1",
            ["shield-check"] = "bb04d552c0baaaabd90f7eb60760cb0c7ddb7e9f47e4b76e9599ddd7dfd8eaa7",
            ["shuffle"] = "c3fdac72b005805ddf1078b858eecb55f288d7bc34573ffae276de02373bb6f2",
            ["sliders-horizontal"] = "1d937baa3bc51ec4052364edf30cf8991d550920534f5d413eb9f60535cc1916",
            ["stack"] = "ee9eaaeb345e8a28c9662cf8a59147cb86080bd922e41f143444189e0116ea7e",
            ["swap"] = "8d9a481c5042552cede51fff91e460bba77b466da65e326a51f7247de857fd28",
            ["thermometer"] = "fbe42cf4910d02a41df98cd26044da36d706c347d4656b56ce343f67d2674cde",
            ["warning"] = "047c8edbdfddb9f1692bbf56acc85b7e4649b567c60eb39470e98e4f9ddc6a2e",
        };

    [Fact]
    public Task EveryIconGeometryResourceResolvesAsStreamGeometry() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                foreach (var name in geometryNames)
                {
                    Assert.IsType<StreamGeometry>(GeometryResource(name));
                }
            });

    [Fact]
    public Task EveryShippedSurfaceRealizesItsMappedGlyph() =>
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
                    var documents = FindTabControl(window, "Document tabs");

                    var welcome = Assert.Single(documents.GetVisualDescendants().OfType<TabItem>());
                    AssertGlyph(welcome, "TabIconSlot", "Welcome", IconKeys.Welcome);

                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);

                    var projects = window.GetVisualDescendants()
                        .OfType<ListBox>()
                        .Single(control => AutomationProperties.GetName(control) == "Open projects");
                    var row = Assert.Single(projects.GetVisualDescendants().OfType<ListBoxItem>());
                    AssertGlyph(row, "ProjectRowIconSlot", "Project", IconKeys.Project);

                    var tree = FindTree(window);
                    var nodes = tree.GetVisualDescendants().OfType<TreeViewItem>().ToList();
                    Assert.Equal(31, nodes.Count);
                    AssertGlyph(nodes[0], "NodeIconSlot", "Overview", IconKeys.Overview);
                    AssertGlyph(nodes[1], "NodeIconSlot", "Json", IconKeys.Json);
                    var missingGeometry = GeometryResource("Missing");
                    foreach (var node in nodes)
                    {
                        var slot = OwnSlot(node, "NodeIconSlot");
                        Assert.True(slot.IsEffectivelyVisible);
                        var icon = Assert.IsAssignableFrom<AppIcon>(slot.Content);
                        Assert.True(IconKeys.IsKnown(icon.Key), $"Unresolved explorer icon key '{icon.Key}'.");
                        Assert.NotSame(missingGeometry, VisibleGlyph(slot).Data);
                    }

                    await shell.Navigation.NavigateToAsync(
                        new ModelPath("project", entry.Id, "overview"),
                        NavigationIntent.Activate);
                    await shell.Navigation.NavigateToAsync(
                        new ModelPath("project", entry.Id, "json"),
                        NavigationIntent.Activate);
                    HeadlessSession.Pump(window);

                    var tabs = documents.GetVisualDescendants().OfType<TabItem>().ToList();
                    Assert.Equal(2, tabs.Count);
                    AssertGlyph(FindDocumentTab(tabs, DocumentKinds.ProjectOverview), "TabIconSlot",
                        "Overview", IconKeys.Overview);
                    AssertGlyph(FindDocumentTab(tabs, DocumentKinds.ProjectJson), "TabIconSlot",
                        "Json", IconKeys.Json);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Parameterization, Guid.Empty),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    tabs = documents.GetVisualDescendants().OfType<TabItem>().ToList();
                    AssertGlyph(
                        FindDocumentTab(tabs, DocumentKinds.ParameterizationWorkspace),
                        "TabIconSlot",
                        "Parameterizations",
                        IconKeys.Parameterizations);
                    var workspaceIconSlot = OwnSlot(nodes[20], "NodeIconSlot");
                    Assert.True(workspaceIconSlot.IsEffectivelyVisible);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task FillRolesFollowStateAndTheme() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var appearance = new ApplicationAppearance();
                foreach (var settings in new[]
                {
                    new AppSettings { Theme = ThemeSelection.Light },
                    new AppSettings { Theme = ThemeSelection.Dark },
                    new AppSettings
                    {
                        Theme = ThemeSelection.Dark,
                        HighContrast = true,
                        Density = Density.Compact,
                    },
                })
                {
                    using var workspace = new TempWorkspace();
                    using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                    appearance.Apply(settings);
                    var window = host.Services.GetRequiredService<ShellWindow>();
                    window.Show();
                    HeadlessSession.Pump(window);

                    try
                    {
                        var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                        var entry = await ProjectFixtures.LoadCeriaAsync();
                        shell.Workspace.Add(entry);
                        var second = CreateBlankEntry("Second");
                        shell.Workspace.Add(second);
                        await shell.Navigation.NavigateToAsync(
                            new ModelPath("project", entry.Id, "overview"),
                            NavigationIntent.Activate);
                        await shell.Navigation.NavigateToAsync(
                            new ModelPath("project", entry.Id, "json"),
                            NavigationIntent.Activate);
                        shell.Explorer.SelectedNode = shell.Explorer.Nodes[0];
                        HeadlessSession.Pump(window);

                        var documents = FindTabControl(window, "Document tabs");
                        var tabs = documents.GetVisualDescendants().OfType<TabItem>().ToList();
                        var projects = window.GetVisualDescendants()
                            .OfType<ListBox>()
                            .Single(control => AutomationProperties.GetName(control) == "Open projects");

                        foreach (var tab in tabs)
                        {
                            AssertGlyphFill(
                                tab,
                                "TabIconSlot",
                                tab.IsSelected ? "Mocassin.TabActiveForeground" : "Mocassin.TabInactiveForeground");
                        }

                        var nodes = FindTree(window).GetVisualDescendants().OfType<TreeViewItem>().ToList();
                        Assert.Equal(31, nodes.Count);
                        AssertGlyphFill(nodes[0], "NodeIconSlot", "Mocassin.SelectedForeground");
                        AssertGlyphFill(nodes[1], "NodeIconSlot", "Mocassin.ForegroundMutedBrush");
                        foreach (var node in nodes.Skip(2))
                        {
                            AssertGlyphFillOnSlot(
                                OwnSlot(node, "NodeIconSlot"),
                                "Mocassin.ForegroundMutedBrush");
                        }

                        var rows = projects.GetVisualDescendants().OfType<ListBoxItem>().ToList();
                        Assert.Equal(2, rows.Count);
                        AssertGlyphFill(rows[0], "ProjectRowIconSlot", "Mocassin.SelectedForeground");
                        AssertGlyphFill(rows[1], "ProjectRowIconSlot", "Mocassin.ForegroundMutedBrush");
                        Assert.True(rows[0].IsSelected);
                        Assert.False(rows[1].IsSelected);

                        shell.Workspace.Activate(second);
                        HeadlessSession.Pump(window);
                        rows = projects.GetVisualDescendants().OfType<ListBoxItem>().ToList();
                        AssertGlyphFill(rows[0], "ProjectRowIconSlot", "Mocassin.ForegroundMutedBrush");
                        AssertGlyphFill(rows[1], "ProjectRowIconSlot", "Mocassin.SelectedForeground");
                    }
                    finally
                    {
                        window.Close();
                    }
                }
            });

    [Fact]
    public Task AnUnresolvedKeyRendersTheMissingMarkerAndNoShippedSurfaceDoes() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var probe = new Window { Width = 80, Height = 80 };
                var probeSlot = new ContentControl
                {
                    Name = "TabIconSlot",
                    Width = 16,
                    Height = 16,
                    Content = new AppIcon("future-surface"),
                };
                probe.Content = probeSlot;
                probe.Show();
                HeadlessSession.Pump(probe);
                try
                {
                    var glyph = VisibleGlyph(probeSlot);
                    Assert.Same(GeometryResource("Missing"), glyph.Data);
                    Assert.Equal(
                        ResourceBrush("Mocassin.ErrorForeground").Color,
                        Assert.IsAssignableFrom<ISolidColorBrush>(glyph.Fill).Color);
                }
                finally
                {
                    probe.Close();
                }

                using var shellWorkspace = new TempWorkspace();
                using var shellHost = AppHost.Build(new AppStartupOptions { DataDirectory = shellWorkspace.Path });
                var window = shellHost.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);

                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    await shell.Navigation.NavigateToAsync(
                        new ModelPath("project", entry.Id, "overview"),
                        NavigationIntent.Activate);
                    await shell.Navigation.NavigateToAsync(
                        new ModelPath("project", entry.Id, "json"),
                        NavigationIntent.Activate);
                    HeadlessSession.Pump(window);

                    var slots = window.GetVisualDescendants()
                        .OfType<ContentControl>()
                        .Where(control => control.Name is "TabIconSlot" or "NodeIconSlot" or "ProjectRowIconSlot")
                        .Where(control => control.IsEffectivelyVisible)
                        .ToList();
                    Assert.NotEmpty(slots);
                    var missing = GeometryResource("Missing");
                    var error = ResourceBrush("Mocassin.ErrorForeground").Color;
                    foreach (var slot in slots)
                    {
                        var glyph = VisibleGlyph(slot);
                        Assert.NotSame(missing, glyph.Data);
                        Assert.NotEqual(error, Assert.IsAssignableFrom<ISolidColorBrush>(glyph.Fill).Color);
                    }
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ExcludedSurfacesStayTextOnly() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);

                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    AssertNoIconSlot(window.GetVisualDescendants().OfType<WelcomeDocumentView>().Single());

                    shell.Settings.Open();
                    HeadlessSession.Pump(window);
                    AssertNoIconSlot(window.GetVisualDescendants().OfType<SettingsDialogView>().Single());
                }
                finally
                {
                    window.Close();
                }

                var views = RepositoryPaths.Combine("src", "dotnet", "Mocassin.App.Views");
                var excludedFiles = Directory.EnumerateFiles(Path.Combine(views, "Dialogs"), "*.axaml")
                    .Append(Path.Combine(views, "Notifications", "NotificationHostView.axaml"))
                    .Append(Path.Combine(views, "Settings", "SettingsDialogView.axaml"))
                    .Append(Path.Combine(views, "Documents", "WelcomeDocumentView.axaml"));
                foreach (var file in excludedFiles)
                {
                    var text = File.ReadAllText(file);
                    Assert.DoesNotContain("TabIconSlot", text, StringComparison.Ordinal);
                    Assert.DoesNotContain("NodeIconSlot", text, StringComparison.Ordinal);
                    Assert.DoesNotContain("ProjectRowIconSlot", text, StringComparison.Ordinal);
                }
            });

    [Fact]
    public void ProvenanceAndLicenceArePinnedAndMachineChecked()
    {
        var icons = RepositoryPaths.Combine("src", "dotnet", "Mocassin.App.Views", "Icons");
        var axaml = File.ReadAllText(Path.Combine(icons, "Icons.axaml"));
        var provenance = File.ReadAllText(Path.Combine(icons, "IconsProvenance.md"));
        var licencePath = Path.Combine(icons, "PhosphorLicense.txt");
        var licence = File.ReadAllText(licencePath);
        var notice = File.ReadAllText(RepositoryPaths.Combine("NOTICE.md"));
        var converter = File.ReadAllText(Path.Combine(icons, "IconGeometryConverter.cs"));

        Assert.Contains("SPDX-License-Identifier: MIT", axaml, StringComparison.Ordinal);
        Assert.Contains("2b75f3ad12b420c9504ef05df8d2564a28f8500e", axaml, StringComparison.Ordinal);
        Assert.Contains("2b75f3ad12b420c9504ef05df8d2564a28f8500e", provenance, StringComparison.Ordinal);
        Assert.Contains("2b75f3ad12b420c9504ef05df8d2564a28f8500e", notice, StringComparison.Ordinal);

        var resources = Regex.Matches(axaml, "x:Key=\"Mocassin\\.Icon\\.(?<name>[A-Za-z]+)\"")
            .Select(match => match.Groups["name"].Value)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(
            geometryNames.OrderBy(name => name, StringComparer.Ordinal),
            resources);

        string[] keys = [
            "welcome",
            "overview",
            "json",
            "project",
            "model",
            "particles",
            "particleSets",
            "structure",
            "sites",
            "dummyPositions",
            "transitions",
            "stateChanges",
            "stateChangeGroups",
            "chains",
            "kmcTransitions",
            "mmcTransitions",
            "energy",
            "stableEnvironment",
            "unstableEnvironments",
            "clusters",
            "parameterizations",
            "siteEnergies",
            "lattice",
            "buildingBlock",
            "occupationExchanges",
            "dopings",
            "simulations",
            "jobTemplates",
            "build",
        ];
        foreach (var key in keys)
        {
            Assert.Contains($"`{key}`", provenance, StringComparison.Ordinal);
        }

        foreach (var (name, checksum) in expectedChecksums)
        {
            Assert.Matches(new Regex($"`{Regex.Escape(name)}`[^\\n]*`{checksum}`"), provenance);
        }

        var listed = Regex.Matches(provenance, "\\b(?<hash>[0-9a-f]{64})\\b")
            .Select(match => match.Groups["hash"].Value)
            .ToList();
        Assert.All(expectedChecksums.Values, checksum => Assert.Contains(checksum, listed));

        Assert.Contains("MIT License", licence, StringComparison.Ordinal);
        Assert.Contains("Copyright (c) 2023 Phosphor Icons", licence, StringComparison.Ordinal);
        Assert.Equal(
            "b5b1f1da112d18ea2147decfd48ddc1bf2b5aeb6c265381579340e95b15a2bb2",
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(licencePath))).ToLowerInvariant());

        Assert.Contains("Phosphor Icons (vendored icon subset)", notice, StringComparison.Ordinal);
        Assert.Contains("IconsProvenance.md", notice, StringComparison.Ordinal);
        Assert.DoesNotContain("HttpClient", converter, StringComparison.Ordinal);
        Assert.DoesNotContain("WebRequest", converter, StringComparison.Ordinal);
        Assert.DoesNotContain("new Uri(", converter, StringComparison.Ordinal);
    }

    private static ProjectWorkspaceEntry CreateBlankEntry(string name)
    {
        var project = ProjectTemplateFactory.CreateProject(
            ProjectTemplateKind.Blank,
            name,
            DateTimeOffset.UnixEpoch);
        return new ProjectWorkspaceEntry(project, $"/tmp/icon-pass-{name}.mocprj");
    }

    private static TabItem FindDocumentTab(IEnumerable<TabItem> tabs, string kind) =>
        tabs.Single(tab => tab.Header is DocumentViewModel document
            && string.Equals(document.Key.Kind, kind, StringComparison.Ordinal));

    private static TabControl FindTabControl(Window window, string name) =>
        window.GetVisualDescendants()
            .OfType<TabControl>()
            .Single(control => AutomationProperties.GetName(control) == name);

    private static TreeView FindTree(Window window) =>
        window.GetVisualDescendants()
            .OfType<TreeView>()
            .Single(control => AutomationProperties.GetName(control) == "Project explorer");

    private static ContentControl FindSlot(Control ancestor, string name) =>
        ancestor.GetVisualDescendants()
            .OfType<ContentControl>()
            .Single(control => control.Name == name);

    private static ContentControl OwnSlot(Control ancestor, string name) =>
        ancestor.GetVisualDescendants()
            .OfType<ContentControl>()
            .Single(control => control.Name == name
                && control.FindAncestorOfType<TreeViewItem>() == ancestor);

    private static void AssertGlyph(Control ancestor, string slotName, string geometryName, string key)
    {
        var slot = FindSlot(ancestor, slotName);
        Assert.True(slot.IsEffectivelyVisible, $"{slotName} is collapsed.");
        var icon = Assert.IsType<AppIcon>(slot.Content);
        Assert.Equal(key, icon.Key);
        var glyph = VisibleGlyph(slot);
        Assert.Same(GeometryResource(geometryName), glyph.Data);
    }

    private static void AssertGlyphFill(Control ancestor, string slotName, string role)
    {
        var slot = FindSlot(ancestor, slotName);
        AssertGlyphFillOnSlot(slot, role);
    }

    private static void AssertGlyphFillOnSlot(ContentControl slot, string role)
    {
        Assert.Equal(
            ResourceBrush(role).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(slot.Foreground).Color);
        var glyph = VisibleGlyph(slot);
        Assert.Equal(
            ResourceBrush(role).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(glyph.Fill).Color);
    }

    private static AvaloniaPath VisibleGlyph(ContentControl slot) =>
        Assert.Single(slot.GetVisualDescendants().OfType<AvaloniaPath>(), path => path.IsVisible);

    private static void AssertNoIconSlot(Avalonia.Visual ancestor)
    {
        Assert.DoesNotContain(
            ancestor.GetVisualDescendants().OfType<ContentControl>(),
            control => control.Name is "TabIconSlot" or "NodeIconSlot" or "ProjectRowIconSlot");
    }

    private static StreamGeometry GeometryResource(string name) =>
        Assert.IsType<StreamGeometry>(
            Application.Current is { } application
            && application.TryFindResource("Mocassin.Icon." + name, out var value)
                ? value
                : null);

    private static SolidColorBrush ResourceBrush(string key) =>
        Assert.IsType<SolidColorBrush>(
            Application.Current is { } application
            && application.TryFindResource(key, application.ActualThemeVariant, out var value)
                ? value
                : null);
}
