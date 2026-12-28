// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Dialogs;

namespace Mocassin.App.Tests.TestSupport;

/// <summary>
/// In-memory text-file boundary for the site-energy CSV tests. The pickers return the configured paths and the
/// file contents are held in a dictionary.
/// </summary>
internal sealed class FakeStorageService : IStorageService
{
    /// <summary>Gets the virtual files.</summary>
    public Dictionary<string, string> Files { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the path returned by the open picker.</summary>
    public string? OpenPath { get; set; }

    /// <summary>Gets or sets the path returned by the project save picker.</summary>
    public string? SaveProjectPath { get; set; }

    /// <summary>Gets or sets the path returned by the package save picker.</summary>
    public string? SavePackagePath { get; set; }

    /// <summary>Gets or sets the path returned by the text save picker.</summary>
    public string? SavePath { get; set; }

    /// <summary>Gets or sets the folder returned by the folder picker.</summary>
    public string? FolderPath { get; set; }

    /// <summary>Gets the last written text.</summary>
    public string? LastWritten { get; private set; }

    /// <summary>Gets the last written binary content.</summary>
    public byte[]? LastWrittenBytes { get; private set; }

    /// <summary>Gets or sets the path returned by the image save picker.</summary>
    public string? SaveImagePath { get; set; }

    /// <summary>Gets or sets an exception thrown by <see cref="ReadTextAsync"/>.</summary>
    public Exception? ReadException { get; set; }

    /// <summary>Gets or sets an exception thrown by <see cref="WriteTextAsync"/>.</summary>
    public Exception? WriteException { get; set; }

    /// <inheritdoc />
    public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(null);

    /// <inheritdoc />
    public Task<string?> PickSaveProjectAsync(string suggestedName, CancellationToken cancellationToken = default) =>
        Task.FromResult(SaveProjectPath);

    /// <inheritdoc />
    public Task<string?> PickSavePackageAsync(string suggestedName, CancellationToken cancellationToken = default) =>
        Task.FromResult(SavePackagePath);

    /// <inheritdoc />
    public Task<string?> PickFolderAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(FolderPath);

    /// <inheritdoc />
    public Task<string?> PickOpenTextAsync(
        string title,
        string extension,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OpenPath);

    /// <inheritdoc />
    public Task<string?> PickSaveImageAsync(
        string suggestedName,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(SaveImagePath);

    /// <inheritdoc />
    public Task WriteBytesAsync(
        string path,
        ReadOnlyMemory<byte> bytes,
        CancellationToken cancellationToken = default)
    {
        LastWrittenBytes = bytes.ToArray();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<string?> PickSaveTextAsync(
        string title,
        string suggestedName,
        string extension,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(SavePath);

    /// <inheritdoc />
    public Task<string> ReadTextAsync(string path, CancellationToken cancellationToken = default) =>
        ReadException is not null
            ? Task.FromException<string>(ReadException)
            : Task.FromResult(Files.TryGetValue(path, out var text) ? text : string.Empty);

    /// <inheritdoc />
    public Task WriteTextAsync(string path, string text, CancellationToken cancellationToken = default)
    {
        if (WriteException is not null)
        {
            return Task.FromException(WriteException);
        }

        Files[path] = text;
        LastWritten = text;
        return Task.CompletedTask;
    }
}
