// SPDX-License-Identifier: MIT

using System.Text.Json;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Consoles;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Settings.Json;
using Mocassin.App.ViewModels.Viewer.Settings;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.App.ViewModels.Viewer.Document;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Rendering.Scenes;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// App-local viewer settings round-trip/presets and persisted opacity/roughness/PROJ021 behavior.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerStyleSettingsTests
{
    [Fact]
    public void ViewerSettingsRoundTripAndPresetsDoNotTouchProjectStyles()
    {
        var settings = AppSettings.Default with
        {
            Viewer = ViewerSettings.Default with
            {
                Quality = ViewerQualityPreset.High,
                EmbeddedPreviewQuality = ViewerQualityPreset.Low,
                ColorBlindSafePalette = true,
                ShowLabels = true,
                AtomScale = 1.25,
                BondRadius = 1.1,
                ArrowThickness = 1.2,
                DefaultBackground = "dark",
                Preset = "Interactions",
            },
        };
        var json = JsonSerializer.Serialize(settings, AppSettingsJsonContext.Default.AppSettings);
        var result = AppSettingsJsonReader.Read(json);
        Assert.False(result.IsFatal);
        Assert.Equal(ViewerQualityPreset.High, result.Settings.Viewer.Quality);
        Assert.Equal(ViewerQualityPreset.Low, result.Settings.Viewer.EmbeddedPreviewQuality);
        Assert.True(result.Settings.Viewer.ColorBlindSafePalette);
        Assert.Equal(1.25, result.Settings.Viewer.AtomScale);
        Assert.Equal("dark", result.Settings.Viewer.DefaultBackground);
        Assert.Equal("Interactions", result.Settings.Viewer.Preset);

        var projectStyle = new ObjectStyle(Guid.NewGuid(), true, "#112233", "matte", "high", 1.5, false, []);
        var project = CreateProject() with
        {
            ViewSettings = new ViewSettings(
                ViewSettings.Default.Camera,
                ViewSettings.Default.RenderBox,
                "theme",
                [projectStyle]),
        };
        var before = ProjectCanonicalizer.ToCanonicalJson(project);
        var interactions = result.Settings.Viewer.ApplyPreset("Interactions");
        Assert.Equal("Interactions", interactions.Preset);
        Assert.True(interactions.ShowPairs);
        Assert.True(interactions.ShowClusters);
        Assert.False(interactions.ShowTransitions);
        var reset = interactions.ApplyPreset("Structure");
        Assert.False(reset.ShowPairs);
        Assert.Equal(before, ProjectCanonicalizer.ToCanonicalJson(project));
        Assert.Single(project.ViewSettings.ObjectStyles);
    }

    [Fact]
    public void ViewerSettingsReaderIsTolerantWithDefaultsAndWarnings()
    {
        var result = AppSettingsJsonReader.Read(
            """{"format":"mocassin.settings","viewer":{"quality":"bogus","atomScale":99,"labels":"yes","background":"light","preset":"Publication"}}""");
        Assert.False(result.IsFatal);
        Assert.Equal(ViewerQualityPreset.Medium, result.Settings.Viewer.Quality);
        Assert.Equal(1.0, result.Settings.Viewer.AtomScale);
        Assert.False(result.Settings.Viewer.ShowLabels);
        Assert.Equal("light", result.Settings.Viewer.DefaultBackground);
        Assert.Equal("Publication", result.Settings.Viewer.Preset);
        Assert.NotEmpty(result.Warnings);
    }

    [Fact]
    public void OpacityRoughnessRoundTripAndUnknownKeysSurviveAndInvalidRangesReportProj021()
    {
        var project = CreateProject();
        var style = new ObjectStyle(Guid.NewGuid(), true, "#AABBCC", "glossy", "high", 1.1, false,
            [new StyleProperty("futureKey", StyleValue.FromBoolean(true))])
        {
            Opacity = 0.4,
            Roughness = 0.7,
        };
        var updated = project with
        {
            ViewSettings = new ViewSettings(
                project.ViewSettings.Camera,
                project.ViewSettings.RenderBox,
                null,
                [style]),
        };
        var loaded = ProjectJson.Deserialize(ProjectJson.Serialize(updated));
        var loadedStyle = Assert.Single(loaded.ViewSettings.ObjectStyles);
        Assert.Equal(0.4, loadedStyle.Opacity);
        Assert.Equal(0.7, loadedStyle.Roughness);
        Assert.True(loadedStyle.AdditionalProperties.Single().Value.BooleanValue);
        Assert.Equal(ProjectCanonicalizer.ToCanonicalJson(updated), ProjectCanonicalizer.ToCanonicalJson(loaded));

        var invalid = new ObjectStyle(Guid.NewGuid(), true, null, null, null, 1, false, [])
        {
            Opacity = 1.5,
            Roughness = -0.1,
        };
        var diagnostics = ProjectValidator.Validate(project with
        {
            ViewSettings = new ViewSettings(
                project.ViewSettings.Camera,
                project.ViewSettings.RenderBox,
                null,
                [invalid]),
        });
        Assert.Equal(2, diagnostics.Count(diagnostic => diagnostic.Code == ProjectDiagnosticCodes.InvalidViewSettings));
    }

    private static Project CreateProject()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return new Project(
            ProjectSchema.SchemaUri,
            ProjectSchema.CurrentVersion,
            new ProjectMetadata(Guid.NewGuid(), new string('a', 64), "Style test", null, now, now, null, null),
            ModelDefinition.Empty,
            [],
            [],
            [],
            ViewSettings.Default);
    }

    [Fact]
    public async Task ViewerDocumentPresetAndResetCommandsUpdateOnlyAppLocalSettettings()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var store = new Mocassin.App.Tests.TestSupport.InMemorySettingsStore();
        var settings = new SettingsService(store, AppSettingsLoadResult.Missing());
        var selection = new Mocassin.App.ViewModels.Viewer.ProjectObjectSelection();
        var viewer = new Mocassin.App.ViewModels.Viewer.ViewerInstanceViewModel(
            ViewerTestSupport.CreateSceneService(),
            new Mocassin.App.ViewModels.Viewer.SoftwareViewerRenderSession(),
            selection);
        var writer = new Mocassin.App.ViewModels.Viewer.Settings.ViewSettingsWriter(entry.Session.EditCoordinator);
        using var document = new Mocassin.App.ViewModels.Viewer.Document.ViewerDocumentViewModel(
            entry,
            viewer,
            writer,
            selection,
            new FakeStorageService(),
            new RecordingClipboardService(),
            new ConsoleService(new InlineUiDispatcher(), TimeProvider.System),
            settings);
        await document.EnsureInitializedAsync();
        var before = ProjectCanonicalizer.ToCanonicalJson(entry.Project);
        document.SelectedPreset = "Publication";
        await document.ApplyPresetCommand.ExecuteAsync(null);
        Assert.Equal("Publication", settings.Current.Viewer.Preset);
        Assert.Equal("transparent", settings.Current.Viewer.DefaultBackground);
        Assert.Equal(before, ProjectCanonicalizer.ToCanonicalJson(entry.Project));
        await document.ResetViewerPreferencesCommand.ExecuteAsync(null);
        Assert.Equal(ViewerSettings.Default, settings.Current.Viewer);
        Assert.Equal(before, ProjectCanonicalizer.ToCanonicalJson(entry.Project));
    }

    [Fact]
    public async Task ViewerDocumentSelectedStyleCommandPersistsOpacityRoughnessAndResetRemovesEntry()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var document = ViewerTestSupport.CreateDocument(entry);
        await document.EnsureInitializedAsync();
        var site = entry.Project.Structure.Sites.First();
        document.Viewer.SetSelectedTag(new Mocassin.Rendering.Scenes.SceneTag("cellSite", site.Id.Value));
        Assert.True(document.HasSelectedObjectStyle);
        document.SelectedStyleColor = "#112233";
        document.SelectedStyleOpacity = "0.45";
        document.SelectedStyleRoughness = "0.35";
        document.SelectedStyleWireframe = true;
        document.ApplySelectedObjectStyleCommand.Execute(null);
        var style = Assert.Single(entry.Project.ViewSettings.ObjectStyles);
        Assert.Equal(site.Id.Value, style.ObjectId);
        Assert.Equal("#112233", style.Color);
        Assert.Equal(0.45, style.Opacity);
        Assert.Equal(0.35, style.Roughness);
        Assert.True(style.Wireframe);
        Assert.Null(document.StyleError);
        document.ResetSelectedObjectStyleCommand.Execute(null);
        Assert.Empty(entry.Project.ViewSettings.ObjectStyles);
        document.SelectedStyleOpacity = "2";
        document.ApplySelectedObjectStyleCommand.Execute(null);
        Assert.NotNull(document.StyleError);
        Assert.Empty(entry.Project.ViewSettings.ObjectStyles);
        document.Dispose();
    }

    [Fact]
    public async Task AppLocalViewerPreferencesAreWiredIntoFullAndEmbeddedScenes()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var store = new InMemorySettingsStore();
        var settings = new SettingsService(store, AppSettingsLoadResult.Missing());
        await settings.MutateAsync(current => current with
        {
            Viewer = current.Viewer with
            {
                Quality = ViewerQualityPreset.High,
                EmbeddedPreviewQuality = ViewerQualityPreset.High,
                ShowRenderStats = true,
                ShowViewCube = false,
                LightingPreset = LightingPreset.Studio,
                ColorBlindSafePalette = true,
                AtomScale = 2.0,
                BondRadius = 0.5,
                ArrowThickness = 1.5,
                DefaultBackground = "dark",
            },
        });
        var selection = new Mocassin.App.ViewModels.Viewer.ProjectObjectSelection();
        var viewer = new Mocassin.App.ViewModels.Viewer.ViewerInstanceViewModel(
            new ViewerSceneService(new ViewerSceneBuilder(new Mocassin.Packages.Visualization.ViewerModelService()), settings),
            new Mocassin.App.ViewModels.Viewer.SoftwareViewerRenderSession(),
            selection);
        var writer = new Mocassin.App.ViewModels.Viewer.Settings.ViewSettingsWriter(entry.Session.EditCoordinator);
        using var document = new ViewerDocumentViewModel(
            entry,
            viewer,
            writer,
            selection,
            new FakeStorageService(),
            new RecordingClipboardService(),
            new ConsoleService(new InlineUiDispatcher(), TimeProvider.System),
            settings);
        await document.EnsureInitializedAsync();
        Assert.True(document.Viewer.ShowRenderStats);
        var presentation = document.CreateRequest().Presentation;
        Assert.False(presentation.ShowViewCube);
        Assert.Equal(2.0, presentation.AtomScale);
        Assert.Equal(0.5, presentation.BondRadius);
        Assert.Equal(1.5, presentation.ArrowThickness);
        Assert.Equal(LightingPreset.Studio, presentation.LightingPreset);
        Assert.True(presentation.ColorBlindSafePalette);
        Assert.Equal(new RenderColor(24, 27, 34), presentation.Background);
        Assert.False(document.Viewer.Result!.Scene!.Guides.ViewCube);

        var embeddedRequest = ViewerTestSupport.ProjectRequest(
            entry,
            ViewerScenePresentation.Embedded with { ShowTransitions = false, ShowPairs = false, ShowClusters = false, Quality = 0 });
        var embeddedService = new ViewerSceneService(new ViewerSceneBuilder(new Mocassin.Packages.Visualization.ViewerModelService()), settings);
        var embedded = await embeddedService.GetSceneAsync(embeddedRequest);
        var atomNode = embedded.Scene!.Nodes.First(static node => node.Category == "Atom");
        Assert.Equal(2, atomNode.Mesh.SubdivisionLevel);
    }
}
