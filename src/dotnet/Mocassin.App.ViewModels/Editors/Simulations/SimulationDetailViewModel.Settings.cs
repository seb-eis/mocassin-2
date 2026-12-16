// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.Core.Geometry;
using Mocassin.Core.Model.Simulations;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Simulations;

internal sealed partial class SimulationDetailViewModel
{
    private void ApplyKindDefaults()
    {
        loading = true;
        try
        {
            if (IsKmc)
            {
                preRunMcspText = "100";
                useFixedNormalization = false;
                normalizationEnergyText = string.Empty;
                maxAttemptFrequencyText = string.Empty;
                electricFieldModulusText = FormatDouble(1.0e7);
                directionAText = "1";
                directionBText = "0";
                directionCText = "0";
                selectedDirectionPreset = "[100]";
            }
            else
            {
                breakToleranceText = "0";
                breakSampleLengthText = "1000";
                breakSampleIntervalText = "100";
                resultSampleText = "200";
            }
        }
        finally
        {
            loading = false;
        }

        OnPropertyChanged(nameof(PreRunMcspText));
        OnPropertyChanged(nameof(UseFixedNormalization));
        OnPropertyChanged(nameof(NormalizationEnergyText));
        OnPropertyChanged(nameof(IsNormalizationFieldEnabled));
        OnPropertyChanged(nameof(MaxAttemptFrequencyText));
        OnPropertyChanged(nameof(ElectricFieldModulusText));
        OnPropertyChanged(nameof(DirectionAText));
        OnPropertyChanged(nameof(DirectionBText));
        OnPropertyChanged(nameof(DirectionCText));
        OnPropertyChanged(nameof(SelectedDirectionPreset));
        OnPropertyChanged(nameof(BreakToleranceText));
        OnPropertyChanged(nameof(BreakSampleLengthText));
        OnPropertyChanged(nameof(BreakSampleIntervalText));
        OnPropertyChanged(nameof(ResultSampleText));
    }

    private void RestoreDefaults()
    {
        if (!CanEditForm)
        {
            return;
        }

        loading = true;
        try
        {
            temperatureText = FormatDouble(1000d);
            targetMcspText = "1000";
            writeOutCountText = "100";
            timeLimitSecondsText = "31536000";
            minSuccessRateText = string.Empty;
            jobCountText = "12";
            rngSeed = string.Empty;
            instruction = string.Empty;
            flags = ExecutionFlags.None;
            if (IsKmc)
            {
                preRunMcspText = "100";
                useFixedNormalization = false;
                normalizationEnergyText = string.Empty;
                maxAttemptFrequencyText = string.Empty;
                electricFieldModulusText = FormatDouble(1.0e7);
                directionAText = "1";
                directionBText = "0";
                directionCText = "0";
                selectedDirectionPreset = "[100]";
            }
            else
            {
                breakToleranceText = "0";
                breakSampleLengthText = "1000";
                breakSampleIntervalText = "100";
                resultSampleText = "200";
            }
        }
        finally
        {
            loading = false;
        }

        OnAllFieldsChanged();
        HasUncommittedChanges = true;
        Recompute();
    }

    private void ClearInvalidFlags()
    {
        if (!HasInvalidFlags || !CanEditForm)
        {
            return;
        }

        flags &= authoredMask;
        OnPropertyChanged(nameof(FlagNoSaving));
        OnPropertyChanged(nameof(FlagNoJumpLogging));
        OnPropertyChanged(nameof(FlagUseFastExp));
        OnPropertyChanged(nameof(FlagDeterministic));
        HasUncommittedChanges = true;
        Recompute();
    }

    private void Recompute()
    {
        if (loading)
        {
            return;
        }

        RefreshPreviewCanCreate();
        RecomputeValidation();
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanCreateJobTemplate));
        ApplyCommand.NotifyCanExecuteChanged();
        ClearInvalidFlagsCommand.NotifyCanExecuteChanged();
        RemoveDuplicatesCommand.NotifyCanExecuteChanged();
        CreateJobTemplateCommand.NotifyCanExecuteChanged();
    }

    private static string FormatDouble(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static Fractional3? PresetVector(string preset) => preset switch
    {
        "[100]" => new Fractional3(1, 0, 0),
        "[010]" => new Fractional3(0, 1, 0),
        "[001]" => new Fractional3(0, 0, 1),
        "[110]" => new Fractional3(1, 1, 0),
        "[111]" => new Fractional3(1, 1, 1),
        _ => null,
    };

    private static string PresetFor(Fractional3 value)
    {
        foreach (var key in new[] { "[100]", "[010]", "[001]", "[110]", "[111]" })
        {
            if (PresetVector(key) is { } vector
                && Math.Abs(vector.A - value.A) < 1e-12
                && Math.Abs(vector.B - value.B) < 1e-12
                && Math.Abs(vector.C - value.C) < 1e-12)
            {
                return key;
            }
        }

        return "Custom";
    }

    private static string NextNewName(ProjectModel snapshot)
    {
        var names = snapshot.Model.Simulations.IsDefault
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : snapshot.Model.Simulations.Select(static simulation => simulation.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; ; index++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"Simulation {index}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

}
