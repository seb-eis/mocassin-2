// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Project;
using Mocassin.Packages.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// The explicit compiled-model panel. One instance belongs to one energy document and owns its request CTS.
/// </summary>
internal sealed class EnergyCompilePreviewViewModel : ObservableObject, IDisposable
{
    private readonly IEnergyCompilePreviewSource source;
    private readonly EnergyPreviewController controller;
    private readonly IUiDispatcher dispatcher;
    private readonly IProjectDocumentHasher hasher;
    private Project? project;
    private string? currentHash;
    private string? compiledHash;
    private CancellationTokenSource? cts;
    private long version;
    private bool disposed;
    private bool isCompiling;
    private bool isAvailable;
    private bool isStale;
    private string? modelSignature;
    private long stablePositionCount;
    private int pairGeometryCount;
    private int pairTableCount;
    private int clusterTableCount;
    private int clusterOccupationCount;
    private int ruleCount;
    private int collectionCount;
    private int simulationCount;
    private string statusText = "No compiled preview yet.";
    private string diagnosticsText = string.Empty;
    private bool hasDiagnostics;

    /// <summary>
    /// Initializes the compiled panel.
    /// </summary>
    public EnergyCompilePreviewViewModel(
        IEnergyCompilePreviewSource source,
        EnergyPreviewController controller,
        IUiDispatcher dispatcher,
        IProjectDocumentHasher hasher)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.controller = controller ?? throw new ArgumentNullException(nameof(controller));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
        CompileCommand = new AsyncRelayCommand(CompileAsync, () => !isCompiling && project is not null);
        CancelCommand = new RelayCommand(Cancel, () => isCompiling);
    }

    /// <summary>Gets the explicit compile command.</summary>
    public IAsyncRelayCommand CompileCommand { get; }

    /// <summary>Gets the cancel command.</summary>
    public IRelayCommand CancelCommand { get; }

    /// <summary>Gets a value indicating whether a compile is running.</summary>
    public bool IsCompiling
    {
        get => isCompiling;
        private set
        {
            if (SetProperty(ref isCompiling, value))
            {
                CompileCommand.NotifyCanExecuteChanged();
                CancelCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets a value indicating whether compiled counts are displayed.</summary>
    public bool IsAvailable
    {
        get => isAvailable;
        private set => SetProperty(ref isAvailable, value);
    }

    /// <summary>Gets a value indicating whether the displayed result is stale.</summary>
    public bool IsStale
    {
        get => isStale;
        private set => SetProperty(ref isStale, value);
    }

    /// <summary>Gets the compiled model signature.</summary>
    public string? ModelSignature
    {
        get => modelSignature;
        private set => SetProperty(ref modelSignature, value);
    }

    /// <summary>Gets the compiled stable position count.</summary>
    public long StablePositionCount
    {
        get => stablePositionCount;
        private set => SetProperty(ref stablePositionCount, value);
    }

    /// <summary>Gets the compiled pair geometry count.</summary>
    public int PairGeometryCount
    {
        get => pairGeometryCount;
        private set => SetProperty(ref pairGeometryCount, value);
    }

    /// <summary>Gets the compiled pair table count.</summary>
    public int PairTableCount
    {
        get => pairTableCount;
        private set => SetProperty(ref pairTableCount, value);
    }

    /// <summary>Gets the compiled cluster table count.</summary>
    public int ClusterTableCount
    {
        get => clusterTableCount;
        private set => SetProperty(ref clusterTableCount, value);
    }

    /// <summary>Gets the compiled cluster occupation count.</summary>
    public int ClusterOccupationCount
    {
        get => clusterOccupationCount;
        private set => SetProperty(ref clusterOccupationCount, value);
    }

    /// <summary>Gets the compiled rule count.</summary>
    public int RuleCount
    {
        get => ruleCount;
        private set => SetProperty(ref ruleCount, value);
    }

    /// <summary>Gets the compiled collection count.</summary>
    public int CollectionCount
    {
        get => collectionCount;
        private set => SetProperty(ref collectionCount, value);
    }

    /// <summary>Gets the compiled simulation count.</summary>
    public int SimulationCount
    {
        get => simulationCount;
        private set => SetProperty(ref simulationCount, value);
    }

    /// <summary>Gets the panel status text.</summary>
    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    /// <summary>Gets the diagnostics text.</summary>
    public string DiagnosticsText
    {
        get => diagnosticsText;
        private set => SetProperty(ref diagnosticsText, value);
    }

    /// <summary>Gets a value indicating whether diagnostics are present.</summary>
    public bool HasDiagnostics
    {
        get => hasDiagnostics;
        private set => SetProperty(ref hasDiagnostics, value);
    }

    /// <summary>Gets a value indicating whether a compiled result is displayed.</summary>
    public bool HasCompiled => IsAvailable && !IsStale;

    /// <summary>
    /// Refreshes the current document hash. A content change clears a stale result; a save does not.
    /// </summary>
    public void RefreshDocument(Project value)
    {
        project = value ?? throw new ArgumentNullException(nameof(value));
        var nextHash = hasher.ComputeDocument(value);
        var hashChanged = currentHash is not null
            && !string.Equals(currentHash, nextHash, StringComparison.Ordinal);
        currentHash = nextHash;
        if (hashChanged)
        {
            cts?.Cancel();
        }

        if (compiledHash is not null && !string.Equals(compiledHash, currentHash, StringComparison.Ordinal))
        {
            ClearCompiled();
            IsStale = true;
            StatusText = "Stale — compile again.";
        }

        CompileCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Cancels the current request; no partial result is applied.
    /// </summary>
    public void Cancel()
    {
        cts?.Cancel();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        cts?.Cancel();
        cts?.Dispose();
        cts = null;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A compile-preview failure is shown in the panel and must not crash the document.")]
    private async Task CompileAsync()
    {
        if (project is not { } snapshot || currentHash is not { } hash || disposed)
        {
            return;
        }

        if (controller.TryGet(hash, out var cached))
        {
            await ApplyAsync(cached, hash);
            return;
        }

        cts?.Cancel();
        cts?.Dispose();
        cts = new CancellationTokenSource();
        var token = cts.Token;
        var request = Interlocked.Increment(ref version);
        IsCompiling = true;
        IsStale = false;
        StatusText = "Compiling…";
        try
        {
            var result = await Task.Run(() => source.Create(snapshot, token), token);
            if (request != Interlocked.Read(ref version) || disposed)
            {
                return;
            }

            if (result.ModelSignature is not null)
            {
                controller.Store(hash, result);
            }

            await ApplyAsync(result, hash);
        }
        catch (OperationCanceledException)
        {
            if (request == Interlocked.Read(ref version))
            {
                ClearCompiled();
                StatusText = IsStale ? "Stale — compile again." : "Cancelled.";
            }
        }
        catch (Exception exception)
        {
            if (request == Interlocked.Read(ref version))
            {
                ClearCompiled();
                StatusText = "Compile failed.";
                DiagnosticsText = exception.Message;
                HasDiagnostics = true;
            }
        }
        finally
        {
            if (request == Interlocked.Read(ref version))
            {
                IsCompiling = false;
            }
        }
    }

    private Task ApplyAsync(EnergyCompilePreview preview, string hash) =>
        dispatcher.InvokeAsync(() =>
        {
            if (disposed)
            {
                return;
            }

            compiledHash = hash;
            ModelSignature = preview.ModelSignature;
            StablePositionCount = preview.StablePositionCount;
            PairGeometryCount = preview.PairGeometryCount;
            PairTableCount = preview.PairTableCount;
            ClusterTableCount = preview.ClusterTableCount;
            ClusterOccupationCount = preview.ClusterOccupationCount;
            RuleCount = preview.RuleCount;
            CollectionCount = preview.CollectionCount;
            SimulationCount = preview.SimulationCount;
            DiagnosticsText = preview.Diagnostics.IsDefaultOrEmpty
                ? string.Empty
                : string.Join(
                    "\n",
                    preview.Diagnostics.Select(static diagnostic =>
                        diagnostic.Path is null
                            ? $"{diagnostic.Code}: {diagnostic.Message}"
                            : $"{diagnostic.Code}: {diagnostic.Message} ({diagnostic.Path})"));
            HasDiagnostics = !preview.Diagnostics.IsDefaultOrEmpty;
            IsAvailable = preview.ModelSignature is not null;
            IsStale = !string.Equals(hash, currentHash, StringComparison.Ordinal);
            StatusText = preview.ModelSignature is null
                ? "Compile failed."
                : IsStale ? "Stale — compile again." : "Compiled.";
            IsCompiling = false;
            OnPropertyChanged(nameof(HasCompiled));
            OnPropertyChanged(nameof(CompiledHashText));
        });

    private void ClearCompiled()
    {
        compiledHash = null;
        ModelSignature = null;
        StablePositionCount = 0;
        PairGeometryCount = 0;
        PairTableCount = 0;
        ClusterTableCount = 0;
        ClusterOccupationCount = 0;
        RuleCount = 0;
        CollectionCount = 0;
        SimulationCount = 0;
        DiagnosticsText = string.Empty;
        HasDiagnostics = false;
        IsAvailable = false;
        OnPropertyChanged(nameof(HasCompiled));
    }

    /// <summary>Gets the compiled hash text for the inspector.</summary>
    public string CompiledHashText => compiledHash is null
        ? "—"
        : compiledHash[..Math.Min(12, compiledHash.Length)];
}
