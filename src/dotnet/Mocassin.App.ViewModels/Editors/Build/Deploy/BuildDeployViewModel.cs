// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Packages.Build.Deploy;

namespace Mocassin.App.ViewModels.Editors.Build.Deploy;

/// <summary>
/// Local deploy and standalone HPC helper cards over the Packages deploy services.
/// </summary>
internal sealed class BuildDeployViewModel : ObservableObject, IDisposable
{
    private readonly IBuildWorkspaceSource source;
    private readonly IStorageService storage;
    private readonly IDialogService dialogs;
    private readonly IShellLauncher launcher;
    private readonly IClipboardService clipboard;
    private readonly IProjectFileProbe probe;
    private readonly IUiDispatcher dispatcher;
    private string? sourcePackagePath;
    private ImmutableArray<int>? jobIds;
    private string destinationDirectory = string.Empty;
    private string fileName = string.Empty;
    private bool overwrite;
    private bool writeSlurmScript;
    private bool writePbsScript;
    private bool prepareJobsDirectory;
    private HpcScriptKind helperKind = HpcScriptKind.Slurm;
    private bool overwriteHelperFiles;
    private bool isDeploying;
    private bool isGeneratingHelper;
    private string deployMessage = string.Empty;
    private string deployError = string.Empty;
    private string helperMessage = string.Empty;
    private string helperError = string.Empty;
    private PackageDeployResult? deployResult;
    private HpcScriptResult? helperResult;
    private string deployCopyMessage = string.Empty;
    private string helperCopyMessage = string.Empty;
    private CancellationTokenSource? actionCts;
    private bool disposed;

    /// <summary>
    /// Initializes the deploy and helper view models.
    /// </summary>
    public BuildDeployViewModel(
        IBuildWorkspaceSource source,
        IStorageService storage,
        IDialogService dialogs,
        IShellLauncher launcher,
        IClipboardService clipboard,
        IProjectFileProbe probe,
        IUiDispatcher dispatcher)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        this.launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        this.clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        this.probe = probe ?? throw new ArgumentNullException(nameof(probe));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        BrowseDestinationCommand = new AsyncRelayCommand(BrowseDestinationAsync, () => !IsBusy);
        DeployCommand = new AsyncRelayCommand(DeployAsync, () => CanDeploy);
        CancelDeployCommand = new RelayCommand(CancelDeploy, () => IsDeploying);
        GenerateHelperCommand = new AsyncRelayCommand(GenerateHelperAsync, () => CanGenerateHelper);
        CancelHelperCommand = new RelayCommand(CancelHelper, () => IsGeneratingHelper);
        OpenDeployFolderCommand = new AsyncRelayCommand(OpenDeployFolderAsync, () => CanOpenDeployFolder);
        CopyDeploySummaryCommand = new AsyncRelayCommand(CopyDeploySummaryAsync, () => DeployResult is not null);
        OpenHelperFolderCommand = new AsyncRelayCommand(OpenHelperFolderAsync, () => CanOpenHelperFolder);
        CopyHelperSummaryCommand = new AsyncRelayCommand(CopyHelperSummaryAsync, () => HelperResult is not null);
    }

    public string? SourcePackagePath => sourcePackagePath;
    public bool HasSourcePackage => !string.IsNullOrWhiteSpace(sourcePackagePath);
    public string SourcePackageName => string.IsNullOrWhiteSpace(sourcePackagePath)
        ? "No published package selected."
        : BuildEditBuilder.FileName(sourcePackagePath);
    public string SourceSummary => HasSourcePackage
        ? $"Source package: {sourcePackagePath}"
        : "Build or select a history package to deploy or generate helpers.";

    public string DestinationDirectory
    {
        get => destinationDirectory;
        set
        {
            if (SetProperty(ref destinationDirectory, value ?? string.Empty))
            {
                DeployError = string.Empty;
                OnPropertyChanged(nameof(DeployValidationMessage));
                OnPropertyChanged(nameof(HasDeployValidationMessage));
                NotifyCommandState();
            }
        }
    }

    public string FileName
    {
        get => fileName;
        set
        {
            if (SetProperty(ref fileName, value ?? string.Empty))
            {
                DeployError = string.Empty;
                OnPropertyChanged(nameof(DeployValidationMessage));
                OnPropertyChanged(nameof(HasDeployValidationMessage));
                NotifyCommandState();
            }
        }
    }

    public bool Overwrite
    {
        get => overwrite;
        set
        {
            if (SetProperty(ref overwrite, value))
            {
                DeployError = string.Empty;
                NotifyCommandState();
            }
        }
    }

    public bool WriteSlurmScript
    {
        get => writeSlurmScript;
        set
        {
            if (SetProperty(ref writeSlurmScript, value))
            {
                DeployError = string.Empty;
                OnPropertyChanged(nameof(DeployValidationMessage));
                OnPropertyChanged(nameof(HasDeployValidationMessage));
                NotifyCommandState();
            }
        }
    }

    public bool WritePbsScript
    {
        get => writePbsScript;
        set
        {
            if (SetProperty(ref writePbsScript, value))
            {
                DeployError = string.Empty;
                OnPropertyChanged(nameof(DeployValidationMessage));
                OnPropertyChanged(nameof(HasDeployValidationMessage));
                NotifyCommandState();
            }
        }
    }

    public bool PrepareJobsDirectory
    {
        get => prepareJobsDirectory;
        set
        {
            if (SetProperty(ref prepareJobsDirectory, value))
            {
                DeployError = string.Empty;
                NotifyCommandState();
            }
        }
    }

    public HpcScriptKind HelperKind
    {
        get => helperKind;
        set
        {
            if (SetProperty(ref helperKind, value))
            {
                HelperError = string.Empty;
                OnPropertyChanged(nameof(IsSlurmHelper));
                OnPropertyChanged(nameof(IsPbsHelper));
                NotifyCommandState();
            }
        }
    }

    public bool IsSlurmHelper
    {
        get => helperKind == HpcScriptKind.Slurm;
        set
        {
            if (value)
            {
                HelperKind = HpcScriptKind.Slurm;
            }
        }
    }

    public bool IsPbsHelper
    {
        get => helperKind == HpcScriptKind.Pbs;
        set
        {
            if (value)
            {
                HelperKind = HpcScriptKind.Pbs;
            }
        }
    }

    public bool OverwriteHelperFiles
    {
        get => overwriteHelperFiles;
        set
        {
            if (SetProperty(ref overwriteHelperFiles, value))
            {
                HelperError = string.Empty;
                NotifyCommandState();
            }
        }
    }

    public bool IsDeploying
    {
        get => isDeploying;
        private set
        {
            if (SetProperty(ref isDeploying, value))
            {
                NotifyBusy();
            }
        }
    }

    public bool IsGeneratingHelper
    {
        get => isGeneratingHelper;
        private set
        {
            if (SetProperty(ref isGeneratingHelper, value))
            {
                NotifyBusy();
            }
        }
    }

    public bool IsBusy => IsDeploying || IsGeneratingHelper;
    public bool CanDeploy => HasSourcePackage && !IsBusy && ValidateDeployInputs().IsValid;
    public bool CanGenerateHelper => HasSourcePackage && !IsBusy;

    public string DeployValidationMessage => ValidateDeployInputs() is { IsValid: false } validation
        ? validation.Message ?? "The deploy request is not valid."
        : string.Empty;

    public bool HasDeployValidationMessage => !string.IsNullOrWhiteSpace(DeployValidationMessage);

    public string DeployError
    {
        get => deployError;
        private set
        {
            if (SetProperty(ref deployError, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasDeployError));
            }
        }
    }

    public bool HasDeployError => !string.IsNullOrWhiteSpace(DeployError);

    public string DeployMessage
    {
        get => deployMessage;
        private set
        {
            if (SetProperty(ref deployMessage, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasDeployMessage));
            }
        }
    }

    public bool HasDeployMessage => !string.IsNullOrWhiteSpace(DeployMessage);

    public string HelperError
    {
        get => helperError;
        private set
        {
            if (SetProperty(ref helperError, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasHelperError));
            }
        }
    }

    public bool HasHelperError => !string.IsNullOrWhiteSpace(HelperError);

    public string HelperMessage
    {
        get => helperMessage;
        private set
        {
            if (SetProperty(ref helperMessage, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasHelperMessage));
            }
        }
    }

    public bool HasHelperMessage => !string.IsNullOrWhiteSpace(HelperMessage);

    public PackageDeployResult? DeployResult
    {
        get => deployResult;
        private set
        {
            if (SetProperty(ref deployResult, value))
            {
                OnPropertyChanged(nameof(HasDeployResult));
                OnPropertyChanged(nameof(DeployResultSummary));
                OnPropertyChanged(nameof(CanOpenDeployFolder));
                NotifyCommandState();
            }
        }
    }

    public bool HasDeployResult => DeployResult is not null;

    public string DeployResultSummary => DeployResult is { } result
        ? string.Join(
            "\n",
            $"Package: {result.PackagePath}",
            $"SHA-256: {result.Sha256}",
            $"Size: {result.SizeBytes.ToString(CultureInfo.InvariantCulture)} bytes",
            result.SlurmScriptPath is null ? string.Empty : $"SLURM: {result.SlurmScriptPath}",
            result.PbsScriptPath is null ? string.Empty : $"PBS: {result.PbsScriptPath}",
            result.JobListPath is null ? string.Empty : $"Job list: {result.JobListPath}",
            result.JobsDirectory is null ? string.Empty : $"Jobs root: {result.JobsDirectory}")
        : string.Empty;

    public HpcScriptResult? HelperResult
    {
        get => helperResult;
        private set
        {
            if (SetProperty(ref helperResult, value))
            {
                OnPropertyChanged(nameof(HasHelperResult));
                OnPropertyChanged(nameof(HelperResultSummary));
                OnPropertyChanged(nameof(CanOpenHelperFolder));
                NotifyCommandState();
            }
        }
    }

    public bool HasHelperResult => HelperResult is not null;

    public string HelperResultSummary => HelperResult is { } result
        ? string.Join(
            "\n",
            $"Script: {result.ScriptPath}",
            $"Job list: {result.JobListPath}",
            result.JobsDirectory is null ? string.Empty : $"Jobs root: {result.JobsDirectory}")
        : string.Empty;

    public bool CanOpenDeployFolder => DeployResult is not null && probe.GetDirectoryName(DeployResult.PackagePath) is { Length: > 0 };
    public bool CanOpenHelperFolder => HelperResult is not null && probe.GetDirectoryName(HelperResult.ScriptPath) is { Length: > 0 };

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound view property.")]
    public string Adr0019Note => "Local deploy writes the package, optional helper scripts/job list, and an optional empty jobs/ directory (the helpers' --io-root). ADR 0019 sharded output means there are no per-job folders and no shard copying.";

    public IAsyncRelayCommand BrowseDestinationCommand { get; }
    public IAsyncRelayCommand DeployCommand { get; }
    public IRelayCommand CancelDeployCommand { get; }
    public IAsyncRelayCommand GenerateHelperCommand { get; }
    public IRelayCommand CancelHelperCommand { get; }
    public IAsyncRelayCommand OpenDeployFolderCommand { get; }
    public IAsyncRelayCommand CopyDeploySummaryCommand { get; }
    public IAsyncRelayCommand OpenHelperFolderCommand { get; }
    public IAsyncRelayCommand CopyHelperSummaryCommand { get; }

    /// <summary>
    /// Sets the package source (current result or selected history row) and optional known job ids.
    /// </summary>
    public void SetSourcePackage(string? packagePath, ImmutableArray<int>? knownJobIds = null)
    {
        var changed = !string.Equals(sourcePackagePath, packagePath, StringComparison.Ordinal);
        sourcePackagePath = packagePath;
        jobIds = knownJobIds;
        if (changed)
        {
            FileName = string.IsNullOrWhiteSpace(packagePath)
                ? string.Empty
                : BuildEditBuilder.FileName(packagePath);
        }

        if (changed)
        {
            DeployResult = null;
            HelperResult = null;
            DeployError = string.Empty;
            DeployMessage = string.Empty;
            HelperError = string.Empty;
            HelperMessage = string.Empty;
        }

        OnPropertyChanged(nameof(SourcePackagePath));
        OnPropertyChanged(nameof(HasSourcePackage));
        OnPropertyChanged(nameof(SourcePackageName));
        OnPropertyChanged(nameof(SourceSummary));
        OnPropertyChanged(nameof(DeployValidationMessage));
        OnPropertyChanged(nameof(HasDeployValidationMessage));
        NotifyCommandState();
    }

    /// <summary>
    /// Validates the current local deploy inputs using the shared service validator.
    /// </summary>
    internal PackageDeployValidationResult ValidateDeployInputs()
    {
        if (!HasSourcePackage)
        {
            return new PackageDeployValidationResult(false, "Select a published or history package first.", null);
        }

        var ids = jobIds is { Length: > 0 } known ? known : ImmutableArray.Create(1);
        return source.ValidateDeploy(new PackageDeployRequest(
            sourcePackagePath!,
            DestinationDirectory,
            FileName,
            Overwrite,
            WriteSlurmScript,
            WritePbsScript,
            PrepareJobsDirectory,
            ids));
    }

    private async Task BrowseDestinationAsync()
    {
        var picked = await storage.PickFolderAsync().ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            DestinationDirectory = picked;
        }
    }

    private async Task DeployAsync()
    {
        if (!CanDeploy)
        {
            var validation = ValidateDeployInputs();
            DeployError = validation.Message ?? "The deploy request is not valid.";
            return;
        }

        DeployError = string.Empty;
        DeployMessage = string.Empty;
        try
        {
            var ids = await ResolveJobIdsAsync(CancellationToken.None).ConfigureAwait(true);
            if (Overwrite)
            {
                var withoutOverwrite = source.ValidateDeploy(new PackageDeployRequest(
                    sourcePackagePath!,
                    DestinationDirectory,
                    FileName,
                    Overwrite: false,
                    WriteSlurmScript,
                    WritePbsScript,
                    PrepareJobsDirectory,
                    ids));
                if (!withoutOverwrite.IsValid)
                {
                    var confirmed = await dialogs.ConfirmAsync(new ConfirmDialogRequest(
                        "Overwrite deployed files",
                        "Existing destination files will be replaced. Continue?",
                        "Overwrite",
                        "Cancel",
                        IsDestructive: true)).ConfigureAwait(true);
                    if (!confirmed)
                    {
                        DeployMessage = "Deploy cancelled.";
                        return;
                    }
                }
            }

            var request = new PackageDeployRequest(
                sourcePackagePath!,
                DestinationDirectory,
                FileName,
                Overwrite,
                WriteSlurmScript,
                WritePbsScript,
                PrepareJobsDirectory,
                ids);
            var validation = source.ValidateDeploy(request);
            if (!validation.IsValid)
            {
                DeployError = validation.Message ?? "The deploy request is not valid.";
                return;
            }

            actionCts?.Cancel();
            actionCts?.Dispose();
            actionCts = new CancellationTokenSource();
            var token = actionCts.Token;
            IsDeploying = true;
            try
            {
                var result = await Task.Run(() => source.DeployAsync(request, token), token).ConfigureAwait(true);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                DeployResult = result;
                DeployMessage = $"Deployed {result.PackagePath}.";
            }
            catch (OperationCanceledException)
            {
                DeployMessage = "Deploy cancelled.";
            }
            catch (Exception exception) when (exception is IOException
                                                  or UnauthorizedAccessException
                                                  or InvalidOperationException
                                                  or ArgumentException)
            {
                DeployError = exception.Message;
            }
            finally
            {
                IsDeploying = false;
            }
        }
        catch (OperationCanceledException)
        {
            DeployMessage = "Deploy cancelled.";
        }
    }

    private async Task GenerateHelperAsync()
    {
        if (!CanGenerateHelper)
        {
            return;
        }

        HelperError = string.Empty;
        HelperMessage = string.Empty;
        try
        {
            if (OverwriteHelperFiles)
            {
                var confirmed = await dialogs.ConfirmAsync(new ConfirmDialogRequest(
                    "Overwrite helper files",
                    "Existing scheduler helper files and job list next to the package will be replaced. Continue?",
                    "Overwrite",
                    "Cancel",
                    IsDestructive: true)).ConfigureAwait(true);
                if (!confirmed)
                {
                    HelperMessage = "Helper generation cancelled.";
                    return;
                }
            }

            var ids = await ResolveJobIdsAsync(CancellationToken.None).ConfigureAwait(true);
            var request = new HpcScriptRequest(
                sourcePackagePath!,
                ids,
                HelperKind,
                OverwriteHelperFiles);
            actionCts?.Cancel();
            actionCts?.Dispose();
            actionCts = new CancellationTokenSource();
            var token = actionCts.Token;
            IsGeneratingHelper = true;
            try
            {
                var result = await Task.Run(() => source.WriteHpcScriptsAsync(request, token), token)
                    .ConfigureAwait(true);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                HelperResult = result;
                HelperMessage = $"Generated {result.ScriptPath} and {result.JobListPath}.";
            }
            catch (OperationCanceledException)
            {
                HelperMessage = "Helper generation cancelled.";
            }
            catch (Exception exception) when (exception is IOException
                                                  or UnauthorizedAccessException
                                                  or InvalidOperationException
                                                  or ArgumentException)
            {
                HelperError = exception.Message;
            }
            finally
            {
                IsGeneratingHelper = false;
            }
        }
        catch (OperationCanceledException)
        {
            HelperMessage = "Helper generation cancelled.";
        }
    }

    private async Task<ImmutableArray<int>> ResolveJobIdsAsync(CancellationToken cancellationToken)
    {
        if (jobIds is { Length: > 0 } known)
        {
            return known;
        }

        if (sourcePackagePath is not { Length: > 0 } path)
        {
            return [];
        }

        var builder = ImmutableArray.CreateBuilder<int>();
        var offset = 0;
        while (true)
        {
            var page = await source.ReadJobsAsync(path, offset, 1000, cancellationToken).ConfigureAwait(true);
            if (page.Jobs.IsDefaultOrEmpty)
            {
                break;
            }

            builder.AddRange(page.Jobs.Select(static job => job.JobId));
            offset += page.Jobs.Length;
            if (offset >= page.TotalCount)
            {
                break;
            }
        }

        return builder.ToImmutable();
    }

    private async Task OpenDeployFolderAsync()
    {
        DeployError = string.Empty;
        if (DeployResult is not { } result || probe.GetDirectoryName(result.PackagePath) is not { Length: > 0 } directory)
        {
            return;
        }

        try
        {
            await launcher.OpenFolderAsync(directory).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            DeployError = exception.Message;
        }
    }

    private async Task CopyDeploySummaryAsync()
    {
        DeployError = string.Empty;
        if (DeployResult is not { } result)
        {
            return;
        }

        try
        {
            await clipboard.SetTextAsync(DeployResultSummary).ConfigureAwait(true);
            DeployCopyMessage = "Copied deploy summary.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            DeployError = exception.Message;
        }
    }

    private async Task OpenHelperFolderAsync()
    {
        HelperError = string.Empty;
        if (HelperResult is not { } result || probe.GetDirectoryName(result.ScriptPath) is not { Length: > 0 } directory)
        {
            return;
        }

        try
        {
            await launcher.OpenFolderAsync(directory).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            HelperError = exception.Message;
        }
    }

    private async Task CopyHelperSummaryAsync()
    {
        HelperError = string.Empty;
        if (HelperResult is not { } result)
        {
            return;
        }

        try
        {
            await clipboard.SetTextAsync(HelperResultSummary).ConfigureAwait(true);
            HelperCopyMessage = "Copied helper summary.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            HelperError = exception.Message;
        }
    }

    public string DeployCopyMessage
    {
        get => deployCopyMessage;
        private set
        {
            if (SetProperty(ref deployCopyMessage, value))
            {
                OnPropertyChanged(nameof(HasDeployCopyMessage));
            }
        }
    }

    public bool HasDeployCopyMessage => !string.IsNullOrWhiteSpace(DeployCopyMessage);

    public string HelperCopyMessage
    {
        get => helperCopyMessage;
        private set
        {
            if (SetProperty(ref helperCopyMessage, value))
            {
                OnPropertyChanged(nameof(HasHelperCopyMessage));
            }
        }
    }

    public bool HasHelperCopyMessage => !string.IsNullOrWhiteSpace(HelperCopyMessage);

    private void CancelDeploy()
    {
        actionCts?.Cancel();
        IsDeploying = false;
    }

    private void CancelHelper()
    {
        actionCts?.Cancel();
        IsGeneratingHelper = false;
    }

    private void NotifyBusy()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanDeploy));
        OnPropertyChanged(nameof(CanGenerateHelper));
        OnPropertyChanged(nameof(DeployValidationMessage));
        OnPropertyChanged(nameof(HasDeployValidationMessage));
        NotifyCommandState();
    }

    private void NotifyCommandState()
    {
        BrowseDestinationCommand.NotifyCanExecuteChanged();
        DeployCommand.NotifyCanExecuteChanged();
        CancelDeployCommand.NotifyCanExecuteChanged();
        GenerateHelperCommand.NotifyCanExecuteChanged();
        CancelHelperCommand.NotifyCanExecuteChanged();
        OpenDeployFolderCommand.NotifyCanExecuteChanged();
        CopyDeploySummaryCommand.NotifyCanExecuteChanged();
        OpenHelperFolderCommand.NotifyCanExecuteChanged();
        CopyHelperSummaryCommand.NotifyCanExecuteChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        actionCts?.Cancel();
        actionCts?.Dispose();
        actionCts = null;
    }
}
