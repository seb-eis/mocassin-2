// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

/// <summary>
/// Staged settings form shared by collection base settings and configuration overrides. Blank input means inherit
/// (<see langword="null"/>); explicit zero and explicit <see cref="ExecutionFlags.None"/> are preserved.
/// </summary>
internal sealed class JobTemplateSettingsFormViewModel : ObservableObject
{
    private ImmutableArray<JobExtension>? preservedExtensions;
    private bool clearExtensionsStaged;
    private string extensionsDiagnosticsText = string.Empty;
    private JobSettings? loadedLayer;
    private SimulationKind? kind;
    private JobSettings? inherited;
    private string temperatureText = string.Empty;
    private string targetMcspText = string.Empty;
    private string writeOutCountText = string.Empty;
    private string timeLimitSecondsText = string.Empty;
    private string minSuccessRateText = string.Empty;
    private string instruction = string.Empty;
    private bool overrideFlags;
    private bool flagNoSaving;
    private bool flagNoJumpLogging;
    private bool flagUseFastExp;
    private bool flagDeterministic;
    private string preRunMcspText = string.Empty;
    private bool useFixedNormalization;
    private string normalizationEnergyText = string.Empty;
    private string maxAttemptFrequencyText = string.Empty;
    private string electricFieldModulusText = string.Empty;
    private string directionAText = string.Empty;
    private string directionBText = string.Empty;
    private string directionCText = string.Empty;
    private string breakToleranceText = string.Empty;
    private string breakSampleLengthText = string.Empty;
    private string breakSampleIntervalText = string.Empty;
    private string resultSampleText = string.Empty;
    private bool hasIncompatibleFields;
    private string incompatibleFieldsSummary = string.Empty;
    private string parseError = string.Empty;

    public JobTemplateSettingsFormViewModel()
    {
        ClearExtensionsCommand = new RelayCommand(ClearExtensions, () => CanEdit && HasExtensions);
    }

    public event EventHandler? Changed;

    public string ModeLabel { get; set; } = "settings";

    public bool IsKmc => kind == SimulationKind.Kmc;

    public bool IsMmc => kind == SimulationKind.Mmc;

    public string TemperatureInheritedText { get; private set; } = "—";
    public string TargetMcspInheritedText { get; private set; } = "—";
    public string TimeLimitInheritedText { get; private set; } = "—";
    public string MinSuccessRateInheritedText { get; private set; } = "—";
    public string InstructionInheritedText { get; private set; } = "—";
    public string FlagsInheritedText { get; private set; } = "—";
    public string PreRunInheritedText { get; private set; } = "—";
    public string NormalizationInheritedText { get; private set; } = "—";
    public string MaxAttemptInheritedText { get; private set; } = "—";
    public string FieldModulusInheritedText { get; private set; } = "—";
    public string FieldDirectionInheritedText { get; private set; } = "—";
    public string BreakToleranceInheritedText { get; private set; } = "—";
    public string BreakSampleLengthInheritedText { get; private set; } = "—";
    public string BreakSampleIntervalInheritedText { get; private set; } = "—";
    public string ResultSampleInheritedText { get; private set; } = "—";

    public string ParseError { get => parseError; private set => SetProperty(ref parseError, value); }

    public bool HasIncompatibleFields
    {
        get => hasIncompatibleFields;
        private set => SetProperty(ref hasIncompatibleFields, value);
    }

    public string IncompatibleFieldsSummary
    {
        get => incompatibleFieldsSummary;
        private set => SetProperty(ref incompatibleFieldsSummary, value);
    }

    public bool CanEdit { get; set; } = true;

    public bool HasExtensions => preservedExtensions is { Length: > 0 } && !clearExtensionsStaged;

    public bool HasClearExtensionsRepair => preservedExtensions is { Length: > 0 } && !clearExtensionsStaged;

    public string ExtensionsSummary
    {
        get
        {
            if (clearExtensionsStaged)
            {
                return "Clear extensions staged (inherit)";
            }

            if (preservedExtensions is not { } extensions)
            {
                return "Inherit";
            }

            if (extensions.Length == 0)
            {
                return "Overridden (empty)";
            }

            var nullCount = extensions.Count(static extension => extension is null);
            return nullCount == 0
                ? $"{extensions.Length} configured"
                : $"{extensions.Length} configured ({nullCount} null/invalid)";
        }
    }

    public string ExtensionsDiagnosticsText
    {
        get => extensionsDiagnosticsText;
        private set
        {
            if (SetProperty(ref extensionsDiagnosticsText, value))
            {
                OnPropertyChanged(nameof(HasExtensionsDiagnostics));
            }
        }
    }

    public bool HasExtensionsDiagnostics => !string.IsNullOrWhiteSpace(ExtensionsDiagnosticsText);
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound view-model help property.")]
    public string ClearExtensionsHelpText =>
        "Stage clearing this settings layer's extensions; Apply commits the inherited (null) extension layer.";
    public IRelayCommand ClearExtensionsCommand { get; }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound view-model help property.")]
    public string InstructionHelpText =>
        "Optional instruction override; empty means inherit. In v1 an empty instruction cannot override a non-null inherited instruction.";

    public string TemperatureText { get => temperatureText; set => Set(ref temperatureText, value, nameof(TemperatureText)); }
    public string TargetMcspText { get => targetMcspText; set => Set(ref targetMcspText, value, nameof(TargetMcspText)); }
    public string WriteOutCountText { get => writeOutCountText; set => Set(ref writeOutCountText, value, nameof(WriteOutCountText)); }
    public string TimeLimitSecondsText { get => timeLimitSecondsText; set => Set(ref timeLimitSecondsText, value, nameof(TimeLimitSecondsText)); }
    public string MinSuccessRateText { get => minSuccessRateText; set => Set(ref minSuccessRateText, value, nameof(MinSuccessRateText)); }
    public string Instruction { get => instruction; set => Set(ref instruction, value, nameof(Instruction)); }
    public bool OverrideFlags { get => overrideFlags; set => Set(ref overrideFlags, value, nameof(OverrideFlags)); }
    public bool FlagNoSaving { get => flagNoSaving; set => Set(ref flagNoSaving, value, nameof(FlagNoSaving)); }
    public bool FlagNoJumpLogging { get => flagNoJumpLogging; set => Set(ref flagNoJumpLogging, value, nameof(FlagNoJumpLogging)); }
    public bool FlagUseFastExp { get => flagUseFastExp; set => Set(ref flagUseFastExp, value, nameof(FlagUseFastExp)); }
    public bool FlagDeterministic { get => flagDeterministic; set => Set(ref flagDeterministic, value, nameof(FlagDeterministic)); }
    public string PreRunMcspText { get => preRunMcspText; set => Set(ref preRunMcspText, value, nameof(PreRunMcspText)); }
    public bool UseFixedNormalization
    {
        get => useFixedNormalization;
        set
        {
            if (!SetProperty(ref useFixedNormalization, value))
            {
                return;
            }

            if (!value && !string.IsNullOrEmpty(normalizationEnergyText))
            {
                normalizationEnergyText = string.Empty;
                OnPropertyChanged(nameof(NormalizationEnergyText));
            }

            OnPropertyChanged(nameof(SelectedDirectionPreset));
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public string NormalizationEnergyText { get => normalizationEnergyText; set => Set(ref normalizationEnergyText, value, nameof(NormalizationEnergyText)); }
    public string MaxAttemptFrequencyText { get => maxAttemptFrequencyText; set => Set(ref maxAttemptFrequencyText, value, nameof(MaxAttemptFrequencyText)); }
    public string ElectricFieldModulusText { get => electricFieldModulusText; set => Set(ref electricFieldModulusText, value, nameof(ElectricFieldModulusText)); }
    public string DirectionAText { get => directionAText; set => Set(ref directionAText, value, nameof(DirectionAText)); }
    public string DirectionBText { get => directionBText; set => Set(ref directionBText, value, nameof(DirectionBText)); }
    public string DirectionCText { get => directionCText; set => Set(ref directionCText, value, nameof(DirectionCText)); }
    public string BreakToleranceText { get => breakToleranceText; set => Set(ref breakToleranceText, value, nameof(BreakToleranceText)); }
    public string BreakSampleLengthText { get => breakSampleLengthText; set => Set(ref breakSampleLengthText, value, nameof(BreakSampleLengthText)); }
    public string BreakSampleIntervalText { get => breakSampleIntervalText; set => Set(ref breakSampleIntervalText, value, nameof(BreakSampleIntervalText)); }
    public string ResultSampleText { get => resultSampleText; set => Set(ref resultSampleText, value, nameof(ResultSampleText)); }

    public IReadOnlyList<string> DirectionPresets { get; } = ["Custom", "[100]", "[010]", "[001]", "[110]", "[111]"];

    public string SelectedDirectionPreset
    {
        get => PresetFor(DirectionAText, DirectionBText, DirectionCText);
        set
        {
            if (PresetVector(value) is { } vector)
            {
                DirectionAText = Format(vector.A);
                DirectionBText = Format(vector.B);
                DirectionCText = Format(vector.C);
            }

            OnPropertyChanged();
        }
    }

    public void Load(JobSettings? layer, SimulationKind? simulationKind, JobSettings? inheritedSettings, string modeLabel)
    {
        loadedLayer = layer;
        kind = simulationKind;
        inherited = inheritedSettings;
        ModeLabel = modeLabel;
        var value = layer ?? new JobSettings();
        temperatureText = Optional(value.TemperatureK);
        targetMcspText = Optional(value.TargetMcsp);
        writeOutCountText = Optional(value.WriteOutCount);
        timeLimitSecondsText = Optional(value.TimeLimitSeconds);
        minSuccessRateText = Optional(value.MinSuccessRate);
        instruction = value.Instruction ?? string.Empty;
        overrideFlags = value.Flags is not null;
        var flags = value.Flags ?? ExecutionFlags.None;
        flagNoSaving = flags.HasFlag(ExecutionFlags.NoSaving);
        flagNoJumpLogging = flags.HasFlag(ExecutionFlags.NoJumpLogging);
        flagUseFastExp = flags.HasFlag(ExecutionFlags.UseFastExp);
        flagDeterministic = flags.HasFlag(ExecutionFlags.Deterministic);
        preRunMcspText = Optional(value.PreRunMcsp);
        useFixedNormalization = value.NormalizationEnergyEv is not null;
        normalizationEnergyText = Optional(value.NormalizationEnergyEv);
        maxAttemptFrequencyText = Optional(value.MaxAttemptFrequencyHz);
        electricFieldModulusText = Optional(value.ElectricFieldModulusVm);
        directionAText = Optional(value.ElectricFieldDirection?.A);
        directionBText = Optional(value.ElectricFieldDirection?.B);
        directionCText = Optional(value.ElectricFieldDirection?.C);
        breakToleranceText = Optional(value.BreakTolerance);
        breakSampleLengthText = Optional(value.BreakSampleLengthMcsp);
        breakSampleIntervalText = Optional(value.BreakSampleIntervalMcsp);
        resultSampleText = Optional(value.ResultSampleMcsp);
        preservedExtensions = value.Extensions is { } loadedExtensions
            ? (loadedExtensions.IsDefault ? ImmutableArray<JobExtension>.Empty : loadedExtensions)
            : null;
        clearExtensionsStaged = false;
        RefreshExtensionDiagnostics();

        RefreshInheritedHints();
        RefreshIncompatibleFields();
        ParseError = string.Empty;
        OnPropertyChanged(string.Empty);
    }

    public void RefreshKind(SimulationKind? simulationKind, JobSettings? inheritedSettings)
    {
        kind = simulationKind;
        inherited = inheritedSettings;
        RefreshInheritedHints();
        RefreshIncompatibleFields();
        OnPropertyChanged(nameof(IsKmc));
        OnPropertyChanged(nameof(IsMmc));
    }

    public bool TryBuild(out JobSettings? settings, out string? error)
    {
        settings = null;
        error = null;
        ParseError = string.Empty;
        try
        {
            var hasAny = false;
            double? temperature = ParseOptionalDoubleValue(TemperatureText, "Temperature", ref hasAny);
            long? targetMcsp = ParseOptionalLong(TargetMcspText, "Target MCSP", ref hasAny);
            int? writeOut = ParseOptionalInt(WriteOutCountText, "Write-out count", ref hasAny);
            long? timeLimit = ParseOptionalLong(TimeLimitSecondsText, "Time limit", ref hasAny);
            double? minSuccess = ParseOptionalDoubleValue(MinSuccessRateText, "Minimum success rate", ref hasAny);
            string? instructionValue = string.IsNullOrEmpty(Instruction) ? null : Instruction;
            hasAny |= instructionValue is not null;
            ExecutionFlags? flags = null;
            if (OverrideFlags)
            {
                hasAny = true;
                flags = ExecutionFlags.None
                    | (FlagNoSaving ? ExecutionFlags.NoSaving : ExecutionFlags.None)
                    | (FlagNoJumpLogging ? ExecutionFlags.NoJumpLogging : ExecutionFlags.None)
                    | (FlagUseFastExp ? ExecutionFlags.UseFastExp : ExecutionFlags.None)
                    | (FlagDeterministic ? ExecutionFlags.Deterministic : ExecutionFlags.None);
            }

            long? preRun = null;
            double? fieldModulus = null;
            Fractional3? fieldDirection = null;
            double? normalization = null;
            double? maxAttempt = null;
            double? breakTolerance = null;
            long? breakLength = null;
            long? breakInterval = null;
            long? resultSample = null;
            if (kind == SimulationKind.Kmc)
            {
                preRun = ParseOptionalLong(PreRunMcspText, "Pre-run MCSP", ref hasAny);
                fieldModulus = ParseOptionalDoubleValue(ElectricFieldModulusText, "Electric-field modulus", ref hasAny);
                if (!string.IsNullOrWhiteSpace(DirectionAText) ||
                    !string.IsNullOrWhiteSpace(DirectionBText) ||
                    !string.IsNullOrWhiteSpace(DirectionCText))
                {
                    var a = ParseRequiredDouble(DirectionAText, "Direction A");
                    var b = ParseRequiredDouble(DirectionBText, "Direction B");
                    var c = ParseRequiredDouble(DirectionCText, "Direction C");
                    fieldDirection = new Fractional3(a, b, c);
                    hasAny = true;
                }

                if (UseFixedNormalization)
                {
                    normalization = ParseOptionalDoubleValue(NormalizationEnergyText, "Normalization energy", ref hasAny);
                    if (normalization is null)
                    {
                        throw new FormatException("Enter a normalization energy or choose Automatic.");
                    }
                }

                maxAttempt = ParseOptionalDoubleValue(MaxAttemptFrequencyText, "Max attempt frequency", ref hasAny);
            }
            else if (kind == SimulationKind.Mmc)
            {
                breakTolerance = ParseOptionalDoubleValue(BreakToleranceText, "Break tolerance", ref hasAny);
                breakLength = ParseOptionalLong(BreakSampleLengthText, "Break sample length", ref hasAny);
                breakInterval = ParseOptionalLong(BreakSampleIntervalText, "Break sample interval", ref hasAny);
                resultSample = ParseOptionalLong(ResultSampleText, "Result sample", ref hasAny);
            }

            ImmutableArray<JobExtension>? extensions = preservedExtensions is { } preserved
                ? [.. preserved]
                : null;

            if (extensions is not null)
            {
                hasAny = true;
            }

            if (!hasAny)
            {
                return true;
            }

            settings = new JobSettings
            {
                TemperatureK = temperature,
                TargetMcsp = targetMcsp,
                WriteOutCount = writeOut,
                TimeLimitSeconds = timeLimit,
                MinSuccessRate = minSuccess,
                Flags = flags,
                Instruction = instructionValue,
                PreRunMcsp = kind == SimulationKind.Kmc
                    ? preRun
                    : LoadedOtherKind(kind, loadedLayer, s => s.PreRunMcsp),
                ElectricFieldModulusVm = kind == SimulationKind.Kmc
                    ? fieldModulus
                    : LoadedOtherKind(kind, loadedLayer, s => s.ElectricFieldModulusVm),
                ElectricFieldDirection = kind == SimulationKind.Kmc
                    ? fieldDirection
                    : LoadedOtherKind(kind, loadedLayer, s => s.ElectricFieldDirection),
                NormalizationEnergyEv = kind == SimulationKind.Kmc
                    ? normalization
                    : LoadedOtherKind(kind, loadedLayer, s => s.NormalizationEnergyEv),
                MaxAttemptFrequencyHz = kind == SimulationKind.Kmc
                    ? maxAttempt
                    : LoadedOtherKind(kind, loadedLayer, s => s.MaxAttemptFrequencyHz),
                BreakTolerance = kind == SimulationKind.Mmc
                    ? breakTolerance
                    : LoadedOtherKind(kind, loadedLayer, s => s.BreakTolerance),
                BreakSampleLengthMcsp = kind == SimulationKind.Mmc
                    ? breakLength
                    : LoadedOtherKind(kind, loadedLayer, s => s.BreakSampleLengthMcsp),
                BreakSampleIntervalMcsp = kind == SimulationKind.Mmc
                    ? breakInterval
                    : LoadedOtherKind(kind, loadedLayer, s => s.BreakSampleIntervalMcsp),
                ResultSampleMcsp = kind == SimulationKind.Mmc
                    ? resultSample
                    : LoadedOtherKind(kind, loadedLayer, s => s.ResultSampleMcsp),
                Extensions = extensions,
            };

            var diagnostics = JobSettingsValidator.Validate(
                settings,
                kind,
                new ModelPath("jobTemplate", Guid.Empty, ModeLabel));
            if (diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            {
                error = string.Join(" ", diagnostics
                    .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                    .Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
                settings = null;
                return false;
            }

            return true;
        }
        catch (FormatException exception)
        {
            ParseError = exception.Message;
            error = exception.Message;
            return false;
        }
    }

    public void ClearExtensions()
    {
        if (!CanEdit || preservedExtensions is null)
        {
            return;
        }

        preservedExtensions = null;
        clearExtensionsStaged = true;
        RefreshExtensionDiagnostics();
        OnPropertyChanged(nameof(ExtensionsSummary));
        OnPropertyChanged(nameof(HasExtensions));
        OnPropertyChanged(nameof(HasClearExtensionsRepair));
        ClearExtensionsCommand.NotifyCanExecuteChanged();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshExtensionDiagnostics()
    {
        if (preservedExtensions is not { } extensions)
        {
            ExtensionsDiagnosticsText = string.Empty;
            return;
        }

        var diagnostics = JobSettingsValidator.Validate(
            new JobSettings { Extensions = extensions },
            null,
            new ModelPath("jobTemplate", Guid.Empty, ModeLabel),
            validateKindApplicability: false);
        ExtensionsDiagnosticsText = string.Join(
            " ",
            diagnostics
                .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
    }

    public void ClearIncompatibleFields()
    {
        if (loadedLayer is not null)
        {
            loadedLayer = ClearKindIncompatible(loadedLayer, kind ?? SimulationKind.Kmc);
            Load(loadedLayer, kind, inherited, ModeLabel);
        }
    }

    public static IReadOnlyList<string> KindIncompatibleFieldNames(JobSettings? settings, SimulationKind kind)
    {
        if (settings is null)
        {
            return [];
        }

        var invalid = new List<string>();
        if (kind == SimulationKind.Kmc)
        {
            if (settings.BreakTolerance is not null) { invalid.Add("breakTolerance"); }
            if (settings.BreakSampleLengthMcsp is not null) { invalid.Add("breakSampleLengthMcsp"); }
            if (settings.BreakSampleIntervalMcsp is not null) { invalid.Add("breakSampleIntervalMcsp"); }
            if (settings.ResultSampleMcsp is not null) { invalid.Add("resultSampleMcsp"); }
        }
        else
        {
            if (settings.PreRunMcsp is not null) { invalid.Add("preRunMcsp"); }
            if (settings.ElectricFieldModulusVm is not null) { invalid.Add("electricFieldModulusVm"); }
            if (settings.ElectricFieldDirection is not null) { invalid.Add("electricFieldDirection"); }
            if (settings.NormalizationEnergyEv is not null) { invalid.Add("normalizationEnergyEv"); }
            if (settings.MaxAttemptFrequencyHz is not null) { invalid.Add("maxAttemptFrequencyHz"); }
        }

        return invalid;
    }

    public static JobSettings? ClearKindIncompatible(JobSettings? settings, SimulationKind kind)
    {
        if (settings is null)
        {
            return null;
        }

        var cleared = kind == SimulationKind.Kmc
            ? settings with
            {
                BreakTolerance = null,
                BreakSampleLengthMcsp = null,
                BreakSampleIntervalMcsp = null,
                ResultSampleMcsp = null,
            }
            : settings with
            {
                PreRunMcsp = null,
                ElectricFieldModulusVm = null,
                ElectricFieldDirection = null,
                NormalizationEnergyEv = null,
                MaxAttemptFrequencyHz = null,
            };
        return IsEmpty(cleared) ? null : cleared;
    }

    private void RefreshInheritedHints()
    {
        var value = inherited;
        TemperatureInheritedText = Hint(value?.TemperatureK, "K");
        TargetMcspInheritedText = Hint(value?.TargetMcsp, "MCSP");
        TimeLimitInheritedText = Hint(value?.TimeLimitSeconds, "s");
        MinSuccessRateInheritedText = Hint(value?.MinSuccessRate, "MCS/s");
        InstructionInheritedText = string.IsNullOrEmpty(value?.Instruction) ? "None" : value!.Instruction!;
        FlagsInheritedText = value?.Flags is { } flags ? flags.ToString() : "None";
        PreRunInheritedText = Hint(value?.PreRunMcsp, "MCSP");
        NormalizationInheritedText = Hint(value?.NormalizationEnergyEv, "eV");
        MaxAttemptInheritedText = Hint(value?.MaxAttemptFrequencyHz, "Hz");
        FieldModulusInheritedText = Hint(value?.ElectricFieldModulusVm, "V/m");
        FieldDirectionInheritedText = value?.ElectricFieldDirection is { } direction
            ? string.Create(CultureInfo.InvariantCulture, $"({direction.A:R}, {direction.B:R}, {direction.C:R})")
            : "—";
        BreakToleranceInheritedText = Hint(value?.BreakTolerance, string.Empty);
        BreakSampleLengthInheritedText = Hint(value?.BreakSampleLengthMcsp, "MCSP");
        BreakSampleIntervalInheritedText = Hint(value?.BreakSampleIntervalMcsp, "MCSP");
        ResultSampleInheritedText = Hint(value?.ResultSampleMcsp, "MCSP");
        OnPropertyChanged(nameof(TemperatureInheritedText));
        OnPropertyChanged(nameof(TargetMcspInheritedText));
        OnPropertyChanged(nameof(TimeLimitInheritedText));
        OnPropertyChanged(nameof(MinSuccessRateInheritedText));
        OnPropertyChanged(nameof(InstructionInheritedText));
        OnPropertyChanged(nameof(FlagsInheritedText));
        OnPropertyChanged(nameof(PreRunInheritedText));
        OnPropertyChanged(nameof(NormalizationInheritedText));
        OnPropertyChanged(nameof(MaxAttemptInheritedText));
        OnPropertyChanged(nameof(FieldModulusInheritedText));
        OnPropertyChanged(nameof(FieldDirectionInheritedText));
        OnPropertyChanged(nameof(BreakToleranceInheritedText));
        OnPropertyChanged(nameof(BreakSampleLengthInheritedText));
        OnPropertyChanged(nameof(BreakSampleIntervalInheritedText));
        OnPropertyChanged(nameof(ResultSampleInheritedText));
    }

    private void RefreshIncompatibleFields()
    {
        var invalid = kind is { } simulationKind
            ? KindIncompatibleFieldNames(loadedLayer, simulationKind)
            : [];
        HasIncompatibleFields = invalid.Count > 0;
        IncompatibleFieldsSummary = invalid.Count == 0
            ? string.Empty
            : $"Incompatible overrides (JOB015): {string.Join(", ", invalid)}";
    }

    private static double? ParseOptionalDoubleValue(string text, string label, ref bool hasAny)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        hasAny = true;
        return ParseRequiredDouble(text, label);
    }

    private static double ParseRequiredDouble(string text, string label)
    {
        if (!NumericExpression.TryParse(text, out var value, out var parseError))
        {
            throw new FormatException($"{label}: {parseError}");
        }

        return value;
    }

    private static long? ParseOptionalLong(string text, string label, ref bool hasAny)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        hasAny = true;
        var value = ParseRequiredDouble(text, label);
        if (value != Math.Truncate(value) || value is < long.MinValue or > long.MaxValue)
        {
            throw new FormatException($"{label} must be a whole number.");
        }

        return (long)value;
    }

    private static int? ParseOptionalInt(string text, string label, ref bool hasAny)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        hasAny = true;
        var value = ParseRequiredDouble(text, label);
        if (value != Math.Truncate(value) || value is < int.MinValue or > int.MaxValue)
        {
            throw new FormatException($"{label} must be a whole number.");
        }

        return (int)value;
    }

    private static string Optional(double? value) =>
        value is { } number ? number.ToString("R", CultureInfo.InvariantCulture) : string.Empty;

    private static string Optional(long? value) =>
        value is { } number ? number.ToString(CultureInfo.InvariantCulture) : string.Empty;

    private static string Optional(int? value) =>
        value is { } number ? number.ToString(CultureInfo.InvariantCulture) : string.Empty;

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Hint(double? value, string unit) =>
        value is { } number ? $"{number.ToString("R", CultureInfo.InvariantCulture)} {unit}".Trim() : "None";

    private static string Hint(long? value, string unit) =>
        value is { } number ? $"{number.ToString(CultureInfo.InvariantCulture)} {unit}".Trim() : "None";

    private static string Hint(int? value, string unit) =>
        value is { } number ? $"{number.ToString(CultureInfo.InvariantCulture)} {unit}".Trim() : "None";

    private static Fractional3? PresetVector(string preset) => preset switch
    {
        "[100]" => new Fractional3(1, 0, 0),
        "[010]" => new Fractional3(0, 1, 0),
        "[001]" => new Fractional3(0, 0, 1),
        "[110]" => new Fractional3(1, 1, 0),
        "[111]" => new Fractional3(1, 1, 1),
        _ => null,
    };

    private static string PresetFor(string a, string b, string c)
    {
        if (string.IsNullOrWhiteSpace(a) && string.IsNullOrWhiteSpace(b) && string.IsNullOrWhiteSpace(c))
        {
            return "Custom";
        }

        if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var av) &&
            double.TryParse(string.IsNullOrWhiteSpace(b) ? "0" : b, NumberStyles.Float, CultureInfo.InvariantCulture, out var bv) &&
            double.TryParse(string.IsNullOrWhiteSpace(c) ? "0" : c, NumberStyles.Float, CultureInfo.InvariantCulture, out var cv))
        {
            foreach (var preset in new[] { "[100]", "[010]", "[001]", "[110]", "[111]" })
            {
                if (PresetVector(preset) is { } vector &&
                    Math.Abs(vector.A - av) < 1e-12 &&
                    Math.Abs(vector.B - bv) < 1e-12 &&
                    Math.Abs(vector.C - cv) < 1e-12)
                {
                    return preset;
                }
            }
        }

        return "Custom";
    }

    private void Set<T>(ref T field, T value, string name)
    {
        if (SetProperty(ref field, value, name))
        {
            OnPropertyChanged(nameof(SelectedDirectionPreset));
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static T? LoadedOtherKind<T>(SimulationKind? kind, JobSettings? loaded, Func<JobSettings, T?> selector)
        where T : struct => kind is null && loaded is not null ? selector(loaded) : null;

    private static bool IsEmpty(JobSettings settings) =>
        settings.TemperatureK is null && settings.TargetMcsp is null && settings.WriteOutCount is null &&
        settings.TimeLimitSeconds is null && settings.MinSuccessRate is null && settings.Flags is null &&
        string.IsNullOrEmpty(settings.Instruction) && settings.PreRunMcsp is null &&
        settings.ElectricFieldModulusVm is null && settings.ElectricFieldDirection is null &&
        settings.NormalizationEnergyEv is null && settings.MaxAttemptFrequencyHz is null &&
        settings.BreakTolerance is null && settings.BreakSampleLengthMcsp is null &&
        settings.BreakSampleIntervalMcsp is null && settings.ResultSampleMcsp is null &&
        settings.Extensions is null;
}
