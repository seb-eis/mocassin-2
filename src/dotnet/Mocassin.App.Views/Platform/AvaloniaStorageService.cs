// SPDX-License-Identifier: MIT

using Avalonia.Platform.Storage;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Settings;

namespace Mocassin.App.Views.Platform;

/// <summary>
/// Avalonia file-picker implementation. The provider is attached by the shell window.
/// </summary>
internal sealed class AvaloniaStorageService : IStorageService
{
    private static readonly System.Text.UTF8Encoding strictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    private static readonly FilePickerFileType projectFileType = new("MOCASSIN project")
    {
        Patterns = ["*.mocprj"],
        MimeTypes = ["application/json"],
    };

    private static readonly FilePickerFileType packageFileType = new("MOCASSIN package")
    {
        Patterns = ["*.msl"],
        MimeTypes = ["application/vnd.sqlite3", "application/octet-stream"],
    };

    private readonly ISettingsService settings;

    /// <summary>
    /// Initializes the picker service.
    /// </summary>
    /// <param name="settings">The settings service used for the last directories.</param>
    public AvaloniaStorageService(ISettingsService settings)
    {
        this.settings = settings;
    }

    /// <summary>
    /// Gets or sets the platform storage provider.
    /// </summary>
    public IStorageProvider? StorageProvider { get; set; }

    /// <inheritdoc />
    public async Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken = default)
    {
        if (StorageProvider is null)
        {
            return null;
        }

        var files = await StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = "Open MOCASSIN project",
                AllowMultiple = false,
                FileTypeFilter = [projectFileType],
                SuggestedStartLocation = await GetStartFolderAsync(
                    settings.Current.Paths.LastOpenDirectory,
                    cancellationToken),
            });

        cancellationToken.ThrowIfCancellationRequested();
        var path = files.Count == 0 ? null : files[0].TryGetLocalPath();
        if (path is not null)
        {
            await UpdateLastDirectoryAsync(path, PathKind.Open);
        }

        return path;
    }

    /// <inheritdoc />
    public async Task<string?> PickSaveProjectAsync(
        string suggestedName,
        CancellationToken cancellationToken = default)
    {
        if (StorageProvider is null)
        {
            return null;
        }

        var file = await StorageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions
            {
                Title = "Save MOCASSIN project",
                SuggestedFileName = suggestedName,
                DefaultExtension = "mocprj",
                FileTypeChoices = [projectFileType],
                SuggestedStartLocation = await GetStartFolderAsync(
                    settings.Current.Paths.LastSaveDirectory,
                    cancellationToken),
            });

        cancellationToken.ThrowIfCancellationRequested();
        var path = file?.TryGetLocalPath();
        if (path is not null)
        {
            await UpdateLastDirectoryAsync(path, PathKind.Save);
        }

        return path;
    }

    /// <inheritdoc />
    public async Task<string?> PickSavePackageAsync(
        string suggestedName,
        CancellationToken cancellationToken = default)
    {
        if (StorageProvider is null)
        {
            return null;
        }

        var file = await StorageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions
            {
                Title = "Save MOCASSIN package",
                SuggestedFileName = suggestedName,
                DefaultExtension = "msl",
                FileTypeChoices = [packageFileType],
                SuggestedStartLocation = await GetStartFolderAsync(
                    settings.Current.Paths.LastSaveDirectory,
                    cancellationToken),
            });

        cancellationToken.ThrowIfCancellationRequested();
        var path = file?.TryGetLocalPath();
        if (path is not null)
        {
            await UpdateLastDirectoryAsync(path, PathKind.Save);
        }

        return path;
    }

    /// <inheritdoc />
    public async Task<string?> PickFolderAsync(CancellationToken cancellationToken = default)
    {
        if (StorageProvider is null)
        {
            return null;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                Title = "Select folder",
                AllowMultiple = false,
                SuggestedStartLocation = await GetStartFolderAsync(
                    settings.Current.Paths.LastFolderDirectory,
                    cancellationToken),
            });

        cancellationToken.ThrowIfCancellationRequested();
        var path = folders.Count == 0 ? null : folders[0].TryGetLocalPath();
        if (path is not null)
        {
            await UpdateLastDirectoryAsync(path, PathKind.Folder);
        }

        return path;
    }

    /// <inheritdoc />
    public async Task<string?> PickOpenTextAsync(
        string title,
        string extension,
        CancellationToken cancellationToken = default)
    {
        if (StorageProvider is null)
        {
            return null;
        }

        var files = await StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = [TextFileType(extension)],
            });

        cancellationToken.ThrowIfCancellationRequested();
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    /// <inheritdoc />
    public async Task<string?> PickSaveTextAsync(
        string title,
        string suggestedName,
        string extension,
        CancellationToken cancellationToken = default)
    {
        if (StorageProvider is null)
        {
            return null;
        }

        var file = await StorageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggestedName,
                DefaultExtension = extension,
                FileTypeChoices = [TextFileType(extension)],
            });

        cancellationToken.ThrowIfCancellationRequested();
        return file?.TryGetLocalPath();
    }

    /// <inheritdoc />
    public async Task<string?> PickSaveImageAsync(
        string suggestedName,
        CancellationToken cancellationToken = default)
    {
        if (StorageProvider is null)
        {
            return null;
        }

        var file = await StorageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions
            {
                Title = "Export viewer image",
                SuggestedFileName = suggestedName,
                DefaultExtension = "png",
                FileTypeChoices =
                [
                    new FilePickerFileType("PNG image")
                    {
                        Patterns = ["*.png"],
                        MimeTypes = ["image/png"],
                    },
                ],
            });

        cancellationToken.ThrowIfCancellationRequested();
        return file?.TryGetLocalPath();
    }

    /// <inheritdoc />
    public Task WriteBytesAsync(
        string path,
        ReadOnlyMemory<byte> bytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return File.WriteAllBytesAsync(path, bytes.ToArray(), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<string> ReadTextAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        await using var stream = File.OpenRead(path);
        using var reader = new StreamReader(
            stream,
            strictUtf8,
            detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task WriteTextAsync(string path, string text, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(text);
        return File.WriteAllTextAsync(
            path,
            text,
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            cancellationToken);
    }

    private static FilePickerFileType TextFileType(string extension) =>
        new($"{extension.ToUpperInvariant()} text")
        {
            Patterns = [$"*.{extension}"],
            MimeTypes = ["text/csv", "text/plain"],
        };

    private async Task<IStorageFolder?> GetStartFolderAsync(
        string? directory,
        CancellationToken cancellationToken)
    {
        if (StorageProvider is null || string.IsNullOrWhiteSpace(directory))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return await StorageProvider.TryGetFolderFromPathAsync(new Uri(directory));
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    private async Task UpdateLastDirectoryAsync(string path, PathKind kind)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        await settings.MutateAsync(current =>
        {
            var paths = current.Paths;
            var updated = kind switch
            {
                PathKind.Open => paths with { LastOpenDirectory = directory },
                PathKind.Save => paths with { LastSaveDirectory = directory },
                _ => paths with { LastFolderDirectory = directory },
            };
            return current with { Paths = updated };
        });
    }

    /// <summary>
    /// Last-directory category used when seeding save and open dialog locations.
    /// </summary>
    private enum PathKind
    {
        Open,
        Save,
        Folder,
    }
}
