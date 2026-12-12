// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// Validation half of the KMC detail: exact point-field checks, definition-level chain/reverse diagnostics, and
/// the path-section diagnostics used by the pre-apply gate.
/// </summary>
internal sealed partial class KineticTransitionDetailViewModel
{
    private void RefreshValidation()
    {
        if (!TryBuildTransition(out var transition))
        {
            hasIncompleteForm = true;
            validationDiagnostics = [];
            NameError = ValidateName();
            ChainError = ValidateChain(CurrentChain);
            ReverseError = ValidateReverse(ReversePicker.Selected?.Value);
            ReverseWarning = KineticTransitionRules.IsComplex(CurrentChain) &&
                            ReversePicker.Selected is null
                ? "TRN018: a complex kinetic transition has no explicit reverse link."
                : null;
            PathError = PointError ?? ChainError ?? "Complete the path and select a chain before applying.";
            hasPathError = true;
            OnPropertyChanged(nameof(HasPathError));
            OnPropertyChanged(nameof(ValidationDiagnostics));
            OnPropertyChanged(nameof(PathLength));
            RefreshSummary();
            NotifyCanApplyChanged();
            return;
        }

        hasIncompleteForm = false;
        var candidate = BuildCandidateProject(project, transition);
        var coreDiagnostics = ProjectValidator.Validate(candidate);
        var pathDiagnostics = pathValidator.Validate(candidate.Model);
        var relevant = coreDiagnostics
            .Concat(pathDiagnostics)
            .Where(diagnostic => IsRelevant(diagnostic, transition))
            .Distinct()
            .OrderBy(static diagnostic => diagnostic.Code, StringComparer.Ordinal)
            .ToImmutableArray();
        validationDiagnostics = relevant;
        OnPropertyChanged(nameof(ValidationDiagnostics));

        var chain = CurrentChain;
        NameError = ValidateName();
        ChainError = ValidateChain(chain);
        ReverseError = ValidateReverse(transition.ReverseTransitionId);
        ReverseWarning = KineticTransitionRules.IsComplex(chain) && transition.ReverseTransitionId is null
            ? "TRN018: a complex kinetic transition has no explicit reverse link."
            : null;

        var pathErrors = relevant
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                                 string.Equals(diagnostic.Path?.Property, "referencePath", StringComparison.Ordinal))
            .ToArray();
        var chainErrors = relevant
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                                 string.Equals(diagnostic.Path?.Domain, ModelEditorDomains.Chain, StringComparison.Ordinal))
            .ToArray();
        var sectionErrors = pathErrors.Concat(chainErrors).ToArray();
        PathError = sectionErrors.Length == 0 ? null : FormatDiagnostics(sectionErrors);
        hasPathError = sectionErrors.Length > 0;
        OnPropertyChanged(nameof(HasPathError));
        OnPropertyChanged(nameof(PathLength));
        NotifyCanApplyChanged();
    }

    private bool TryBuildTransition(out KineticTransition transition)
    {
        transition = null!;
        PointError = null;
        var chainId = ChainPicker.Selected?.Value;
        if (chainId is null)
        {
            PointError = null;
            return false;
        }

        var path = ImmutableArray.CreateBuilder<Fractional3>(Points.Count);
        string? firstError = null;
        for (var index = 0; index < Points.Count; index++)
        {
            var point = Points[index];
            var fieldError = TryParsePoint(point, out var value);
            point.SetFieldError(fieldError);
            if (fieldError is not null)
            {
                firstError ??= $"Path point {index + 1} is invalid: {fieldError}";
                continue;
            }

            path.Add(value);
        }

        if (firstError is not null)
        {
            PointError = firstError;
            return false;
        }

        transition = new KineticTransition(
            KineticTransitionId.Create(ObjectId),
            Name,
            chainId.Value,
            path.ToImmutable(),
            ReversePicker.Selected?.Value);
        return true;
    }

    private static string? TryParsePoint(KineticPathPointViewModel point, out Fractional3 value)
    {
        value = Fractional3.Zero;
        if (!NumericExpression.TryParse(point.AText, out var a, out var aError))
        {
            return aError ?? "The a component is invalid.";
        }

        if (!NumericExpression.TryParse(point.BText, out var b, out var bError))
        {
            return bError ?? "The b component is invalid.";
        }

        if (!NumericExpression.TryParse(point.CText, out var c, out var cError))
        {
            return cError ?? "The c component is invalid.";
        }

        value = new Fractional3(a, b, c);
        return value.IsFinite ? null : "The point is not finite.";
    }

    private string? ValidateName()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            return "TRN017: a kinetic-transition name must not be empty.";
        }

        var transitions = project.KineticTransitions.IsDefault ? [] : project.KineticTransitions;
        return transitions.Any(candidate =>
            candidate.Id.Value != ObjectId
            && string.Equals(candidate.Name, Name, StringComparison.OrdinalIgnoreCase))
            ? "TRN017: a kinetic-transition name must be unique."
            : null;
    }

    private static string? ValidateChain(TransitionChain? chain)
    {
        if (chain is null)
        {
            return "TRN023: select a kinetic-compatible transition chain.";
        }

        return KineticTransitionRules.IsKineticCompatible(chain)
            ? null
            : "TRN023: a kinetic transition must not use a Metropolis2 or two-position Custom chain.";
    }

    private string? ValidateReverse(KineticTransitionId? reverseId)
    {
        if (reverseId is not { } id)
        {
            return null;
        }

        if (id.Value == ObjectId)
        {
            return "TRN027: a kinetic transition cannot use itself as its reverse.";
        }

        var reverse = project.Find(id);
        if (reverse is null)
        {
            return "TRN027: the reverse transition does not exist.";
        }

        return reverse.ReverseTransitionId is { } back && back.Value == ObjectId
            ? null
            : "TRN027: the reverse link is asymmetric; the target does not point back to this transition.";
    }

    private static ProjectModel BuildCandidateProject(ProjectModel snapshot, KineticTransition transition)
    {
        var transitions = snapshot.Model.KineticTransitions.IsDefault
            ? []
            : snapshot.Model.KineticTransitions;
        var replaced = transitions.Any(candidate => candidate.Id == transition.Id)
            ? transitions
                .Select(candidate => candidate.Id == transition.Id ? transition : candidate)
                .ToImmutableArray()
            : transitions.Add(transition);
        return snapshot with
        {
            Model = snapshot.Model with { KineticTransitions = replaced },
        };
    }

    private static bool IsRelevant(Diagnostic diagnostic, KineticTransition transition)
    {
        if (diagnostic.Path is not { } path)
        {
            return false;
        }

        if (string.Equals(path.Domain, ModelEditorDomains.KineticTransition, StringComparison.Ordinal) &&
            path.ObjectId == transition.Id.Value)
        {
            return true;
        }

        return string.Equals(path.Domain, ModelEditorDomains.Chain, StringComparison.Ordinal) &&
               path.ObjectId == transition.ChainId.Value;
    }

    private static string FormatDiagnostics(IEnumerable<Diagnostic> diagnostics) =>
        string.Join(
            '\n',
            diagnostics.Select(static diagnostic => string.Create(
                CultureInfo.InvariantCulture,
                $"{diagnostic.Code}: {diagnostic.Message}")));
}
