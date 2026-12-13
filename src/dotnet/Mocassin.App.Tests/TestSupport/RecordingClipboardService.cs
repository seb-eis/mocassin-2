// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Tests.TestSupport;

/// <summary>
/// Records clipboard writes for document tests.
/// </summary>
internal sealed class RecordingClipboardService : IClipboardService
{
    /// <summary>
    /// Gets the copied values.
    /// </summary>
    public List<string> Values { get; } = [];

    /// <summary>Gets or sets the text returned by <see cref="GetTextAsync"/>.</summary>
    public string? Text { get; set; }

    /// <inheritdoc />
    public Task SetTextAsync(string text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Values.Add(text);
        Text = text;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<string?> GetTextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Text);
    }
}
