// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Viewer.Settings;
using Mocassin.Core.Model;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Camera persistence conversion, placeholder auto-frame rules, non-undo view settings, and read-only refusal.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerCameraTests
{
    [Fact]
    public void DefaultPlaceholderCameraIsNotPersistedAndValidCameraRoundTrips()
    {
        Assert.Null(ViewerCameraMapper.TryCreate(ViewSettings.Default.Camera));
        var camera = new Mocassin.Rendering.Cameras.Camera(
            new System.Numerics.Vector3(4, 5, 6),
            new System.Numerics.Vector3(1, 2, 3),
            System.Numerics.Vector3.UnitY,
            Mocassin.Rendering.Cameras.ProjectionMode.Orthographic,
            55,
            0.5,
            500);
        var settings = ViewerCameraMapper.ToSettings(camera);
        var roundTrip = ViewerCameraMapper.TryCreate(settings);
        Assert.NotNull(roundTrip);
        Assert.Equal(camera.Position, roundTrip!.Position);
        Assert.Equal(camera.Target, roundTrip.Target);
        Assert.Equal(camera.Projection, roundTrip.Projection);
        Assert.False(ViewerCameraMapper.IsPlaceholderDefault(settings));
    }

    [Fact]
    public async Task ViewSettingsWriterIsNonUndoPreservesRedoAndSurvivesModelUndoRedo()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var document = entry.Session.Document;
        var coordinator = entry.Session.EditCoordinator;
        var writer = new ViewSettingsWriter(coordinator);
        var originalName = document.Project.Model.Structure.Name;
        coordinator.Apply(
            "Rename structure",
            (editor, project) => editor.SetStructureName(project, "Renamed"));
        Assert.Single(document.UndoStack);
        var redoBefore = document.RedoStack.Length;
        var camera = new CameraSettings(
            [1, 2, 3], [0, 0, 0], [0, 1, 0], CameraProjection.Perspective, 45, 0.1, 1000);
        writer.StageCamera(camera);
        Assert.True(writer.HasPendingCamera);
        var flushed = writer.Flush();
        Assert.NotNull(flushed);
        Assert.Equal(EditApplyOutcome.Applied, flushed!.Outcome);
        Assert.Single(document.UndoStack);
        Assert.Equal(redoBefore, document.RedoStack.Length);
        Assert.Equal(camera, document.Project.ViewSettings.Camera);
        Assert.True(document.IsDirty);

        Assert.True(document.Undo());
        Assert.Equal(camera, document.Project.ViewSettings.Camera);
        Assert.Equal(originalName, document.Project.Model.Structure.Name);
        Assert.True(document.Redo());
        Assert.Equal(camera, document.Project.ViewSettings.Camera);
        Assert.Equal("Renamed", document.Project.Model.Structure.Name);

        var style = new ObjectStyle(Guid.NewGuid(), true, "#AABBCC", "matte", "high", 1.2, false, [])
        {
            Opacity = 0.5,
            Roughness = 0.25,
        };
        Assert.Equal(EditApplyOutcome.Applied, writer.SetObjectStyle(style).Outcome);
        Assert.Single(document.Project.ViewSettings.ObjectStyles);
        Assert.Equal(EditApplyOutcome.Applied, writer.RemoveObjectStyle(style.ObjectId).Outcome);
        Assert.Empty(document.Project.ViewSettings.ObjectStyles);
        Assert.Equal(EditApplyOutcome.Applied, writer.SetBackground("dark").Outcome);
        Assert.Equal("dark", document.Project.ViewSettings.Background);
        Assert.Equal(EditApplyOutcome.Applied, writer.ResetObjectStyles().Outcome);
        writer.Dispose();
    }

    [Fact]
    public async Task ReadOnlyCoordinatorRefusesViewSettingsWrites()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var readOnlyEntry = new Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry(
            entry.Project,
            entry.Path,
            isReadOnly: true);
        var writer = new ViewSettingsWriter(readOnlyEntry.Session.EditCoordinator);
        var before = readOnlyEntry.Project.ViewSettings.Camera;
        writer.StageCamera(new CameraSettings(
            [1, 2, 3], [0, 0, 0], [0, 1, 0], CameraProjection.Perspective, 45, 0.1, 1000));
        Assert.Null(writer.Flush());
        var result = writer.SetBackground("dark");
        Assert.Equal(EditApplyOutcome.ReadOnly, result.Outcome);
        Assert.Equal(before, readOnlyEntry.Project.ViewSettings.Camera);
        Assert.Null(readOnlyEntry.Project.ViewSettings.Background);
    }
}
