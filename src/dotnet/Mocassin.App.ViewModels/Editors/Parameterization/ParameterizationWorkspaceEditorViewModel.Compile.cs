// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Parameterization;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// Explicit compile/session and cancellation half of the workspace.
/// </summary>
internal sealed partial class ParameterizationWorkspaceEditorViewModel
{
    /// <summary>Cancels the in-flight compile request; no partial result is applied.</summary>
    public void CancelCompile()
    {
        if (!isCompiling)
        {
            return;
        }

        compileCts?.Cancel();
        Interlocked.Increment(ref compileVersion);
        IsCompiling = false;
        CompileStatusText = "Cancelled.";
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A workspace compile failure is projected into status text and must not crash the editor.")]
    private async Task CompileAsync()
    {
        if (disposed)
        {
            return;
        }

        compileCts?.Cancel();
        compileCts?.Dispose();
        compileCts = new CancellationTokenSource();
        var token = compileCts.Token;
        var request = Interlocked.Increment(ref compileVersion);
        var snapshot = Project;
        var startHash = hasher.ComputeModel(snapshot);
        IsCompiling = true;
        CompileStatusText = "Compiling model…";
        CompileDiagnosticsText = string.Empty;
        try
        {
            var result = await Task.Run(() => source.Compile(snapshot, token), token).ConfigureAwait(false);
            if (disposed)
            {
                return;
            }

            await dispatcher.InvokeAsync(
                () =>
                {
                    if (request != Interlocked.Read(ref compileVersion) || disposed)
                    {
                        return;
                    }

                    var currentHash = hasher.ComputeModel(Project);
                    if (!string.Equals(currentHash, startHash, StringComparison.Ordinal))
                    {
                        IsCompiling = false;
                        InvalidateCompiledSession(showModelChanged: true);
                        RefreshAfterCompiledStateChange();
                        return;
                    }

                    ApplyCompileResult(request, result);
                },
                token);
        }
        catch (OperationCanceledException)
        {
            if (request == Interlocked.Read(ref compileVersion) && !disposed)
            {
                await dispatcher.InvokeAsync(
                    () =>
                    {
                        if (request == Interlocked.Read(ref compileVersion))
                        {
                            IsCompiling = false;
                            CompileStatusText = "Cancelled.";
                        }
                    });
            }
        }
        catch (Exception exception)
        {
            if (request == Interlocked.Read(ref compileVersion) && !disposed)
            {
                await dispatcher.InvokeAsync(
                    () =>
                    {
                        if (request != Interlocked.Read(ref compileVersion))
                        {
                            return;
                        }

                        IsCompiling = false;
                        compilation = ParameterizationWorkspaceCompilation.Failed(
                        [
                            new Diagnostic(
                                "PRM000",
                                DiagnosticSeverity.Error,
                                exception.Message,
                                new ModelPath(
                                    Mocassin.App.ViewModels.Editors.ModelEditorDomains.Parameterization,
                                    Guid.Empty)),
                        ]);
                        modelChanged = false;
                        CompileStatusText = "Compile failed.";
                        CompileDiagnosticsText = exception.Message;
                        RefreshAfterCompiledStateChange();
                    });
            }
        }
    }

    private void ApplyCompileResult(long request, ParameterizationWorkspaceCompilation result)
    {
        if (request != Interlocked.Read(ref compileVersion) || disposed)
        {
            return;
        }

        compilation = result;
        modelChanged = false;
        summaryCache.Clear();
        IsCompiling = false;
        if (result.IsSuccess)
        {
            CompileStatusText = "Compiled.";
            var warnings = result.Diagnostics
                .Where(static diagnostic => diagnostic.Severity != DiagnosticSeverity.Error)
                .ToImmutableArray();
            CompileDiagnosticsText = warnings.IsDefaultOrEmpty ? string.Empty : FormatDiagnostics(warnings);
        }
        else
        {
            CompileStatusText = "Compile failed.";
            CompileDiagnosticsText = result.Diagnostics.IsDefaultOrEmpty
                ? "The model could not be compiled."
                : FormatDiagnostics(result.Diagnostics);
        }

        RefreshAfterCompiledStateChange();
    }
}
