// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// The classification of one parameterization template against the workspace's compiled model session.
/// </summary>
internal enum ParameterizationSignatureStatus
{
    /// <summary>No successful compiled session exists for the current model.</summary>
    Unknown = 0,

    /// <summary>The template is structurally valid but its stored signature differs from the compiled model.</summary>
    Stale = 1,

    /// <summary>The template is structurally valid and its stored signature equals the compiled model signature.</summary>
    Current = 2,

    /// <summary>The template is structurally invalid or its signature/name is malformed.</summary>
    Incompatible = 3,
}

/// <summary>
/// The workspace's compiled-model session record: the opaque compilation handle and the model hash it targets.
/// </summary>
/// <param name="Compilation">The last compilation result, or <see langword="null"/> before the first compile.</param>
/// <param name="ModelHash">The model hash the last compilation targeted.</param>
/// <param name="ModelChanged">Whether a model edit invalidated a previous successful session.</param>
internal sealed record ParameterizationCompiledModelState(
    ParameterizationWorkspaceCompilation? Compilation,
    string? ModelHash,
    bool ModelChanged)
{
    /// <summary>Gets a value indicating whether a successful session exists for the current model.</summary>
    public bool IsSuccess => !ModelChanged && Compilation is { IsSuccess: true };

    /// <summary>Gets the compiled model signature when successful.</summary>
    public string? ModelSignature => IsSuccess ? Compilation!.ModelSignature : null;

    /// <summary>Gets the latest compile diagnostics.</summary>
    public ImmutableArray<Diagnostic> Diagnostics =>
        Compilation is { } value && !value.Diagnostics.IsDefault
            ? value.Diagnostics
            : ImmutableArray<Diagnostic>.Empty;
}
