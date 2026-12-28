// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Editors.Parameterization.Signatures;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model;
using Mocassin.Packages.Jobs.Preview;

namespace Mocassin.App.ViewModels.Editors.Build;

internal sealed partial class BuildWorkspaceEditorViewModel
{
    private LatticePreviewCompilation? compilation;
    private string? compiledModelHash;
    private bool modelChangedBannerVisible;
    private bool isCompiling;
    private CancellationTokenSource? compileCts;
    private long compileVersion;
    private ImmutableArray<Diagnostic> compileDiagnostics = [];
    private string compileStatusText = "Not compiled — compile to check signatures.";

    /// <summary>Gets the last successful or failed model-only compilation handle.</summary>
    public LatticePreviewCompilation? Compilation => compilation;

    /// <summary>Gets a value indicating whether a model-only compile is running.</summary>
    public bool IsCompiling => isCompiling;

    /// <summary>Gets a value indicating whether a successful compilation exists for the current model.</summary>
    public bool IsCompiled => compilation is { IsSuccess: true } && !modelChangedBannerVisible;

    /// <summary>Gets the compiled model signature, or null when no current compiled session exists.</summary>
    public string? CompiledModelSignature => IsCompiled ? compilation!.ModelSignature : null;

    /// <summary>Gets the compile status text.</summary>
    public string CompileStatusText => compileStatusText;

    /// <summary>Gets the compile diagnostics.</summary>
    public ImmutableArray<Diagnostic> CompileDiagnostics => compileDiagnostics;

    /// <summary>Gets a value indicating whether compile diagnostics exist.</summary>
    public bool HasCompileDiagnostics => !compileDiagnostics.IsDefaultOrEmpty;

    /// <summary>Gets the formatted compile diagnostic text.</summary>
    public string CompileDiagnosticsText => compileDiagnostics.IsDefaultOrEmpty
        ? string.Empty
        : string.Join(
            " | ",
            compileDiagnostics.Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));

    /// <summary>Gets the exact model-changed banner text when visible.</summary>
    public string ModelChangedBannerText => modelChangedBannerVisible
        ? "The model changed — compile to check signatures."
        : string.Empty;

    /// <summary>Gets a value indicating whether the model-changed banner is visible.</summary>
    public bool ModelChangedBannerVisible => modelChangedBannerVisible;

    /// <summary>Gets the classifier signature status of a build template's referenced parameterization.</summary>
    public ParameterizationSignatureStatus GetSignatureStatus(BuildTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        var parameterization = BuildEditBuilder.Parameterizations(CurrentProject)
            .FirstOrDefault(candidate => candidate.Id == template.ParameterizationId);
        return parameterization is null
            ? ParameterizationSignatureStatus.Unknown
            : ParameterizationSignatureStatusClassifier.Classify(
                parameterization,
                IsCompiled,
                compilation?.ModelSignature);
    }

    /// <summary>Runs the model-only compile off the UI thread with cancellation and failure reporting.</summary>
    public async Task CompileAsync()
    {
        if (disposed)
        {
            return;
        }

        if (IsRecoveryMode)
        {
            compileStatusText = "Recovery mode — apply recovery before compiling.";
            compileDiagnostics = [];
            NotifyCompileChanged();
            return;
        }

        compileCts?.Cancel();
        compileCts?.Dispose();
        compileCts = new CancellationTokenSource();
        var token = compileCts.Token;
        var version = Interlocked.Increment(ref compileVersion);
        var snapshot = Project;
        isCompiling = true;
        compileStatusText = "Compiling…";
        compileDiagnostics = [];
        NotifyCompileChanged();
        LatticePreviewCompilation result;
        var cancelled = false;
        try
        {
            result = await Task.Run(() => source.CompileModel(snapshot, token), token).ConfigureAwait(true);
            if (token.IsCancellationRequested)
            {
                cancelled = true;
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            result = LatticePreviewCompilation.Failed([]);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            result = LatticePreviewCompilation.Failed(
                [new Diagnostic("CMP000", DiagnosticSeverity.Error, exception.Message)]);
        }

        if (disposed || version != Interlocked.Read(ref compileVersion))
        {
            return;
        }

        isCompiling = false;
        if (cancelled)
        {
            compilation = null;
            compiledModelHash = null;
            modelChangedBannerVisible = false;
            compileDiagnostics = [];
            compileStatusText = "Cancelled.";
        }
        else if (result.IsSuccess)
        {
            compilation = result;
            compiledModelHash = result.ProjectModelHash;
            modelChangedBannerVisible = false;
            compileDiagnostics = result.Diagnostics;
            compileStatusText = result.Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)
                ? "Compiled with warnings."
                : "Compiled.";
        }
        else
        {
            compilation = null;
            compiledModelHash = null;
            modelChangedBannerVisible = false;
            compileDiagnostics = result.Diagnostics;
            compileStatusText = result.Diagnostics.FirstOrDefault(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)?.Message
                ?? "Compile failed.";
        }

        NotifyCompileChanged();
    }

    /// <summary>Cancels a running model-only compile.</summary>
    public void CancelCompile()
    {
        if (!isCompiling)
        {
            return;
        }

        compileCts?.Cancel();
        Interlocked.Increment(ref compileVersion);
        isCompiling = false;
        compilation = null;
        compiledModelHash = null;
        modelChangedBannerVisible = false;
        compileStatusText = "Cancelled.";
        NotifyCompileChanged();
    }

    private void InvalidateCompilationForModelChange(Mocassin.Core.Project.Project current)
    {
        if (compiledModelHash is { Length: > 0 } hash
            && !string.Equals(hash, modelHasher.ComputeModel(current), StringComparison.Ordinal))
        {
            if (isCompiling)
            {
                compileCts?.Cancel();
                Interlocked.Increment(ref compileVersion);
                isCompiling = false;
            }

            compilation = null;
            modelChangedBannerVisible = true;
            compileStatusText = "The model changed — compile to check signatures.";
            NotifyCompileChanged();
        }
    }

    private void ResetCompilation()
    {
        compileCts?.Cancel();
        compileCts?.Dispose();
        compileCts = null;
        Interlocked.Increment(ref compileVersion);
        isCompiling = false;
        compilation = null;
        compiledModelHash = null;
        modelChangedBannerVisible = false;
        compileDiagnostics = [];
        compileStatusText = "Not compiled — compile to check signatures.";
        NotifyCompileChanged();
    }

    private void NotifyCompileChanged()
    {
        OnPropertyChanged(nameof(Compilation));
        OnPropertyChanged(nameof(IsCompiling));
        OnPropertyChanged(nameof(IsCompiled));
        OnPropertyChanged(nameof(CompiledModelSignature));
        OnPropertyChanged(nameof(CompileStatusText));
        OnPropertyChanged(nameof(CompileDiagnostics));
        OnPropertyChanged(nameof(HasCompileDiagnostics));
        OnPropertyChanged(nameof(CompileDiagnosticsText));
        OnPropertyChanged(nameof(ModelChangedBannerVisible));
        OnPropertyChanged(nameof(ModelChangedBannerText));
        CompileCommand.NotifyCanExecuteChanged();
        CancelCompileCommand.NotifyCanExecuteChanged();
        RefreshRowsPreserving(Table.SelectedRow?.ObjectId);
        BuildDetail?.RefreshFromWorkspace();
    }
}
