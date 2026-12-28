// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Cameras;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Serialized offscreen capture path for <see cref="VulkanRenderBackend"/>.
/// </summary>
internal sealed partial class VulkanRenderBackend
{
    /// <summary>
    /// Captures one serialized offscreen frame through the render thread after any pending device replacement.
    /// </summary>
    /// <param name="request">The capture dimensions, transparency, and background options.</param>
    /// <param name="cancellationToken">The cancellation token for the capture request.</param>
    /// <returns>The immutable BGRA premultiplied frame image.</returns>
    public Task<RenderFrameImage> CaptureAsync(
        RenderCaptureRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(IsDisposed(), this);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.PixelWidth <= 0 || request.PixelHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Capture dimensions must be positive.");
        }

        if (request.PixelWidth > 8192 || request.PixelHeight > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Capture dimensions exceed the 8192 pixel limit.");
        }

        RenderScene scene;
        Camera camera;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            scene = latestScene;
            camera = latestCamera;
        }

        var completion = new TaskCompletionSource<RenderFrameImage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(
            static state => ((TaskCompletionSource<RenderFrameImage>)state!).TrySetCanceled(),
            completion);
        PostOnCurrentPool(scheduledPool =>
        {
            if (completion.Task.IsCompleted)
            {
                return;
            }

            if (IsDisposed())
            {
                completion.TrySetException(new ObjectDisposedException(nameof(VulkanRenderBackend)));
                return;
            }

            if (!ReferenceEquals(scheduledPool, CurrentPool))
            {
                PostOnCurrentPool(Retry);
                return;
            }

            try
            {
                var currentRenderer = EnsureRenderer(scheduledPool);
                if (currentRenderer is null)
                {
                    completion.TrySetException(new InvalidOperationException("The Vulkan backend is not initialized."));
                    return;
                }

                completion.TrySetResult(currentRenderer.Capture(scene, camera, request));
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                HandleRenderFailure(exception);
                completion.TrySetException(exception);
            }

            void Retry(VulkanDevicePool _) => PostOnCurrentPool(RetryAction);
            void RetryAction(VulkanDevicePool retryPool)
            {
                if (completion.Task.IsCompleted)
                {
                    return;
                }

                if (IsDisposed())
                {
                    completion.TrySetException(new ObjectDisposedException(nameof(VulkanRenderBackend)));
                    return;
                }

                if (!ReferenceEquals(retryPool, CurrentPool))
                {
                    PostOnCurrentPool(RetryAction);
                    return;
                }

                try
                {
                    var retryRenderer = EnsureRenderer(retryPool);
                    if (retryRenderer is null)
                    {
                        completion.TrySetException(new InvalidOperationException("The Vulkan backend is not initialized."));
                        return;
                    }

                    completion.TrySetResult(retryRenderer.Capture(scene, camera, request));
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    HandleRenderFailure(exception);
                    completion.TrySetException(exception);
                }
            }
        }, () => completion.TrySetException(new ObjectDisposedException(nameof(VulkanRenderBackend))));

        return completion.Task;
    }

}
