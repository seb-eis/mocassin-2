// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Simulations;
using Mocassin.Symmetry.Geometry;

namespace Mocassin.App.ViewModels.Editors.Simulations;

internal sealed partial class SimulationDetailViewModel
{
    private string? nameError;
    private string? temperatureError;
    private string? temperatureWarning;
    private string? targetMcspError;
    private string? targetMcspWarning;
    private string? writeOutCountError;
    private string? writeOutCountWarning;
    private string? timeLimitError;
    private string? minSuccessRateError;
    private string? minSuccessRateWarning;
    private string? jobCountError;
    private string? jobCountWarning;
    private string? rngSeedError;
    private string? executionFlagsError;
    private string? preRunError;
    private string? preRunWarning;
    private string? normalizationError;
    private string? normalizationWarning;
    private string? maxAttemptFrequencyError;
    private string? fieldModulusError;
    private string? fieldModulusWarning;
    private string? directionError;
    private string? breakToleranceError;
    private string? breakToleranceWarning;
    private string? breakSampleLengthError;
    private string? breakSampleLengthWarning;
    private string? breakSampleIntervalError;
    private string? breakSampleIntervalWarning;
    private string? resultSampleError;
    private string? resultSampleWarning;
    private string fieldPreviewText = "—";
    private string fieldDirectionText = "—";
    private string fieldVectorText = "—";
    private Cartesian3? normalizedDirection;
    private Cartesian3? fieldVector;
    private bool isFormValid;

    public string? NameError { get => nameError; private set { if (SetProperty(ref nameError, value)) { OnPropertyChanged(nameof(HasNameError)); } } }
    public bool HasNameError => !string.IsNullOrWhiteSpace(NameError);
    public string? TemperatureError { get => temperatureError; private set { if (SetProperty(ref temperatureError, value)) { OnPropertyChanged(nameof(HasTemperatureError)); } } }
    public bool HasTemperatureError => !string.IsNullOrWhiteSpace(TemperatureError);
    public string? TemperatureWarning { get => temperatureWarning; private set { if (SetProperty(ref temperatureWarning, value)) { OnPropertyChanged(nameof(HasTemperatureWarning)); } } }
    public bool HasTemperatureWarning => !string.IsNullOrWhiteSpace(TemperatureWarning);
    public string? TargetMcspError { get => targetMcspError; private set { if (SetProperty(ref targetMcspError, value)) { OnPropertyChanged(nameof(HasTargetMcspError)); } } }
    public bool HasTargetMcspError => !string.IsNullOrWhiteSpace(TargetMcspError);
    public string? TargetMcspWarning { get => targetMcspWarning; private set { if (SetProperty(ref targetMcspWarning, value)) { OnPropertyChanged(nameof(HasTargetMcspWarning)); } } }
    public bool HasTargetMcspWarning => !string.IsNullOrWhiteSpace(TargetMcspWarning);
    public string? WriteOutCountError { get => writeOutCountError; private set { if (SetProperty(ref writeOutCountError, value)) { OnPropertyChanged(nameof(HasWriteOutCountError)); } } }
    public bool HasWriteOutCountError => !string.IsNullOrWhiteSpace(WriteOutCountError);
    public string? WriteOutCountWarning { get => writeOutCountWarning; private set { if (SetProperty(ref writeOutCountWarning, value)) { OnPropertyChanged(nameof(HasWriteOutCountWarning)); } } }
    public bool HasWriteOutCountWarning => !string.IsNullOrWhiteSpace(WriteOutCountWarning);
    public string? TimeLimitError { get => timeLimitError; private set { if (SetProperty(ref timeLimitError, value)) { OnPropertyChanged(nameof(HasTimeLimitError)); } } }
    public bool HasTimeLimitError => !string.IsNullOrWhiteSpace(TimeLimitError);
    public string? MinSuccessRateError { get => minSuccessRateError; private set { if (SetProperty(ref minSuccessRateError, value)) { OnPropertyChanged(nameof(HasMinSuccessRateError)); } } }
    public bool HasMinSuccessRateError => !string.IsNullOrWhiteSpace(MinSuccessRateError);
    public string? MinSuccessRateWarning { get => minSuccessRateWarning; private set { if (SetProperty(ref minSuccessRateWarning, value)) { OnPropertyChanged(nameof(HasMinSuccessRateWarning)); } } }
    public bool HasMinSuccessRateWarning => !string.IsNullOrWhiteSpace(MinSuccessRateWarning);
    public string? JobCountError { get => jobCountError; private set { if (SetProperty(ref jobCountError, value)) { OnPropertyChanged(nameof(HasJobCountError)); } } }
    public bool HasJobCountError => !string.IsNullOrWhiteSpace(JobCountError);
    public string? JobCountWarning { get => jobCountWarning; private set { if (SetProperty(ref jobCountWarning, value)) { OnPropertyChanged(nameof(HasJobCountWarning)); } } }
    public bool HasJobCountWarning => !string.IsNullOrWhiteSpace(JobCountWarning);
    public string? RngSeedError { get => rngSeedError; private set { if (SetProperty(ref rngSeedError, value)) { OnPropertyChanged(nameof(HasRngSeedError)); } } }
    public bool HasRngSeedError => !string.IsNullOrWhiteSpace(RngSeedError);
    public string? ExecutionFlagsError { get => executionFlagsError; private set { if (SetProperty(ref executionFlagsError, value)) { OnPropertyChanged(nameof(HasExecutionFlagsError)); } } }
    public bool HasExecutionFlagsError => !string.IsNullOrWhiteSpace(ExecutionFlagsError);
    public bool HasInvalidFlags => (flags & ~authoredMask) != 0;
    public string? PreRunError { get => preRunError; private set { if (SetProperty(ref preRunError, value)) { OnPropertyChanged(nameof(HasPreRunError)); } } }
    public bool HasPreRunError => !string.IsNullOrWhiteSpace(PreRunError);
    public string? PreRunWarning { get => preRunWarning; private set { if (SetProperty(ref preRunWarning, value)) { OnPropertyChanged(nameof(HasPreRunWarning)); } } }
    public bool HasPreRunWarning => !string.IsNullOrWhiteSpace(PreRunWarning);
    public string? NormalizationError { get => normalizationError; private set { if (SetProperty(ref normalizationError, value)) { OnPropertyChanged(nameof(HasNormalizationError)); } } }
    public bool HasNormalizationError => !string.IsNullOrWhiteSpace(NormalizationError);
    public string? NormalizationWarning { get => normalizationWarning; private set { if (SetProperty(ref normalizationWarning, value)) { OnPropertyChanged(nameof(HasNormalizationWarning)); } } }
    public bool HasNormalizationWarning => !string.IsNullOrWhiteSpace(NormalizationWarning);
    public string? MaxAttemptFrequencyError { get => maxAttemptFrequencyError; private set { if (SetProperty(ref maxAttemptFrequencyError, value)) { OnPropertyChanged(nameof(HasMaxAttemptFrequencyError)); } } }
    public bool HasMaxAttemptFrequencyError => !string.IsNullOrWhiteSpace(MaxAttemptFrequencyError);
    public string? FieldModulusError { get => fieldModulusError; private set { if (SetProperty(ref fieldModulusError, value)) { OnPropertyChanged(nameof(HasFieldModulusError)); } } }
    public bool HasFieldModulusError => !string.IsNullOrWhiteSpace(FieldModulusError);
    public string? FieldModulusWarning { get => fieldModulusWarning; private set { if (SetProperty(ref fieldModulusWarning, value)) { OnPropertyChanged(nameof(HasFieldModulusWarning)); } } }
    public bool HasFieldModulusWarning => !string.IsNullOrWhiteSpace(FieldModulusWarning);
    public string? DirectionError { get => directionError; private set { if (SetProperty(ref directionError, value)) { OnPropertyChanged(nameof(HasDirectionError)); } } }
    public bool HasDirectionError => !string.IsNullOrWhiteSpace(DirectionError);
    public string? BreakToleranceError { get => breakToleranceError; private set { if (SetProperty(ref breakToleranceError, value)) { OnPropertyChanged(nameof(HasBreakToleranceError)); } } }
    public bool HasBreakToleranceError => !string.IsNullOrWhiteSpace(BreakToleranceError);
    public string? BreakToleranceWarning { get => breakToleranceWarning; private set { if (SetProperty(ref breakToleranceWarning, value)) { OnPropertyChanged(nameof(HasBreakToleranceWarning)); } } }
    public bool HasBreakToleranceWarning => !string.IsNullOrWhiteSpace(BreakToleranceWarning);
    public string? BreakSampleLengthError { get => breakSampleLengthError; private set { if (SetProperty(ref breakSampleLengthError, value)) { OnPropertyChanged(nameof(HasBreakSampleLengthError)); } } }
    public bool HasBreakSampleLengthError => !string.IsNullOrWhiteSpace(BreakSampleLengthError);
    public string? BreakSampleLengthWarning { get => breakSampleLengthWarning; private set { if (SetProperty(ref breakSampleLengthWarning, value)) { OnPropertyChanged(nameof(HasBreakSampleLengthWarning)); } } }
    public bool HasBreakSampleLengthWarning => !string.IsNullOrWhiteSpace(BreakSampleLengthWarning);
    public string? BreakSampleIntervalError { get => breakSampleIntervalError; private set { if (SetProperty(ref breakSampleIntervalError, value)) { OnPropertyChanged(nameof(HasBreakSampleIntervalError)); } } }
    public bool HasBreakSampleIntervalError => !string.IsNullOrWhiteSpace(BreakSampleIntervalError);
    public string? BreakSampleIntervalWarning { get => breakSampleIntervalWarning; private set { if (SetProperty(ref breakSampleIntervalWarning, value)) { OnPropertyChanged(nameof(HasBreakSampleIntervalWarning)); } } }
    public bool HasBreakSampleIntervalWarning => !string.IsNullOrWhiteSpace(BreakSampleIntervalWarning);
    public string? ResultSampleError { get => resultSampleError; private set { if (SetProperty(ref resultSampleError, value)) { OnPropertyChanged(nameof(HasResultSampleError)); } } }
    public bool HasResultSampleError => !string.IsNullOrWhiteSpace(ResultSampleError);
    public string? ResultSampleWarning { get => resultSampleWarning; private set { if (SetProperty(ref resultSampleWarning, value)) { OnPropertyChanged(nameof(HasResultSampleWarning)); } } }
    public bool HasResultSampleWarning => !string.IsNullOrWhiteSpace(ResultSampleWarning);

    public string FieldPreviewText { get => fieldPreviewText; private set => SetProperty(ref fieldPreviewText, value); }
    public string FieldDirectionText { get => fieldDirectionText; private set => SetProperty(ref fieldDirectionText, value); }
    public string FieldVectorText { get => fieldVectorText; private set => SetProperty(ref fieldVectorText, value); }
    public Cartesian3? NormalizedDirection { get => normalizedDirection; private set => SetProperty(ref normalizedDirection, value); }
    public Cartesian3? FieldVector { get => fieldVector; private set => SetProperty(ref fieldVector, value); }
    public bool IsFormValid { get => isFormValid; private set => SetProperty(ref isFormValid, value); }
    public bool HasDependencyBlockingError => HasBlockingTransitionError;

    private void RecomputeValidation()
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        NameError = ValidateName(errors);
        TemperatureError = null;
        TemperatureWarning = null;
        if (!TryParseDouble(TemperatureText, "Temperature", out var temperature, out var temperatureParseError))
        {
            TemperatureError = temperatureParseError;
            errors.Add(TemperatureError!);
        }
        else if (temperature is < 0.1 or > 10000)
        {
            TemperatureError = "SIM004: Temperature must be finite and within 0.1..10000 K.";
            errors.Add(TemperatureError);
        }
        else if (temperature is < 100 or > 5000)
        {
            TemperatureWarning = "SIM024: Temperature is outside the recommended 100..5000 K band.";
            warnings.Add(TemperatureWarning);
        }

        TargetMcspError = null;
        TargetMcspWarning = null;
        if (!TryParseInteger(TargetMcspText, "Target MCSP", out var targetMcsp, out var targetParseError))
        {
            TargetMcspError = targetParseError;
            errors.Add(TargetMcspError!);
        }
        else if (targetMcsp is < 1 or > 1_000_000)
        {
            TargetMcspError = "SIM005: Target MCSP must be within 1..1,000,000.";
            errors.Add(TargetMcspError);
        }
        else if (targetMcsp > 1000)
        {
            TargetMcspWarning = "SIM025: Target MCSP is above the recommended value of 1000.";
            warnings.Add(TargetMcspWarning);
        }

        WriteOutCountError = null;
        WriteOutCountWarning = null;
        if (!TryParseInteger(WriteOutCountText, "Write-out count", out var writeOut, out var writeOutError))
        {
            WriteOutCountError = writeOutError;
            errors.Add(WriteOutCountError!);
        }
        else if (writeOut is < 0 or > 1000)
        {
            WriteOutCountError = "SIM010: Write-out count must be within 0..1000.";
            errors.Add(WriteOutCountError);
        }
        else if (writeOut != 0 && (writeOut < 5 || writeOut > 100))
        {
            WriteOutCountWarning = "SIM028: Write-out count is outside the recommended 5..100 band; 0 remains allowed.";
            warnings.Add(WriteOutCountWarning);
        }

        TimeLimitError = null;
        if (!string.IsNullOrWhiteSpace(TimeLimitSecondsText))
        {
            if (!TryParseInteger(TimeLimitSecondsText, "Time limit", out var timeLimit, out var timeError))
            {
                TimeLimitError = timeError;
                errors.Add(TimeLimitError!);
            }
            else if (timeLimit <= 0)
            {
                TimeLimitError = "SIM011: Time limit must be positive when present.";
                errors.Add(TimeLimitError);
            }
        }

        MinSuccessRateError = null;
        MinSuccessRateWarning = null;
        if (!string.IsNullOrWhiteSpace(MinSuccessRateText))
        {
            if (!TryParseDouble(MinSuccessRateText, "Minimum success rate", out var minSuccess, out var minError))
            {
                MinSuccessRateError = minError;
                errors.Add(MinSuccessRateError!);
            }
            else if (minSuccess < 0 || minSuccess > int.MaxValue)
            {
                MinSuccessRateError = "SIM012: Minimum success rate must be finite and within 0..int.MaxValue.";
                errors.Add(MinSuccessRateError);
            }
            else if (minSuccess is > 0 and < 10)
            {
                MinSuccessRateWarning = "SIM037: Minimum success rate is positive but below the recommended 10 MCS/s.";
                warnings.Add(MinSuccessRateWarning);
            }
        }

        JobCountError = null;
        JobCountWarning = null;
        if (!TryParseInteger(JobCountText, "Job count", out var jobCount, out var jobError))
        {
            JobCountError = jobError;
            errors.Add(JobCountError!);
        }
        else if (jobCount is < 1 or > 1000)
        {
            JobCountError = "SIM006: Job count must be within 1..1000.";
            errors.Add(JobCountError);
        }
        else if (jobCount < 5 || jobCount > 100)
        {
            JobCountWarning = "SIM026: Job count is outside the recommended 5..100 band.";
            warnings.Add(JobCountWarning);
        }

        RngSeedError = RngSeed.Length > 100
            ? "SIM020: RNG seed must not be longer than 100 characters."
            : null;
        if (RngSeedError is not null)
        {
            errors.Add(RngSeedError);
        }

        ExecutionFlagsError = HasInvalidFlags
            ? "SIM035: Execution flags contain a duplicate, derived, or compiler-owned flag."
            : null;
        if (ExecutionFlagsError is not null)
        {
            errors.Add(ExecutionFlagsError);
        }

        if (IsKmc)
        {
            ValidateKmc(errors, warnings);
            BreakToleranceError = null;
            BreakToleranceWarning = null;
            BreakSampleLengthError = null;
            BreakSampleLengthWarning = null;
            BreakSampleIntervalError = null;
            BreakSampleIntervalWarning = null;
            ResultSampleError = null;
            ResultSampleWarning = null;
        }
        else
        {
            PreRunError = null;
            PreRunWarning = null;
            NormalizationError = null;
            NormalizationWarning = null;
            MaxAttemptFrequencyError = null;
            FieldModulusError = null;
            FieldModulusWarning = null;
            DirectionError = null;
            ClearFieldPreview();
            ValidateMmc(errors, warnings);
        }

        IsFormValid = errors.Count == 0 && !HasBlockingTransitionError;
        SetWarning(warnings.Count == 0 ? null : string.Join(" ", warnings));
        OnPropertyChanged(nameof(HasInvalidFlags));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(HasDependencyBlockingError));
        OnPropertyChanged(nameof(CanCreateJobTemplate));
        ApplyCommand.NotifyCanExecuteChanged();
        ClearInvalidFlagsCommand.NotifyCanExecuteChanged();
    }

    private string? ValidateName(List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            var error = "SIM009: Simulation name must not be empty or whitespace-only.";
            errors.Add(error);
            return error;
        }

        var duplicate = project.Model.Simulations.IsDefault
            ? false
            : project.Model.Simulations.Any(simulation =>
                simulation.Id.Value != ObjectId
                && string.Equals(simulation.Name, Name, StringComparison.OrdinalIgnoreCase));
        if (duplicate)
        {
            var error = "SIM009: Simulation name is used more than once.";
            errors.Add(error);
            return error;
        }

        return null;
    }

    private void ValidateKmc(List<string> errors, List<string> warnings)
    {
        PreRunError = null;
        PreRunWarning = null;
        if (!TryParseInteger(PreRunMcspText, "Pre-run MCSP", out var preRun, out var preRunParseError))
        {
            PreRunError = preRunParseError;
            errors.Add(PreRunError!);
        }
        else if (preRun is < 0 or > 1_000_000)
        {
            PreRunError = "SIM008: Pre-run MCSP must be within 0..1,000,000.";
            errors.Add(PreRunError);
        }
        else if (preRun > 1000)
        {
            PreRunWarning = "SIM027: Pre-run MCSP is above the recommended value of 1000.";
            warnings.Add(PreRunWarning);
        }

        NormalizationError = null;
        NormalizationWarning = null;
        if (UseFixedNormalization)
        {
            if (string.IsNullOrWhiteSpace(NormalizationEnergyText))
            {
                NormalizationError = "Enter a normalization energy or choose Automatic.";
                errors.Add(NormalizationError);
            }
            else if (!TryParseDouble(NormalizationEnergyText, "Normalization energy", out var normalization, out var normError))
            {
                NormalizationError = normError;
                errors.Add(NormalizationError!);
            }
            else if (normalization < 0)
            {
                NormalizationError = "SIM014: Normalization energy must be finite and non-negative when present.";
                errors.Add(NormalizationError);
            }
            else if (normalization > 10)
            {
                NormalizationWarning = "SIM034: Normalization energy is above the recommended 10 eV.";
                warnings.Add(NormalizationWarning);
            }
        }

        MaxAttemptFrequencyError = null;
        if (!string.IsNullOrWhiteSpace(MaxAttemptFrequencyText))
        {
            if (!TryParseDouble(MaxAttemptFrequencyText, "Max attempt frequency", out var maxFreq, out var maxError))
            {
                MaxAttemptFrequencyError = maxError;
                errors.Add(MaxAttemptFrequencyError!);
            }
            else if (maxFreq <= 0)
            {
                MaxAttemptFrequencyError = "SIM015: Maximum attempt frequency must be finite and positive when present.";
                errors.Add(MaxAttemptFrequencyError);
            }
        }

        FieldModulusError = null;
        FieldModulusWarning = null;
        var modulusValid = TryParseDouble(ElectricFieldModulusText, "Electric-field modulus", out var modulus, out var modulusError);
        if (!modulusValid)
        {
            FieldModulusError = modulusError;
            errors.Add(FieldModulusError!);
        }
        else if (modulus < 0)
        {
            FieldModulusError = "SIM013: Electric-field modulus must be finite and non-negative.";
            errors.Add(FieldModulusError);
        }
        else if (modulus is < 1.0e4 or > 1.0e9)
        {
            FieldModulusWarning = "SIM029: Electric-field modulus is outside the recommended 1e4..1e9 V/m band.";
            warnings.Add(FieldModulusWarning);
        }

        DirectionError = null;
        if (!TryParseDirection(out var direction))
        {
            DirectionError = "SIM007: Electric-field direction must have three finite components.";
            errors.Add(DirectionError);
        }
        else if (direction.LengthSquared == 0.0 && modulusValid && modulus != 0.0)
        {
            DirectionError = "SIM007: Electric-field direction must be non-zero for a non-zero field.";
            errors.Add(DirectionError);
        }

        UpdateFieldPreview(direction, modulusValid ? modulus : 0.0);
    }

    private void ValidateMmc(List<string> errors, List<string> warnings)
    {
        BreakToleranceError = null;
        BreakToleranceWarning = null;
        if (!TryParseDouble(BreakToleranceText, "Break tolerance", out var tolerance, out var toleranceError))
        {
            BreakToleranceError = toleranceError;
            errors.Add(BreakToleranceError!);
        }
        else if (tolerance is < 0 or > 1)
        {
            BreakToleranceError = "SIM016: Break tolerance must be finite and within 0..1.";
            errors.Add(BreakToleranceError);
        }
        else if (tolerance > 0.1)
        {
            BreakToleranceWarning = "SIM030: Break tolerance is above the recommended 0.1.";
            warnings.Add(BreakToleranceWarning);
        }

        BreakSampleLengthError = null;
        BreakSampleLengthWarning = null;
        if (!TryParseInteger(BreakSampleLengthText, "Break sample length", out var sampleLength, out var lengthError))
        {
            BreakSampleLengthError = lengthError;
            errors.Add(BreakSampleLengthError!);
        }
        else if (sampleLength is < 0 or > 100_000)
        {
            BreakSampleLengthError = "SIM017: Break sample length must be within 0..100,000 MCSP.";
            errors.Add(BreakSampleLengthError);
        }
        else if (sampleLength > 10_000)
        {
            BreakSampleLengthWarning = "SIM031: Break sample length is above the recommended 10,000 MCSP.";
            warnings.Add(BreakSampleLengthWarning);
        }

        BreakSampleIntervalError = null;
        BreakSampleIntervalWarning = null;
        if (!TryParseInteger(BreakSampleIntervalText, "Break sample interval", out var sampleInterval, out var intervalError))
        {
            BreakSampleIntervalError = intervalError;
            errors.Add(BreakSampleIntervalError!);
        }
        else if (sampleInterval is < 1 or > 1000)
        {
            BreakSampleIntervalError = "SIM018: Break sample interval must be within 1..1000 MCSP.";
            errors.Add(BreakSampleIntervalError);
        }
        else if (sampleInterval > 100)
        {
            BreakSampleIntervalWarning = "SIM032: Break sample interval is above the recommended 100 MCSP.";
            warnings.Add(BreakSampleIntervalWarning);
        }

        ResultSampleError = null;
        ResultSampleWarning = null;
        if (!TryParseInteger(ResultSampleText, "Result sample", out var resultSample, out var resultError))
        {
            ResultSampleError = resultError;
            errors.Add(ResultSampleError!);
        }
        else if (resultSample is < 0 or > 1_000_000)
        {
            ResultSampleError = "SIM019: Result sample must be within 0..1,000,000 MCSP.";
            errors.Add(ResultSampleError);
        }
        else if (resultSample > 10_000)
        {
            ResultSampleWarning = "SIM033: Result sample is above the recommended 10,000 MCSP.";
            warnings.Add(ResultSampleWarning);
        }
    }

    private bool TryBuildSimulation(out Simulation simulation)
    {
        simulation = null!;
        RecomputeValidation();
        if (!IsFormValid || HasBlockingTransitionError)
        {
            return false;
        }

        if (!TryParseDouble(TemperatureText, "Temperature", out var temperature, out _)
            || !TryParseInteger(TargetMcspText, "Target MCSP", out var targetMcsp, out _)
            || !TryParseInteger(WriteOutCountText, "Write-out count", out var writeOut, out _)
            || !TryParseInteger(JobCountText, "Job count", out var jobCount, out _))
        {
            return false;
        }

        long? timeLimit = null;
        if (!string.IsNullOrWhiteSpace(TimeLimitSecondsText))
        {
            if (!TryParseInteger(TimeLimitSecondsText, "Time limit", out var parsedTime, out _))
            {
                return false;
            }

            timeLimit = parsedTime;
        }

        double? minSuccess = null;
        if (!string.IsNullOrWhiteSpace(MinSuccessRateText))
        {
            if (!TryParseDouble(MinSuccessRateText, "Minimum success rate", out var parsedMin, out _))
            {
                return false;
            }

            minSuccess = parsedMin == 0d ? null : parsedMin;
        }

        var seed = string.IsNullOrEmpty(RngSeed) ? null : RngSeed;
        var instructionValue = string.IsNullOrEmpty(Instruction) ? null : Instruction;
        var transitionIds = stagedTransitions.ToImmutableArray();
        var id = SimulationId.Create(ObjectId);

        if (kind == SimulationKind.Kmc)
        {
            if (!TryParseInteger(PreRunMcspText, "Pre-run MCSP", out var preRun, out _)
                || !TryParseDouble(ElectricFieldModulusText, "Electric-field modulus", out var modulus, out _)
                || !TryParseDirection(out var direction))
            {
                return false;
            }

            double? normalization = null;
            if (UseFixedNormalization)
            {
                if (!TryParseDouble(NormalizationEnergyText, "Normalization energy", out var parsedNorm, out _))
                {
                    return false;
                }

                normalization = parsedNorm == 0d ? null : parsedNorm;
            }

            double? maxFrequency = null;
            if (!string.IsNullOrWhiteSpace(MaxAttemptFrequencyText))
            {
                if (!TryParseDouble(MaxAttemptFrequencyText, "Max attempt frequency", out var parsedMax, out _))
                {
                    return false;
                }

                maxFrequency = parsedMax;
            }

            var baseKinetic = loadedSimulation as KineticSimulation
                ?? new KineticSimulation { Id = id, Name = Name };
            simulation = baseKinetic with
            {
                Id = id,
                Name = Name,
                TemperatureK = temperature,
                TargetMcsp = targetMcsp,
                WriteOutCount = (int)writeOut,
                TimeLimitSeconds = timeLimit,
                MinSuccessRate = minSuccess,
                JobCount = (int)jobCount,
                RngSeed = seed,
                Flags = flags,
                Instruction = instructionValue,
                TransitionIds = transitionIds,
                PreRunMcsp = preRun,
                ElectricFieldModulusVm = modulus,
                ElectricFieldDirection = direction,
                NormalizationEnergyEv = normalization,
                MaxAttemptFrequencyHz = maxFrequency,
            };
        }
        else
        {
            if (!TryParseDouble(BreakToleranceText, "Break tolerance", out var tolerance, out _)
                || !TryParseInteger(BreakSampleLengthText, "Break sample length", out var length, out _)
                || !TryParseInteger(BreakSampleIntervalText, "Break sample interval", out var interval, out _)
                || !TryParseInteger(ResultSampleText, "Result sample", out var resultSample, out _))
            {
                return false;
            }

            var baseMetropolis = loadedSimulation as MetropolisSimulation
                ?? new MetropolisSimulation { Id = id, Name = Name };
            simulation = baseMetropolis with
            {
                Id = id,
                Name = Name,
                TemperatureK = temperature,
                TargetMcsp = targetMcsp,
                WriteOutCount = (int)writeOut,
                TimeLimitSeconds = timeLimit,
                MinSuccessRate = minSuccess,
                JobCount = (int)jobCount,
                RngSeed = seed,
                Flags = flags,
                Instruction = instructionValue,
                TransitionIds = transitionIds,
                BreakTolerance = tolerance,
                BreakSampleLengthMcsp = length,
                BreakSampleIntervalMcsp = interval,
                ResultSampleMcsp = resultSample,
            };
        }

        return true;
    }

    private bool TryParseDirection(out Fractional3 direction)
    {
        direction = Fractional3.Zero;
        if (!TryParseDouble(DirectionAText, "Direction A", out var a, out _)
            || !TryParseDouble(DirectionBText, "Direction B", out var b, out _)
            || !TryParseDouble(DirectionCText, "Direction C", out var c, out _))
        {
            return false;
        }

        direction = new Fractional3(a, b, c);
        return direction.IsFinite;
    }

    private void UpdateFieldPreview(Fractional3 direction, double modulus)
    {
        if (!direction.IsFinite)
        {
            ClearFieldPreview();
            return;
        }

        if (direction.LengthSquared == 0.0 && modulus != 0.0)
        {
            NormalizedDirection = null;
            FieldVector = null;
            FieldDirectionText = "—";
            FieldVectorText = "—";
            FieldPreviewText =
                "Direction is zero while the field modulus is non-zero; the field direction is undefined.";
            return;
        }

        if (modulus == 0.0)
        {
            NormalizedDirection = null;
            FieldVector = new Cartesian3(0, 0, 0);
            FieldDirectionText = "—";
            FieldVectorText = "(0, 0, 0) V/m";
            FieldPreviewText = "Zero field: (0, 0, 0) V/m";
            return;
        }

        if (direction.LengthSquared == 0.0)
        {
            ClearFieldPreview();
            return;
        }

        if (!CellGeometry.TryCreate(project.Structure.Cell, out var geometry, out _) || geometry is null)
        {
            ClearFieldPreview();
            return;
        }

        var cartesian = geometry.ToCartesian(direction);
        if (!cartesian.IsFinite || cartesian.Length == 0.0)
        {
            ClearFieldPreview();
            return;
        }

        var unit = cartesian / cartesian.Length;
        var field = unit * modulus;
        NormalizedDirection = unit;
        FieldVector = field;
        FieldDirectionText = string.Create(
            CultureInfo.InvariantCulture,
            $"({unit.X:G9}, {unit.Y:G9}, {unit.Z:G9})");
        FieldVectorText = string.Create(
            CultureInfo.InvariantCulture,
            $"({field.X:G9}, {field.Y:G9}, {field.Z:G9}) V/m");
        FieldPreviewText = $"Normalized Cartesian direction {FieldDirectionText}; field vector {FieldVectorText}";
    }

    private void ClearFieldPreview()
    {
        NormalizedDirection = null;
        FieldVector = null;
        FieldDirectionText = "—";
        FieldVectorText = "—";
        FieldPreviewText = "—";
    }

    private static bool TryParseDouble(string? text, string label, out double value, out string? error)
    {
        if (!NumericExpression.TryParse(text, out value, out var parseError))
        {
            error = $"{label}: {parseError}";
            return false;
        }

        error = null;
        return true;
    }

    private static bool TryParseInteger(string? text, string label, out long value, out string? error)
    {
        value = 0;
        if (!NumericExpression.TryParse(text, out var parsed, out var parseError))
        {
            error = $"{label}: {parseError}";
            return false;
        }

        if (Math.Abs(parsed - Math.Round(parsed)) > 1e-9)
        {
            error = $"{label}: What whole number is expected.";
            return false;
        }

        if (parsed < long.MinValue || parsed > long.MaxValue)
        {
            error = $"{label}: The value is outside the supported 64-bit integer range.";
            return false;
        }

        value = (long)Math.Round(parsed);
        error = null;
        return true;
    }
}
