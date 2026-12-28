// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Picking;
using Mocassin.Rendering.Scenes;

namespace Mocassin.App.ViewModels.Viewer;

/// <summary>
/// Picking, selection, camera navigation, and orientation interaction for one viewer instance.
/// </summary>
internal sealed partial class ViewerInstanceViewModel
{
    /// <summary>
    /// Sets a selected tag from editor/tree synchronization.
    /// </summary>
    public void SetSelectedTag(SceneTag? tag, bool additive = false)
    {
        if (tag is null)
        {
            ClearSelection();
            return;
        }

        if (tagValidator is not null && !tagValidator(tag))
        {
            DropStaleSelection(tag);
            return;
        }

        var tags = additive && !Selection.Tags.IsDefaultOrEmpty
            ? Selection.Tags.Contains(tag)
                ? Selection.Tags.Remove(tag)
                : Selection.Tags.Add(tag)
            : [tag];
        Selection = Selection with { Tags = tags };
        if (selectionBus is not null && tags.Length == 1)
        {
            selectionBus.Publish(tag);
        }

        selectionAdapter?.Selected?.Invoke(tag);
    }

    /// <summary>
    /// Sets the hovered tag.
    /// </summary>
    public void SetHoveredTag(SceneTag? tag)
    {
        if (Equals(Selection.Hovered, tag))
        {
            return;
        }

        Selection = Selection with { Hovered = tag };
        selectionAdapter?.Hovered?.Invoke(tag);
    }

    /// <summary>
    /// Clears the current selection.
    /// </summary>
    public void ClearSelection()
    {
        Selection = Selection with { Tags = [] };
        selectionAdapter?.Selected?.Invoke(null);
        if (selectionBus is not null && selectionBus.Current is not null)
        {
            selectionBus.Publish(null);
        }
    }

    /// <summary>
    /// Performs one CPU ray pick at NDC coordinates.
    /// </summary>
    public PickResult? Pick(float ndcX, float ndcY, float aspect, bool additive = false)
    {
        if (picker is null)
        {
            return null;
        }

        var hit = picker.Pick(Camera, ndcX, ndcY, aspect);
        SetHoveredTag(hit?.Tag);
        if (hit is null)
        {
            if (!additive)
            {
                ClearSelection();
            }

            return null;
        }

        if (hit.Tag is not null)
        {
            SetSelectedTag(hit.Tag, additive);
            if (!additive && Equals(Selection.Primary, hit.Tag))
            {
                SelectionActivated?.Invoke(this, hit.Tag);
            }
        }

        return hit;
    }

    /// <summary>
    /// Activates the current primary selection (for example from a double-click).
    /// </summary>
    public void ActivateSelection()
    {
        if (Selection.Primary is { } tag)
        {
            SelectionActivated?.Invoke(this, tag);
        }
    }

    /// <summary>
    /// Orbits the camera and pushes a new live frame.
    /// </summary>
    public void Orbit(float deltaYawDegrees, float deltaPitchDegrees)
    {
        CancelCameraAnimation();
        hasUserCamera = true;
        Camera = Camera.Orbit(deltaYawDegrees, deltaPitchDegrees);
        PushRender();
        RaiseCameraChanged();
    }

    /// <summary>
    /// Pans the camera and pushes a new live frame.
    /// </summary>
    public void Pan(float deltaRight, float deltaUp)
    {
        CancelCameraAnimation();
        hasUserCamera = true;
        Camera = Camera.Pan(deltaRight, deltaUp);
        PushRender();
        RaiseCameraChanged();
    }

    /// <summary>
    /// Zooms the camera and pushes a new live frame.
    /// </summary>
    public void Zoom(float wheelDelta)
    {
        CancelCameraAnimation();
        hasUserCamera = true;
        Camera = Camera.Dolly(wheelDelta);
        PushRender();
        RaiseCameraChanged();
    }

    /// <summary>
    /// Resets to the framed scene camera.
    /// </summary>
    public void ResetCamera()
    {
        hasUserCamera = false;
        if (scene is not null)
        {
            MoveCamera(Camera.FrameBounds(ComputeSceneBounds(scene), 1f));
        }
    }

    /// <summary>
    /// Frames the whole scene.
    /// </summary>
    public void FrameAll()
    {
        if (scene is null)
        {
            return;
        }

        hasUserCamera = true;
        MoveCamera(Camera.FrameBounds(ComputeSceneBounds(scene), 1f));
    }

    /// <summary>
    /// Frames the current selection.
    /// </summary>
    public void FrameSelection()
    {
        if (scene is null || Selection.Primary is null)
        {
            return;
        }

        var bounds = BoundsOfTag(scene, Selection.Primary);
        if (bounds.IsEmpty)
        {
            bounds = ComputeSceneBounds(scene);
        }

        hasUserCamera = true;
        MoveCamera(Camera.FrameBounds(bounds, 1f, 0.35f));
    }

    /// <summary>
    /// Toggles perspective and orthographic projection.
    /// </summary>
    public void ToggleProjection()
    {
        CancelCameraAnimation();
        hasUserCamera = true;
        Camera = Camera.WithProjection(
            Camera.Projection == ProjectionMode.Perspective
                ? ProjectionMode.Orthographic
                : ProjectionMode.Perspective);
        PushRender();
        RaiseCameraChanged();
    }

    /// <summary>
    /// Applies an orientation preset for embedded previews.
    /// </summary>
    public void ApplyOrientation(string orientation)
    {
        selectedOrientation = orientation;
        OnPropertyChanged(nameof(SelectedOrientation));
        if (scene is null)
        {
            return;
        }

        var bounds = ComputeSceneBounds(scene);
        var center = bounds.IsEmpty ? Vector3.Zero : bounds.Center;
        var radius = bounds.IsEmpty ? 5f : Math.Max(bounds.Radius * 2.4f, 3f);
        var direction = orientation switch
        {
            "a–b" => new Vector3(0f, 0f, 1f),
            "a–c" => new Vector3(0f, 1f, 0f),
            "b–c" => new Vector3(1f, 0f, 0f),
            _ => Vector3.Normalize(new Vector3(1f, 0.65f, 1f)),
        };
        hasUserCamera = true;
        MoveCamera(Camera with
        {
            Target = center,
            Position = center + (direction * radius),
        });
    }

    /// <summary>
    /// Sets an explicit persisted camera without marking it user-edited.
    /// </summary>
    public void SetPersistedCamera(Camera persisted)
    {
        ArgumentNullException.ThrowIfNull(persisted);
        CancelCameraAnimation();
        Camera = persisted;
        hasUserCamera = true;
        PushRender();
    }

    /// <summary>
    /// Moves to a target camera, either animating on the UI thread or applying it immediately.
    /// </summary>
    /// <param name="target">The destination camera.</param>
    /// <param name="animate">Whether to request a smooth animation when not suppressed by reduce-motion, large scenes, or disposal.</param>
    internal void MoveCamera(Camera target, bool animate = true)
    {
        CancelCameraAnimation();
        var largeScene = scene is not null &&
            scene.Nodes.Sum(static node => node.Instances?.Instances.Length ?? 1) > 50_000;
        if (!animate || ReduceMotion || largeScene || Camera.Position == target.Position && Camera.Target == target.Target && Camera.Up == target.Up && Camera.Projection == target.Projection)
        {
            Camera = target;
            PushRender();
            RaiseCameraChanged();
            return;
        }

        var start = Camera;
        var cancellation = new CancellationTokenSource();
        cameraAnimationCancellation = cancellation;
        IsAnimatingCamera = true;
        cameraAnimationTask = AnimateCameraAsync(start, target, cancellation.Token);
    }

    private async Task AnimateCameraAsync(Camera start, Camera target, CancellationToken cancellationToken)
    {
        try
        {
            const int steps = 10;
            for (var step = 1; step <= steps; step++)
            {
                await Task.Delay(15, cancellationToken).ConfigureAwait(true);
                if (cancellationToken.IsCancellationRequested || disposed)
                {
                    return;
                }

                var t = step / (float)steps;
                var smooth = t * t * (3f - (2f * t));
                Camera = start with
                {
                    Position = Vector3.Lerp(start.Position, target.Position, smooth),
                    Target = Vector3.Lerp(start.Target, target.Target, smooth),
                    Up = Vector3.Lerp(start.Up, target.Up, smooth),
                };
                PushRender();
                RaiseCameraChanged();
            }

            if (!cancellationToken.IsCancellationRequested && !disposed)
            {
                Camera = target;
                PushRender();
                RaiseCameraChanged();
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested && !disposed)
            {
                IsAnimatingCamera = false;
            }
        }
    }

    private void CancelCameraAnimation()
    {
        if (cameraAnimationCancellation is { } existing)
        {
            existing.Cancel();
            existing.Dispose();
            cameraAnimationCancellation = null;
        }

        if (IsAnimatingCamera)
        {
            IsAnimatingCamera = false;
        }
    }

    /// <summary>Gets a value indicating whether a camera animation task is active (test helper).</summary>
    internal Task ActiveCameraAnimation => cameraAnimationTask;
}
