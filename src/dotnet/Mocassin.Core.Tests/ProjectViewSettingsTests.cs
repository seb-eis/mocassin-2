// SPDX-License-Identifier: MIT

using Mocassin.Core.Editing;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.Core.Tests;

/// <summary>
/// View-settings style round-trip, validation, typed editing, and non-undo persistence semantics.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ProjectViewSettingsTests
{
    [Fact]
    public void ObjectStyleRoundTripsOpacityRoughnessAndUnknownKeys()
    {
        var project = CreateProject();
        var style = new ObjectStyle(
            project.Metadata.ProjectId,
            visible: true,
            color: "#AABBCC",
            material: "matte",
            quality: "high",
            scale: 1.25,
            wireframe: false,
            [new StyleProperty("customKey", StyleValue.FromString("kept"))])
        {
            Opacity = 0.5,
            Roughness = 0.25,
        };
        var updated = project with
        {
            ViewSettings = new ViewSettings(
                project.ViewSettings.Camera,
                project.ViewSettings.RenderBox,
                project.ViewSettings.Background,
                [style]),
        };

        var loaded = ProjectJson.Deserialize(ProjectJson.Serialize(updated));
        var loadedStyle = Assert.Single(loaded.ViewSettings.ObjectStyles);
        Assert.Equal(0.5, loadedStyle.Opacity);
        Assert.Equal(0.25, loadedStyle.Roughness);
        Assert.Equal("kept", loadedStyle.AdditionalProperties.Single().Value.StringValue);
        Assert.Equal(ProjectCanonicalizer.ToCanonicalJson(updated), ProjectCanonicalizer.ToCanonicalJson(loaded));
    }

    [Theory]
    [InlineData(-0.1, null)]
    [InlineData(1.1, null)]
    [InlineData(null, -0.1)]
    [InlineData(null, 1.1)]
    public void InvalidStyleOpacityOrRoughnessReportsProj021(double? opacity, double? roughness)
    {
        var project = CreateProject();
        var style = new ObjectStyle(
            project.Metadata.ProjectId, true, null, null, null, 1.0, false, [])
        {
            Opacity = opacity,
            Roughness = roughness,
        };

        var diagnostics = ProjectValidator.Validate(project with
        {
            ViewSettings = new ViewSettings(
                project.ViewSettings.Camera,
                project.ViewSettings.RenderBox,
                project.ViewSettings.Background,
                [style]),
        });

        Assert.Contains(diagnostics, d => d.Code == ProjectDiagnosticCodes.InvalidViewSettings);
    }

    [Fact]
    public void TypedEditorViewSettingsOperationsUpdateAndValidate()
    {
        var editor = new ProjectEditor();
        var project = CreateProject();
        var camera = new CameraSettings(
            [1, 2, 3], [0, 0, 0], [0, 1, 0], CameraProjection.Orthographic, 50, 0.2, 200);
        var result = editor.SetViewCamera(project, camera);
        Assert.True(result.IsSuccess);
        Assert.Equal(CameraProjection.Orthographic, result.Project.ViewSettings.Camera.Projection);

        var box = new RenderBoxSettings([0, 0, 0], [2, 2, 2], false);
        result = editor.SetRenderBox(result.Project, box);
        Assert.True(result.IsSuccess);
        Assert.False(result.Project.ViewSettings.RenderBox.Visible);

        var style = new ObjectStyle(Guid.NewGuid(), true, "#112233", "matte", "low", 1.5, true, []);
        result = editor.SetObjectStyle(result.Project, style);
        Assert.True(result.IsSuccess);
        Assert.Single(result.Project.ViewSettings.ObjectStyles);
        Assert.Equal(result.Project.ViewSettings.ObjectStyles.Single().ObjectId, style.ObjectId);

        result = editor.RemoveObjectStyle(result.Project, style.ObjectId);
        Assert.True(result.IsSuccess);
        Assert.Empty(result.Project.ViewSettings.ObjectStyles);
    }

    [Fact]
    public void ApplyViewSettingsDoesNotPushUndoOrClearRedoAndSurvivesModelUndoRedo()
    {
        var project = CreateProject();
        var document = new ProjectDocument(project);
        var added = document.Apply("Add dummy", (e, p) => e.SetStructureName(p, "Renamed"));
        Assert.True(added.IsSuccess);
        Assert.True(document.CanUndo);

        var camera = new CameraSettings(
            [4, 5, 6], [1, 2, 3], [0, 1, 0], CameraProjection.Perspective, 40, 0.1, 100);
        var viewResult = document.ApplyViewSettings("Move camera", (e, p) => e.SetViewCamera(p, camera));
        Assert.True(viewResult.IsSuccess);
        Assert.Single(document.UndoStack);
        Assert.Empty(document.RedoStack);

        Assert.True(document.Undo());
        Assert.Equal("New Structure", document.Project.Model.Structure.Name);
        Assert.Same(camera, document.Project.ViewSettings.Camera);

        Assert.True(document.Redo());
        Assert.Equal("Renamed", document.Project.Model.Structure.Name);
        Assert.Same(camera, document.Project.ViewSettings.Camera);
        Assert.Single(document.UndoStack);
    }

    private static ProjectModel CreateProject()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return new ProjectModel(
            ProjectSchema.SchemaUri,
            ProjectSchema.CurrentVersion,
            new ProjectMetadata(
                Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f"),
                new string('a', 64),
                "View test",
                null,
                now,
                now,
                null,
                null),
            ModelDefinition.Empty,
            [],
            [],
            [],
            ViewSettings.Default);
    }

    [Fact]
    public void NonNumericLegacyOpacityAndRoughnessRemainAdditionalPropertiesAndRoundTrip()
    {
        var project = CreateProject();
        var id = project.Metadata.ProjectId;
        var json = ProjectJson.Serialize(project with
        {
            ViewSettings = new ViewSettings(
                project.ViewSettings.Camera,
                project.ViewSettings.RenderBox,
                project.ViewSettings.Background,
                [new ObjectStyle(id, true, null, null, null, 1.0, false, [])]),
        }).Replace(
            "\"wireframe\": false",
            "\"wireframe\": false,\n    \"opacity\": \"fade\",\n    \"roughness\": true",
            StringComparison.Ordinal);
        var loaded = ProjectJson.Deserialize(json);
        var style = Assert.Single(loaded.ViewSettings.ObjectStyles);
        Assert.Null(style.Opacity);
        Assert.Null(style.Roughness);
        Assert.Contains(style.AdditionalProperties, property => property.Key == "opacity" && property.Value.StringValue == "fade");
        Assert.Contains(style.AdditionalProperties, property => property.Key == "roughness" && property.Value.BooleanValue);

        var reloaded = ProjectJson.Deserialize(ProjectJson.Serialize(loaded));
        var reloadedStyle = Assert.Single(reloaded.ViewSettings.ObjectStyles);
        Assert.Contains(reloadedStyle.AdditionalProperties, property => property.Key == "opacity" && property.Value.StringValue == "fade");
        Assert.Contains(reloadedStyle.AdditionalProperties, property => property.Key == "roughness" && property.Value.BooleanValue);
    }
}
