// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs.Preview;
using ProjectModel = Mocassin.Core.Project.Project;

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
    public bool IsNavigable => Diagnostic.Path is not null;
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
    string SiteText,
    string ParticleText,
    int TargetCount,
    string RemovedStarts,
    string DualDof);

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
    private readonly Action<ModelPath>? navigate;
    private JobTemplatePreview? preview;
    private ImmutableArray<Diagnostic> diagnostics = [];
    private string statusText = "Not compiled — compile to preview.";
    private bool isCompiling;
    private bool isPreviewing;
    private bool isStale;
    private string previewKey = string.Empty;
    private JobTemplateId? selectedTemplateId;
    private ProjectModel? contextProject;
    private CancellationTokenSource? previewCts;
    private long previewVersion;
    private bool disposed;

    public JobTemplateExpansionPreviewViewModel(
        IJobTemplatePreviewSource source,
        IProjectModelHasher modelHasher,
        IUiDispatcher dispatcher,
        TimeProvider timeProvider,
        IBuildTemplateShortcut buildShortcut,
        Action<ModelPath>? navigate = null)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.buildShortcut = buildShortcut ?? throw new ArgumentNullException(nameof(buildShortcut));
        this.navigate = navigate;
        scheduler = new PreviewScheduler(timeProvider, dispatcher);
        BuildTemplateCommand = new AsyncRelayCommand(BuildTemplateAsync, () => CanBuildTemplate);
        ActivateDiagnosticCommand = new RelayCommand<JobTemplateDiagnosticRow>(
            row =>
            {
                if (row is not null)
                {
                    ActivateDiagnostic(row);
                }
            },
            row => row is { IsNavigable: true });
    }

    public event EventHandler? PreviewApplied;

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
                OnPropertyChanged(nameof(CompactSeedFingerprint));
                OnPropertyChanged(nameof(EstimatedPackageBytesText));
                OnPropertyChanged(nameof(EstimatedPackageSizeText));
                OnPropertyChanged(nameof(ConfigRows));
                OnPropertyChanged(nameof(OptimizerRows));
                OnPropertyChanged(nameof(DualDofSummary));
                BuildTemplateCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool HasPreview => preview is not null;
    public string TotalJobsText => preview?.Build.TotalJobs.ToString(CultureInfo.InvariantCulture) ?? "—";
    public string JobIdRangeText => preview is null ? "—" : FormRange(preview.Build.FirstJobId, preview.Build.LastJobId);
    public string SeedFingerprint => preview?.Build.SeedFingerprint ?? string.Empty;
    public string CompactSeedFingerprint => SeedFingerprint.Length > 12 ? SeedFingerprint[..12] : SeedFingerprint;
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
            OnPropertyChanged(nameof(CompileDiagnosticsText));
            OnPropertyChanged(nameof(HasCompileDiagnostics));
            OnPropertyChanged(nameof(HasPreviewFailed));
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
                        config.Dopings.Select(doping => $"{DopingDisplay(doping.DopingId)}: req {doping.RequestedFraction:R}, applied {doping.AppliedPrimary}/{doping.AppliedDependent}"));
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
                var dualDof = collection.UseDualDofCorrection ? "Dual-DOF correction active" : "Dual-DOF correction cleared";
                foreach (var optimizer in collection.Optimizers)
                {
                    rows.Add(new JobTemplatePreviewOptimizerRow(
                        collection.Name,
                        SiteDisplay(optimizer.SiteId),
                        ParticleDisplay(optimizer.ParticleId),
                        optimizer.TargetCount,
                        optimizer.RemovedStartOptions?.ToString(CultureInfo.InvariantCulture) ?? "—",
                        dualDof));
                }
            }

            return rows;
        }
    }

    public IReadOnlyList<string> DualDofSummary
    {
        get
        {
            if (preview is null)
            {
                return [];
            }

            return
            [
                .. preview.Build.Collections.Select(static collection =>
                    $"{collection.Name}: {(collection.UseDualDofCorrection ? "Dual-DOF active" : "Dual-DOF cleared")}"),
            ];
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
    public string BuildThisTemplateExplanation => buildShortcut.IsAvailable
        ? "Package building is provided by the registered build-template shortcut (spec 26C)."
        : "Package building arrives with build templates and the build panel in spec 26C.";
    public IAsyncRelayCommand BuildTemplateCommand { get; }
    public IRelayCommand<JobTemplateDiagnosticRow> ActivateDiagnosticCommand { get; }
    public bool CanBuildTemplate => buildShortcut.IsAvailable && preview is not null && selectedTemplateId is not null;
    public string CompileDiagnosticsText => Diagnostics.IsDefaultOrEmpty
        ? string.Empty
        : string.Join(" | ", Diagnostics.Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
    public bool HasCompileDiagnostics => Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    public bool HasPreviewFailed => preview is null && Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    public void SetSelectedTemplate(JobTemplateId? templateId)
    {
        if (selectedTemplateId == templateId)
        {
            return;
        }

        selectedTemplateId = templateId;
        OnPropertyChanged(nameof(CanBuildTemplate));
        OnPropertyChanged(nameof(BuildThisTemplateEnabled));
        BuildTemplateCommand.NotifyCanExecuteChanged();
    }

    public void SetContextProject(ProjectModel project, string key)
    {
        contextProject = project;
        SetPreviewKey(key);
        OnPropertyChanged(nameof(ConfigRows));
        OnPropertyChanged(nameof(OptimizerRows));
        OnPropertyChanged(nameof(DualDofSummary));
    }

    public void SetStale(string message)
    {
        CancelPreview();
        IsStale = true;
        Diagnostics = [];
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
        CancelPreview();
        Preview = null;
        Diagnostics = [];
        StatusText = "Not compiled — compile to preview.";
        IsStale = false;
    }

    public void SetPreviewKey(string key) => previewKey = key;

    public void SchedulePreview(
        ProjectModel snapshot,
        LatticePreviewCompilation compilation,
        JobTemplate template,
        string key)
    {
        if (disposed)
        {
            return;
        }

        contextProject = snapshot;
        SetPreviewKey(key);
        var token = BeginPreview();
        var version = Interlocked.Read(ref previewVersion);
        IsPreviewing = true;
        scheduler.Schedule(
            () => ComputePreview(snapshot, compilation, template, token),
            result =>
            {
                if (disposed
                    || version != Interlocked.Read(ref previewVersion)
                    || !string.Equals(key, previewKey, StringComparison.Ordinal))
                {
                    return;
                }

                if (result.Cancelled)
                {
                    IsPreviewing = false;
                    return;
                }

                ApplyPreview(result.Preview, result.Diagnostics);
                PreviewApplied?.Invoke(this, EventArgs.Empty);
            });
    }

    public async Task RefreshPreviewAsync(
        ProjectModel snapshot,
        LatticePreviewCompilation compilation,
        JobTemplate template,
        string key)
    {
        if (disposed)
        {
            return;
        }

        contextProject = snapshot;
        SetPreviewKey(key);
        var token = BeginPreview();
        var version = Interlocked.Read(ref previewVersion);
        IsPreviewing = true;
        try
        {
            var result = await Task.Run(
                () => ComputePreview(snapshot, compilation, template, token),
                token);
            if (disposed
                || version != Interlocked.Read(ref previewVersion)
                || !string.Equals(key, previewKey, StringComparison.Ordinal))
            {
                return;
            }

            if (result.Cancelled)
            {
                return;
            }

            ApplyPreview(result.Preview, result.Diagnostics);
            PreviewApplied?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            if (version == Interlocked.Read(ref previewVersion))
            {
                IsPreviewing = false;
            }
        }
    }

    public async Task BuildTemplateAsync()
    {
        if (!CanBuildTemplate || selectedTemplateId is not { } templateId)
        {
            return;
        }

        await buildShortcut.RequestAsync(templateId);
    }

    public bool ActivateDiagnostic(JobTemplateDiagnosticRow row)
    {
        if (row?.Diagnostic.Path is not { } path || navigate is null)
        {
            return false;
        }

        navigate(path);
        return true;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        CancelPreview();
        scheduler.Dispose();
    }

    private CancellationToken BeginPreview()
    {
        scheduler.CancelPending();
        previewCts?.Cancel();
        previewCts?.Dispose();
        previewCts = new CancellationTokenSource();
        Interlocked.Increment(ref previewVersion);
        return previewCts.Token;
    }

    private void CancelPreview()
    {
        Interlocked.Increment(ref previewVersion);
        previewCts?.Cancel();
        previewCts?.Dispose();
        previewCts = null;
        scheduler.CancelPending();
        IsPreviewing = false;
    }

    private PreviewComputation ComputePreview(
        ProjectModel snapshot,
        LatticePreviewCompilation compilation,
        JobTemplate template,
        CancellationToken token)
    {
        try
        {
            var value = source.TryCreatePreview(snapshot, compilation, template, token, out var values);
            return new PreviewComputation(value, values, false);
        }
        catch (OperationCanceledException)
        {
            return new PreviewComputation(null, [], true);
        }
    }

    private string DopingDisplay(string dopingId)
    {
        var dopings = contextProject?.Model.Dopings;
        if (dopings is { IsDefault: false })
        {
            foreach (var doping in dopings)
            {
                if (doping is not null && string.Equals(doping.Id.Value.ToString("D"), dopingId, StringComparison.Ordinal))
                {
                    return $"{doping.Name} (priority {doping.Priority.ToString(CultureInfo.InvariantCulture)})";
                }
            }
        }

        return dopingId;
    }

    private string SiteDisplay(string siteId)
    {
        var sites = contextProject?.Structure.Sites;
        if (sites is { IsDefault: false })
        {
            foreach (var site in sites)
            {
                if (site is not null && string.Equals(site.Id.Value.ToString("D"), siteId, StringComparison.Ordinal))
                {
                    return $"{site.Name} ({siteId})";
                }
            }
        }

        return siteId;
    }

    private string ParticleDisplay(string particleId)
    {
        var particles = contextProject?.Model.Particles;
        if (particles is { IsDefault: false })
        {
            foreach (var particle in particles)
            {
                if (particle is not null && string.Equals(particle.Id.Value.ToString("D"), particleId, StringComparison.Ordinal))
                {
                    return $"{particle.Name} ({particleId})";
                }
            }
        }

        return particleId;
    }

    private static string FormRange(int first, int last) =>
        first <= 0 || last <= 0 ? "—" : $"{first}–{last}";

    private sealed record PreviewComputation(
        JobTemplatePreview? Preview,
        ImmutableArray<Diagnostic> Diagnostics,
        bool Cancelled);
}
