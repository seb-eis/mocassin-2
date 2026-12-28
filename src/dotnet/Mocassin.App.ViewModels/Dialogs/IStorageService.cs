// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Dialogs;

/// <summary>
/// Opens platform file pickers. The implementation lives in the view layer.
/// </summary>
internal interface IStorageService
{
    /// <summary>
    /// Picks an existing project file.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The selected path, or <see langword="null"/> when cancelled.</returns>
    public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Picks a target project file for saving.
    /// </summary>
    /// <param name="suggestedName">The suggested file name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The selected path, or <see langword="null"/> when cancelled.</returns>
    public Task<string?> PickSaveProjectAsync(string suggestedName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Picks a target <c>.msl</c> package file.
    /// </summary>
    /// <param name="suggestedName">The suggested file name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The selected path, or <see langword="null"/> when cancelled.</returns>
    public Task<string?> PickSavePackageAsync(
        string suggestedName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Picks a folder.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The selected folder path, or <see langword="null"/> when cancelled.</returns>
    public Task<string?> PickFolderAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Picks an existing text file.
    /// </summary>
    /// <param name="title">The picker title.</param>
    /// <param name="extension">The extension without a dot, for example <c>csv</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The selected path, or <see langword="null"/> when cancelled.</returns>
    public Task<string?> PickOpenTextAsync(
        string title,
        string extension,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Picks a target text file.
    /// </summary>
    /// <param name="title">The picker title.</param>
    /// <param name="suggestedName">The suggested file name.</param>
    /// <param name="extension">The extension without a dot, for example <c>csv</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The selected path, or <see langword="null"/> when cancelled.</returns>
    public Task<string?> PickSaveTextAsync(
        string title,
        string suggestedName,
        string extension,
        CancellationToken cancellationToken = default);

    /// <summary>Reads a UTF-8 text file.</summary>
    /// <param name="path">The path.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The file text.</returns>
    public Task<string> ReadTextAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Picks a target PNG image file for viewer export.
    /// </summary>
    /// <param name="suggestedName">The suggested <c>.png</c> file name.</param>
    /// <param name="cancellationToken">The cancellation token for the picker.</param>
    /// <returns>The selected local path, or <see langword="null"/> when cancelled or unavailable.</returns>
    public Task<string?> PickSaveImageAsync(
        string suggestedName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes raw bytes to a file, replacing existing content.
    /// </summary>
    /// <param name="path">The destination local path.</param>
    /// <param name="bytes">The binary content to write.</param>
    /// <param name="cancellationToken">The cancellation token for the asynchronous write.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public Task WriteBytesAsync(
        string path,
        ReadOnlyMemory<byte> bytes,
        CancellationToken cancellationToken = default);

    /// <summary>Writes a UTF-8 text file without a byte-order mark.</summary>
    /// <param name="path">The path.</param>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public Task WriteTextAsync(
        string path,
        string text,
        CancellationToken cancellationToken = default);
}
