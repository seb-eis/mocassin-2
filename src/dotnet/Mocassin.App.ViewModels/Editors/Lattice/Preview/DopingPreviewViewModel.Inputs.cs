// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Lattice;

namespace Mocassin.App.ViewModels.Editors.Lattice.Preview;

/// <summary>
/// Preview input, template, and job-count state for <see cref="DopingPreviewViewModel"/>.
/// </summary>
internal sealed partial class DopingPreviewViewModel
{
    private void SetDimension(ref string field, string? value, string propertyName)
    {
        var next = value ?? string.Empty;
        if (string.Equals(field, next, StringComparison.Ordinal))
        {
            return;
        }

        field = next;
        OnPropertyChanged(propertyName);
        RefreshInputState();
    }

    private void RefreshInputState()
    {
        if (IsLoading || disposed)
        {
            return;
        }

        if (TryBuildInputs(out _, out _, out var error))
        {
            InputError = null;
            if (compiled is { IsSuccess: true } && !IsCompiling)
            {
                SchedulePreview();
            }
        }
        else
        {
            InputError = error;
            if (HasPreview)
            {
                ClearPreview();
            }
        }

        NotifyCommands();
    }

    private void ValidateInputs()
    {
        InputError = TryBuildInputs(out _, out _, out var error) ? null : error;
    }

    private bool TryBuildInputs(
        out LatticeRequest request,
        out ImmutableArray<DopingValue> dopings,
        out string? error)
    {
        request = new LatticeRequest(1, 1, 1);
        dopings = ImmutableArray<DopingValue>.Empty;
        if (!TryParseDimension(SupercellA, "A", out var a, out error)
            || !TryParseDimension(SupercellB, "B", out var b, out error)
            || !TryParseDimension(SupercellC, "C", out var c, out error))
        {
            return false;
        }

        var values = ImmutableArray.CreateBuilder<DopingValue>(Fractions.Count);
        foreach (var row in Fractions)
        {
            if (!row.TryGetFraction(out var fraction))
            {
                error = string.Create(
                    CultureInfo.InvariantCulture,
                    $"The fraction for '{row.Name}' must be a finite number in [0,1].");
                return false;
            }

            values.Add(new DopingValue(row.DopingId, fraction));
        }

        request = new LatticeRequest(a, b, c);
        dopings = values.ToImmutable();
        error = null;
        return true;
    }

    private static bool TryParseDimension(string text, string label, out int value, out string? error)
    {
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            && value is >= 1 and <= 256)
        {
            error = null;
            return true;
        }

        error = string.Create(
            CultureInfo.InvariantCulture,
            $"Supercell {label} must be an integer from 1 to 256.");
        value = 0;
        return false;
    }

    private void ReconcileFractions()
    {
        var existing = Fractions.ToDictionary(static row => row.DopingId);
        var next = new List<DopingFractionRowViewModel>();
        IEnumerable<Doping> dopings = project.Dopings.IsDefault
            ? Enumerable.Empty<Doping>()
            : project.Dopings.OrderBy(static doping => doping.Priority).ThenBy(static doping => doping.Id.Value);
        foreach (var doping in dopings)
        {
            if (existing.TryGetValue(doping.Id, out var row))
            {
                row.UpdateName(doping.Name);
                next.Add(row);
            }
            else
            {
                next.Add(new DopingFractionRowViewModel(doping.Id, doping.Name, 0.0, OnFractionChanged));
            }
        }

        Fractions.Clear();
        foreach (var row in next)
        {
            Fractions.Add(row);
        }
    }

    private void RebuildTemplates()
    {
        var templateId = selectedTemplate?.Id;
        var simulationId = selectedSimulation?.Id;
        var hadSelection = selectedTemplate is not null;
        Templates.Clear();
        if (!project.JobTemplates.IsDefault)
        {
            foreach (var template in project.JobTemplates)
            {
                Templates.Add(template);
            }
        }

        var next = templateId is { } id
            ? Templates.FirstOrDefault(template => template.Id == id)
            : null;
        next ??= Templates.FirstOrDefault();
        selectedTemplate = next;
        OnPropertyChanged(nameof(SelectedTemplate));
        OnPropertyChanged(nameof(HasTemplates));
        RebuildSimulations(simulationId);
        if (next is null && hadSelection)
        {
            ApplyTemplateDefaults(null);
        }
        else if (!hadSelection && next is not null)
        {
            ApplyTemplateDefaults(next);
        }
    }

    private void RebuildSimulations(SimulationId? simulationId)
    {
        BeginLoading();
        try
        {
            Simulations.Clear();
            var collections = selectedTemplate?.Collections is { IsDefault: false } values
                ? values
                : ImmutableArray<JobCollection>.Empty;
            foreach (var collection in collections)
            {
                if (collection is null
                    || Simulations.Any(choice => choice.Id == collection.SimulationId))
                {
                    continue;
                }

                var id = collection.SimulationId;
                var name = project.Find(id)?.Name
                    ?? id.Value.ToString("D", CultureInfo.InvariantCulture);
                Simulations.Add(new SimulationChoiceViewModel(id, name));
            }

            selectedSimulation = simulationId is { } wanted
                ? Simulations.FirstOrDefault(choice => choice.Id == wanted)
                : Simulations.FirstOrDefault();
            OnPropertyChanged(nameof(SelectedSimulation));
        }
        finally
        {
            EndLoading();
        }

        RefreshJobCountPreview();
    }

    private void ApplyTemplateDefaults(JobTemplate? template)
    {
        BeginLoading();
        try
        {
            JobConfig? config = null;
            if (template?.Collections is { IsDefault: false } collections)
            {
                foreach (var collection in collections)
                {
                    if (collection?.Configs is { IsDefault: false } configs && configs.Length > 0)
                    {
                        config = configs[0];
                        break;
                    }
                }
            }

            if (config is null)
            {
                supercellA = "10";
                supercellB = "10";
                supercellC = "10";
                foreach (var row in Fractions)
                {
                    row.FractionText = "0";
                }
            }
            else
            {
                supercellA = config.Lattice.A.ToString(CultureInfo.InvariantCulture);
                supercellB = config.Lattice.B.ToString(CultureInfo.InvariantCulture);
                supercellC = config.Lattice.C.ToString(CultureInfo.InvariantCulture);
                var fractions = config.Dopings is { IsDefault: false } values
                    ? values
                        .Where(static value => value is not null)
                        .ToDictionary(static value => value.DopingId, static value => value.Fraction)
                    : new Dictionary<DopingId, double>();
                foreach (var row in Fractions)
                {
                    row.FractionText = fractions.TryGetValue(row.DopingId, out var fraction)
                        ? fraction.ToString("R", CultureInfo.InvariantCulture)
                        : "0";
                }
            }
        }
        finally
        {
            EndLoading();
        }

        OnPropertyChanged(nameof(SupercellA));
        OnPropertyChanged(nameof(SupercellB));
        OnPropertyChanged(nameof(SupercellC));
        RefreshInputState();
    }

    private void OnFractionChanged()
    {
        if (IsLoading || disposed)
        {
            return;
        }

        RefreshInputState();
    }

    private bool IsLoading => loadingDepth > 0;

    private void BeginLoading() => loadingDepth++;

    private void EndLoading()
    {
        if (loadingDepth > 0)
        {
            loadingDepth--;
        }
    }

    private void RefreshJobCountPreview()
    {
        JobCountDiagnostics.Clear();
        if (selectedTemplate is not { } template || selectedSimulation is not { } simulation)
        {
            JobCountDefault = null;
            JobCountEffective = null;
            JobCountTotal = null;
            JobCountError = Templates.Count == 0
                ? "No job templates in this project."
                : "No simulation is available for the selected template.";
            OnPropertyChanged(nameof(HasJobCountPreview));
            return;
        }

        var result = source.TryCreateJobCountPreview(
            project,
            template,
            simulation.Id,
            out var diagnostics);
        if (!diagnostics.IsDefault)
        {
            foreach (var diagnostic in diagnostics)
            {
                JobCountDiagnostics.Add(DiagnosticRowViewModel.From(diagnostic));
            }
        }

        if (result is null)
        {
            JobCountDefault = null;
            JobCountEffective = null;
            JobCountTotal = null;
            JobCountError = diagnostics.IsDefaultOrEmpty
                ? "The job-count preview could not be created."
                : diagnostics.FirstOrDefault(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)?.Message
                    ?? diagnostics[0].Message;
            OnPropertyChanged(nameof(HasJobCountPreview));
            return;
        }

        JobCountDefault = result.DefaultJobCount;
        JobCountEffective = result.EffectiveJobCount;
        JobCountTotal = result.TotalJobs;
        JobCountError = null;
        OnPropertyChanged(nameof(HasJobCountPreview));
    }
}
