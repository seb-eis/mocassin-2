// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Results.Packages;

namespace Mocassin.App.ViewModels.Editors.Build.Execution;

/// <summary>One paged job row projected from the read-only package job reader.</summary>
internal sealed record BuildJobRow(
    int JobId,
    string CollectionName,
    string ConfigName,
    string Kind,
    double TemperatureK,
    int LatticeA,
    int LatticeB,
    int LatticeC,
    string DopingInfo)
{
    public string JobIdText => JobId.ToString(CultureInfo.InvariantCulture);
    public string TemperatureText => TemperatureK.ToString("R", CultureInfo.InvariantCulture);
    public string LatticeText => string.Create(CultureInfo.InvariantCulture, $"{LatticeA}×{LatticeB}×{LatticeC}");
    public string DopingText => string.IsNullOrWhiteSpace(DopingInfo) ? "—" : DopingInfo;
    public string DopingTooltip => DopingText;
    public string AccessibleName => string.Create(
        CultureInfo.InvariantCulture,
        $"Job {JobId}, {CollectionName}, {ConfigName}, {Kind}, {TemperatureText} K, lattice {LatticeText}, doping {DopingText}");
}

/// <summary>
/// Paged (200 rows) view over the read-only <see cref="IMslPackageJobReader"/>; never materializes all jobs.
/// </summary>
internal sealed class BuildJobTableViewModel : ObservableObject, IDisposable
{
    /// <summary>The page size.</summary>
    public const int PageSize = 200;

    private readonly IBuildWorkspaceSource source;
    private readonly IUiDispatcher dispatcher;
    private CancellationTokenSource? loadCts;
    private int requestVersion;
    private string? packagePath;
    private int offset;
    private int totalCount;
    private bool isLoading;
    private string? errorMessage;
    private bool disposed;

    /// <summary>
    /// Initializes the job table.
    /// </summary>
    public BuildJobTableViewModel(IBuildWorkspaceSource source, IUiDispatcher dispatcher)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        PreviousCommand = new AsyncRelayCommand(PreviousPageAsync, () => HasPrevious && !IsLoading);
        NextCommand = new AsyncRelayCommand(NextPageAsync, () => HasNext && !IsLoading);
        RefreshCommand = new AsyncRelayCommand(
            () => packagePath is null ? Task.CompletedTask : ReadPageAsync(offset, CancellationToken.None),
            () => packagePath is not null && !IsLoading);
    }

    /// <summary>Gets the current page rows.</summary>
    public ObservableCollection<BuildJobRow> Rows { get; } = [];

    /// <summary>Gets the package path being paged, or null.</summary>
    public string? PackagePath => packagePath;

    /// <summary>Gets the zero-based offset of the current page.</summary>
    public int Offset => offset;

    /// <summary>Gets the total job count.</summary>
    public int TotalCount => totalCount;

    /// <summary>Gets the one-based page number, or 0 when empty.</summary>
    public int PageNumber => totalCount == 0 ? 0 : (offset / PageSize) + 1;

    /// <summary>Gets the page count.</summary>
    public int PageCount => totalCount == 0 ? 0 : (totalCount + PageSize - 1) / PageSize;

    /// <summary>Gets the previous command.</summary>
    public IAsyncRelayCommand PreviousCommand { get; }

    /// <summary>Gets the next command.</summary>
    public IAsyncRelayCommand NextCommand { get; }

    /// <summary>Gets the refresh command.</summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    public bool HasPrevious => offset > 0;
    public bool HasNext => offset + PageSize < totalCount;
    public bool IsLoading
    {
        get => isLoading;
        private set
        {
            if (SetProperty(ref isLoading, value))
            {
                PreviousCommand.NotifyCanExecuteChanged();
                NextCommand.NotifyCanExecuteChanged();
                RefreshCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string? ErrorMessage
    {
        get => errorMessage;
        private set
        {
            if (SetProperty(ref errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool HasRows => Rows.Count > 0;
    public bool IsEmpty => Rows.Count == 0;

    public string PageText => TotalCount == 0
        ? "0 jobs"
        : string.Create(
            CultureInfo.InvariantCulture,
            $"Page {PageNumber} of {PageCount} · {TotalCount} jobs");

    public string PageAndTotalText => PageText;

    public string EmptyText => packagePath is null ? "No package selected." : "No jobs.";

    /// <summary>
    /// Loads the first page of a package path, or clears when null.
    /// </summary>
    public async Task LoadPackageAsync(string? path, CancellationToken cancellationToken = default)
    {
        if (disposed)
        {
            return;
        }

        if (!string.Equals(packagePath, path, StringComparison.Ordinal))
        {
            packagePath = path;
            Rows.Clear();
            totalCount = 0;
            offset = 0;
            ErrorMessage = null;
            NotifyPage();
        }

        if (path is null)
        {
            return;
        }

        await ReadPageAsync(0, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// Cancels a page read and clears the table.
    /// </summary>
    internal void Clear()
    {
        loadCts?.Cancel();
        loadCts?.Dispose();
        loadCts = null;
        requestVersion++;
        packagePath = null;
        offset = 0;
        totalCount = 0;
        Rows.Clear();
        ErrorMessage = null;
        IsLoading = false;
        NotifyPage();
    }

    /// <summary>
    /// Runs one page read; a superseded result is discarded.
    /// </summary>
    internal async Task ReadPageAsync(int newOffset, CancellationToken cancellationToken)
    {
        if (packagePath is not { Length: > 0 } path)
        {
            return;
        }

        loadCts?.Cancel();
        loadCts?.Dispose();
        loadCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = loadCts.Token;
        var version = Interlocked.Increment(ref requestVersion);
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var page = await Task.Run(() => source.ReadJobsAsync(path, newOffset, PageSize, token), token)
                .ConfigureAwait(true);
            if (token.IsCancellationRequested || version != Volatile.Read(ref requestVersion))
            {
                return;
            }

            offset = page.Offset;
            totalCount = page.TotalCount;
            Rows.Clear();
            foreach (var job in page.Jobs)
            {
                Rows.Add(new BuildJobRow(
                    job.JobId,
                    job.CollectionName,
                    job.ConfigName,
                    job.Kind,
                    job.TemperatureK,
                    job.LatticeA,
                    job.LatticeB,
                    job.LatticeC,
                    job.DopingInfo));
            }

            NotifyPage();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is InvalidDataException
                                              or IOException
                                              or UnauthorizedAccessException
                                              or ArgumentException
                                              or InvalidOperationException)
        {
            if (version == Volatile.Read(ref requestVersion) && !token.IsCancellationRequested)
            {
                ErrorMessage = exception.Message;
                Rows.Clear();
                totalCount = 0;
                offset = 0;
                NotifyPage();
            }
        }
        finally
        {
            if (version == Volatile.Read(ref requestVersion))
            {
                IsLoading = false;
            }
        }
    }

    private Task PreviousPageAsync() =>
        offset >= PageSize ? ReadPageAsync(offset - PageSize, CancellationToken.None) : Task.CompletedTask;

    private Task NextPageAsync() =>
        offset + PageSize < totalCount ? ReadPageAsync(offset + PageSize, CancellationToken.None) : Task.CompletedTask;

    private void NotifyPage()
    {
        OnPropertyChanged(nameof(PackagePath));
        OnPropertyChanged(nameof(Offset));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(PageNumber));
        OnPropertyChanged(nameof(PageCount));
        OnPropertyChanged(nameof(HasPrevious));
        OnPropertyChanged(nameof(HasNext));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(PageText));
        OnPropertyChanged(nameof(PageAndTotalText));
        OnPropertyChanged(nameof(EmptyText));
        PreviousCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        loadCts?.Cancel();
        loadCts?.Dispose();
        loadCts = null;
    }
}
