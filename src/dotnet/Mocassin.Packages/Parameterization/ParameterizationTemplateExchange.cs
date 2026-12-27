// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.Packages.Projects;
using Mocassin.Packages.Projects.Templates;

namespace Mocassin.Packages.Parameterization;

/// <summary>
/// Formats and parses the valid <c>.mocprj</c> project fragment used for template exchange.
/// </summary>
/// <remarks>
/// The fragment reuses the project envelope and schema; there is no separate template format or version. Export
/// withholds all project content except the selected <c>parameterizations</c>. Import validates the whole fragment
/// through the normal project validator and takes only its <c>parameterizations</c> array.
/// </remarks>
public sealed class ParameterizationTemplateExchange
{
    private readonly ProjectStoreOptions options;

    /// <summary>
    /// Initializes the exchange with the effective store options/cap.
    /// </summary>
    /// <param name="options">The effective store options; <see langword="null"/> uses a fresh default instance.</param>
    public ParameterizationTemplateExchange(ProjectStoreOptions? options = null)
    {
        this.options = options ?? new ProjectStoreOptions();
        if (this.options.MaxDocumentBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxDocumentBytes must be positive.");
        }
    }

    /// <summary>
    /// Gets the effective document-size cap in bytes.
    /// </summary>
    public long MaxDocumentBytes => options.MaxDocumentBytes;

    /// <summary>
    /// Exports the selected templates as a valid project fragment.
    /// </summary>
    /// <param name="source">The source project snapshot.</param>
    /// <param name="selectedIds">The non-empty selection of template identifiers.</param>
    /// <returns>The fragment text or validation diagnostics.</returns>
    /// <exception cref="ArgumentException"><paramref name="selectedIds"/> is empty or contains duplicates.</exception>
    public ParameterizationTextResult Export(Project source, ImmutableArray<ParameterizationId> selectedIds)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (selectedIds.IsDefaultOrEmpty)
        {
            throw new ArgumentException("A template export needs at least one selected template.", nameof(selectedIds));
        }

        if (selectedIds.Distinct().Count() != selectedIds.Length)
        {
            throw new ArgumentException("A template export selection must not contain duplicate ids.", nameof(selectedIds));
        }

        var diagnostics = new DiagnosticBag();
        var selected = ImmutableArray.CreateBuilder<ParameterizationTemplate>(selectedIds.Length);
        foreach (var id in selectedIds)
        {
            var template = source.Parameterizations.IsDefault
                ? null
                : source.Parameterizations.FirstOrDefault(candidate =>
                    candidate is not null && candidate.Id == id);
            if (template is null)
            {
                diagnostics.Add(new Diagnostic(
                    ProjectDiagnosticCodes.UnknownReference,
                    DiagnosticSeverity.Error,
                    $"Parameterization template '{id:D}' does not exist.",
                    new ModelPath("parameterization", id.Value)));
                continue;
            }

            var structural = ProjectValidator.ValidateTemplate(template);
            diagnostics.AddRange(structural);
            if (!IsValidSignature(template.ModelSignature))
            {
                diagnostics.Add(new Diagnostic(
                    ProjectDiagnosticCodes.InvalidDocument,
                    DiagnosticSeverity.Error,
                    $"Parameterization template '{template.Name}' has a malformed model signature and cannot be exported.",
                    new ModelPath("parameterization", template.Id.Value, "modelSignature")));
            }

            selected.Add(template);
        }

        if (diagnostics.HasErrors)
        {
            return new ParameterizationTextResult(null, diagnostics.Sorted);
        }

        var fragment = ProjectTemplateFactory.Get(ProjectTemplateKind.Blank).Project with
        {
            Parameterizations = selected.ToImmutable(),
        };
        var validation = ProjectValidationService.Validate(fragment);
        if (validation.Any(static item => item.Severity == DiagnosticSeverity.Error))
        {
            return new ParameterizationTextResult(null, validation);
        }

        var text = ProjectJson.Serialize(fragment, indented: true);
        if (Encoding.UTF8.GetByteCount(text) > options.MaxDocumentBytes)
        {
            diagnostics.Add(new Diagnostic(
                ProjectDiagnosticCodes.InvalidDocument,
                DiagnosticSeverity.Error,
                $"The exported fragment exceeds the configured {options.MaxDocumentBytes} byte limit.",
                new ModelPath("parameterization", Guid.Empty)));
            return new ParameterizationTextResult(null, diagnostics.Sorted);
        }

        return new ParameterizationTextResult(text, validation.Where(static item =>
            item.Severity != DiagnosticSeverity.Error).ToImmutableArray());
    }

    /// <summary>
    /// Parses and validates a project fragment and checks adding it to the current project.
    /// </summary>
    /// <param name="text">The fragment text.</param>
    /// <param name="current">The current destination project snapshot.</param>
    /// <returns>The imported templates or diagnostics.</returns>
    public ParameterizationFragmentImportResult Import(string text, Project current)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(current);
        if (Encoding.UTF8.GetByteCount(text) > options.MaxDocumentBytes)
        {
            return new ParameterizationFragmentImportResult(
                [],
                [
                    new Diagnostic(
                        ProjectDiagnosticCodes.InvalidDocument,
                        DiagnosticSeverity.Error,
                        $"The imported fragment exceeds the configured {options.MaxDocumentBytes} byte limit.",
                        new ModelPath("parameterization", Guid.Empty)),
                ]);
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return Invalid("The imported fragment is empty.");
        }

        Project fragment;
        try
        {
            fragment = ProjectJson.Deserialize(text);
        }
        catch (JsonException exception)
        {
            return Invalid($"The imported fragment does not match the project schema: {exception.Message}");
        }

        var fragmentValidation = ProjectValidationService.Validate(fragment);
        if (fragmentValidation.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return new ParameterizationFragmentImportResult([], fragmentValidation);
        }

        var templates = (fragment.Parameterizations.IsDefault
                ? ImmutableArray<ParameterizationTemplate>.Empty
                : fragment.Parameterizations)
            .Where(static template => template is not null)
            .ToImmutableArray();
        if (templates.IsEmpty)
        {
            return Invalid("The imported fragment contains no parameterization templates.");
        }

        var candidate = current with
        {
            Parameterizations = (current.Parameterizations.IsDefault
                    ? ImmutableArray<ParameterizationTemplate>.Empty
                    : current.Parameterizations)
                .AddRange(templates),
        };
        var combined = ProjectValidationService.Validate(candidate);
        if (combined.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return new ParameterizationFragmentImportResult([], combined);
        }

        return new ParameterizationFragmentImportResult(templates, combined);
    }

    private static bool IsValidSignature(string? signature) =>
        signature is { Length: 64 } &&
        signature.All(static character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static ParameterizationFragmentImportResult Invalid(string message) =>
        new(
            [],
            [
                new Diagnostic(
                    ProjectDiagnosticCodes.InvalidDocument,
                    DiagnosticSeverity.Error,
                    message),
            ]);
}
