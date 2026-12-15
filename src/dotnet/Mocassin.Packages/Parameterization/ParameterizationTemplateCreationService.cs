// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Compilation.Compiler;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.Packages.Projects;

namespace Mocassin.Packages.Parameterization;

/// <summary>
/// The result of creating a parameterization template from a project.
/// </summary>
/// <param name="Template">The created template, or <see langword="null"/> when validation or compilation failed.</param>
/// <param name="Diagnostics">The validation, compilation, or creation diagnostics.</param>
public sealed record ParameterizationTemplateCreationResult(
    ParameterizationTemplate? Template,
    ImmutableArray<Diagnostic> Diagnostics);

/// <summary>
/// Validates and compiles a project and creates a sparse parameterization template for the compiled model.
/// </summary>
/// <remarks>
/// This is the minimal host used by the site-energy editor's create-template action. It performs no I/O and
/// never mutates the project.
/// </remarks>
public sealed class ParameterizationTemplateCreationService
{
    /// <summary>
    /// Creates a template for the compiled form of one project snapshot.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="options">The template name and optional identity/timestamp.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The created template, or null plus diagnostics on failure.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "The approved public seam is an injectable instance service.")]
    public ParameterizationTemplateCreationResult Create(
        Project project,
        ParameterizationTemplateOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        options ??= ParameterizationTemplateOptions.Default;
        cancellationToken.ThrowIfCancellationRequested();

        var validation = ProjectValidationService.Validate(project);
        if (validation.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return new ParameterizationTemplateCreationResult(null, validation);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var compilation = new ModelCompiler().Compile(project, cancellationToken: cancellationToken);
        if (!compilation.IsSuccess || compilation.Model is null)
        {
            return new ParameterizationTemplateCreationResult(null, compilation.Diagnostics);
        }

        var created = new ParameterizationFactory().Create(project, compilation.Model, options);
        return new ParameterizationTemplateCreationResult(created.Template, created.Diagnostics);
    }
}
