// SPDX-License-Identifier: MIT

using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model;
using Mocassin.Core.Project;

namespace Mocassin.App.ViewModels.Editors.Parameterization.Signatures;

/// <summary>
/// Shared classification of a parameterization template against a compiled-model signature.
/// </summary>
internal static class ParameterizationSignatureStatusClassifier
{
    /// <summary>
    /// Determines whether one template is structurally invalid or structurally incompatible.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <returns><see langword="true"/> when the template is Incompatible.</returns>
    public static bool IsIncompatible(ParameterizationTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (ProjectValidator.ValidateTemplate(template)
            .Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(template.Name) || string.IsNullOrWhiteSpace(template.ModelSignature))
        {
            return true;
        }

        if (template.ModelSignature.Length != 64)
        {
            return true;
        }

        foreach (var character in template.ModelSignature)
        {
            if (character is not (>= '0' and <= '9' or >= 'a' and <= 'f'))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Classifies one template against the current compiled-model signature.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="isCompiled">Whether a successful compilation exists for the current model.</param>
    /// <param name="compiledModelSignature">The compiled model signature, or <see langword="null"/>.</param>
    /// <returns>The signature status.</returns>
    public static ParameterizationSignatureStatus Classify(
        ParameterizationTemplate template,
        bool isCompiled,
        string? compiledModelSignature)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (IsIncompatible(template))
        {
            return ParameterizationSignatureStatus.Incompatible;
        }

        if (!isCompiled || string.IsNullOrWhiteSpace(compiledModelSignature))
        {
            return ParameterizationSignatureStatus.Unknown;
        }

        return string.Equals(template.ModelSignature, compiledModelSignature, StringComparison.Ordinal)
            ? ParameterizationSignatureStatus.Current
            : ParameterizationSignatureStatus.Stale;
    }
}
