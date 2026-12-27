// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Jobs.Preview;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal sealed record JobTemplateDiagnosticRow(Diagnostic Diagnostic)
{
    public string Code => Diagnostic.Code;
    public string Severity => Diagnostic.Severity.ToString();
    public string Message => Diagnostic.Message;
    public string Path => Diagnostic.Path?.ToString() ?? string.Empty;
    public string Text => Diagnostic.Path is null
        ? $"{Diagnostic.Code} {Diagnostic.Severity}: {Diagnostic.Message}"
        : $"{Diagnostic.Code} {Diagnostic.Severity}: {Diagnostic.Message} ({Diagnostic.Path})";
}

internal sealed record JobTemplatePreviewConfigRow(
    string CollectionName,
    string ConfigName,
    int JobCount,
    string JobIdRange,
    string Lattice,
    int Positions,
    string Charge,
    string Neutrality,
    string Dopings);

internal sealed record JobTemplatePreviewOptimizerRow(
    string CollectionName,
    string SiteId,
    string ParticleId,
    int TargetCount,
    string RemovedStarts);

/// <summary>
/// Projection of the shared job-expansion preview, diagnostics, compile state, and 26C build boundary.
/// </summary>
internal sealed class JobTemplateExpansionPreviewViewModel : ObservableObject, IDisposable
{
    private readonly IJobTemplatePreviewSource source;
    private readonly IProjectModelHasher modelHasher;
    private readonly IUiDispatcher dispatcher;
    private readonly PreviewScheduler scheduler;
    private readonly IBuildTemplateShortcut buildShortcut;
    private JobTemplatePreview? preview;
    private ImmutableArray<Diagnostic> diagnostics = [];
    private string statusText = "Not compiled — compile to preview.";
    private bool isCompiling;
    private bool isPreviewing;
    private bool isStale;
    private string templateFingerprint = string.Empty;

    public JobTemplateExpansionPreviewViewModel(
        IJobTemplatePreviewSource source,
        IProjectModelHasher modelHasher,
        IUiDispatcher dispatcher,
        TimeProvider timeProvider,
        IBuildTemplateShortcut buildShortcut)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.buildShortcut = buildShortcut ?? throw new ArgumentNullException(nameof(buildShortcut));
        scheduler = new PreviewScheduler(timeProvider, dispatcher);
        BuildTemplateCommand = new AsyncRelayCommand(BuildTemplateAsync, () => CanBuildTemplate);
    }

    public JobTemplatePreview? Preview
    {
        get => preview;
        private set
        {
            if (SetProperty(ref preview, value))
            {
                OnPropertyChanged(nameof(HasPreview));
                OnPropertyChanged(nameof(TotalJobsText));
                OnPropertyChanged(nameof(JobIdRangeText));
                OnPropertyChanged(nameof(SeedFingerprint));
                OnPropertyChanged(nameof(EstimatedPackageBytesText));
                OnPropertyChanged(nameof(EstimatedPackageSizeText));
                OnPropertyChanged(nameof(ConfigRows));
                OnPropertyChanged(nameof(OptimizerRows));
            }
        }
    }

    public bool HasPreview => preview is not null;
    public string TotalJobsText => preview?.Build.TotalJobs.ToString(CultureInfo.InvariantCulture) ?? "—";
    public string JobIdRangeText => preview is null ? "—" : FormRange(preview.Build.FirstJobId, preview.Build.LastJobId);
    public string SeedFingerprint => preview?.Build.SeedFingerprint ?? string.Empty;
    public long? EstimatedPackageBytes => preview?.EstimatedPackageBytes;
    public string EstimatedPackageBytesText => preview is null
        ? "—"
        : $"{preview.EstimatedPackageBytes.ToString(CultureInfo.InvariantCulture)} bytes";
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound preview property.")]
    public string EstimatedPackageSizeText =>
        "Advisory estimate of variable job/lattice package data (uncompressed, no lattice reuse; excludes shared model payload); measured exactly after a build.";

    public ImmutableArray<Diagnostic> Diagnostics
    {
        get => diagnostics;
        private set
        {
            diagnostics = value.IsDefault ? [] : value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DiagnosticRows));
            OnPropertyChanged(nameof(HasDiagnostics));
        }
    }

    public IReadOnlyList<JobTemplateDiagnosticRow> DiagnosticRows =>
        [.. Diagnostics.Select(static diagnostic => new JobTemplateDiagnosticRow(diagnostic))];

    public bool HasDiagnostics => !Diagnostics.IsDefaultOrEmpty;

    public IReadOnlyList<JobTemplatePreviewConfigRow> ConfigRows
    {
        get
        {
            if (preview is null)
            {
                return [];
            }

            var rows = new List<JobTemplatePreviewConfigRow>();
            foreach (var collection in preview.Build.Collections)
            {
                foreach (var config in collection.Configs)
                {
                    var range = preview.ConfigRanges.FirstOrDefault(candidate =>
                        string.Equals(candidate.ConfigId.Value.ToString("D", CultureInfo.InvariantCulture), config.Id, StringComparison.Ordinal));
                    var dopings = string.Join(
                        "; ",
                        config.Dopings.Select(static doping =>
                            $"{doping.DopingId}: req {doping.RequestedFraction:R}, applied {doping.AppliedPrimary}/{doping.AppliedDependent}"));
                    rows.Add(new JobTemplatePreviewConfigRow(
                        collection.Name,
                        config.Name,
                        config.JobCount,
                        range is null ? "—" : FormRange(range.FirstJobId, range.LastJobId),
                        $"{config.CellA}×{config.CellB}×{config.CellC}",
                        config.PositionCount,
                        $"{config.TotalChargeBefore.ToString("R", CultureInfo.InvariantCulture)} → {config.TotalChargeAfter.ToString("R", CultureInfo.InvariantCulture)}",
                        config.IsChargeNeutral ? "Neutral" : "Not neutral",
                        dopings));
                }
            }

            return rows;
        }
    }

    public IReadOnlyList<JobTemplatePreviewOptimizerRow> OptimizerRows
    {
        get
        {
            if (preview is null)
            {
                return [];
            }

            var rows = new List<JobTemplatePreviewOptimizerRow>();
            foreach (var collection in preview.Build.Collections)
            {
                foreach (var optimizer in collection.Optimizers)
                {
                    rows.Add(new JobTemplatePreviewOptimizerRow(
                        collection.Name,
                        optimizer.SiteId,
                        optimizer.ParticleId,
                        optimizer.TargetCount,
                        optimizer.RemovedStartOptions?.ToString(CultureInfo.InvariantCulture) ?? "—"));
                }
            }

            return rows;
        }
    }

    public string StatusText
    {
        get => statusText;
        internal set => SetProperty(ref statusText, value);
    }

    public bool IsCompiling
    {
        get => isCompiling;
        internal set
        {
            if (SetProperty(ref isCompiling, value))
            {
                OnPropertyChanged(nameof(CanCompile));
            }
        }
    }

    public bool IsPreviewing
    {
        get => isPreviewing;
        internal set => SetProperty(ref isPreviewing, value);
    }

    public bool IsStale
    {
        get => isStale;
        private set
        {
            if (SetProperty(ref isStale, value))
            {
                OnPropertyChanged(nameof(CompileLabel));
            }
        }
    }

    public bool CanCompile => !IsCompiling;
    public string CompileLabel => IsStale ? "Recompile" : "Compile to preview";
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound preview property.")]
    public string ModelOnlyMarginNote =>
        "Preview compiles the model only; it does not validate unrelated parameterization, job, or build templates.";
    public string ModelOnlySnapshotNote => ModelOnlyMarginNote;
    public bool BuildTemplateAvailable => buildShortcut.IsAvailable;
    public bool BuildThisTemplateEnabled => CanBuildTemplate;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound preview property.")]
    public string BuildThisTemplateExplanation =>
        "Package building arrives with build templates and the build panel in spec 26C.";
    public IAsyncRelayCommand BuildTemplateCommand { get; }
    public bool CanBuildTemplate => buildShortcut.IsAvailable && preview is not null;
    public string CompileDiagnosticsText => Diagnostics.IsDefaultOrEmpty
        ? string.Empty
        : string.Join(" | ", Diagnostics.Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
    public bool HasCompileDiagnostics => Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    public bool HasPreviewFailed => preview is null && Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    public void SetStale(string message)
    {
        IsStale = true;
        Preview = null;
        StatusText = message;
    }

    public void SetCompiled(LatticePreviewCompilation compilation)
    {
        IsStale = false;
        if (compilation.IsSuccess)
        {
            StatusText = "Compiled.";
            return;
        }

        StatusText = compilation.Diagnostics.FirstOrDefault()?.Message ?? "Compile failed.";
        Diagnostics = compilation.Diagnostics;
        Preview = null;
    }

    public void SetCompiling(bool value, bool cancel)
    {
        IsCompiling = value;
        if (cancel)
        {
            StatusText = "Cancelled.";
        }
    }

    public void ApplyPreview(JobTemplatePreview? value, ImmutableArray<Diagnostic> previewDiagnostics)
    {
        Diagnostics = previewDiagnostics;
        Preview = value;
        IsPreviewing = false;
        if (value is null)
        {
            StatusText = "Preview failed.";
        }
        else
        {
            StatusText = previewDiagnostics.Any(static d => d.Severity == DiagnosticSeverity.Warning)
                ? "Preview ready with warnings."
                : "Preview ready.";
        }
    }

    public void Clear()
    {
        Preview = null;
        Diagnostics = [];
        StatusText = "Not compiled — compile to preview.";
        IsStale = false;
    }

    public void SetPreviewKey(string key) => templateFingerprint = key;

    public async Task BuildTemplateAsync()
    {
        if (!CanBuildTemplate)
        {
            return;
        }

        await Task.CompletedTask;
    }

    public void Dispose()
    {
        scheduler.Dispose();
    }

    private static string FormRange(int first, int last) =>
        first <= 0 || last <= 0 ? "—" : $"{first}–{last}";
}
