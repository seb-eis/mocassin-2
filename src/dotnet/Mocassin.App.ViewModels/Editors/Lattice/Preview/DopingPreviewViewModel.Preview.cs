// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice.Preview;

/// <summary>
/// Compile, preview, failure, and partial-result state for <see cref="DopingPreviewViewModel"/>.
/// </summary>
internal sealed partial class DopingPreviewViewModel
{

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A compile failure is shown in the panel and must not crash the document.")]
    private async Task CompileAsync()
    {
        if (disposed)
        {
            return;
        }

        var snapshot = project;
        var snapshotHash = currentHash;
        CancelInternal();
        compileCts?.Dispose();
        compileCts = new CancellationTokenSource();
        var token = compileCts.Token;
        var version = Interlocked.Increment(ref compileVersion);
        IsCompiling = true;
        IsStale = false;
        StatusText = "Compiling…";
        try
        {
            var result = await Task.Run(() => source.Compile(snapshot, token), token);
            if (version != Interlocked.Read(ref compileVersion) || disposed)
            {
                return;
            }

            if (!string.Equals(snapshotHash, currentHash, StringComparison.Ordinal))
            {
                compiled = null;
                ClearPreview();
                IsStale = true;
                StatusText = "Model changed — compile to preview again.";
                return;
            }

            if (result.IsSuccess)
            {
                compiled = result;
                IsStale = false;
                StatusText = "Compiled.";
                if (TryBuildInputs(out _, out _, out _))
                {
                    await PreviewNowAsync();
                }
                else
                {
                    ValidateInputs();
                }
            }
            else
            {
                compiled = null;
                ClearPreview();
                ApplyDiagnostics(result.Diagnostics);
                StatusText = "Compile failed.";
            }
        }
        catch (OperationCanceledException)
        {
            if (version == Interlocked.Read(ref compileVersion))
            {
                compiled = null;
                ClearPreview();
                StatusText = IsStale ? "Model changed — compile to preview again." : "Cancelled.";
            }
        }
        catch (Exception exception)
        {
            if (version == Interlocked.Read(ref compileVersion))
            {
                compiled = null;
                ClearPreview();
                ApplyDiagnostics([new Diagnostic("PREVIEW", DiagnosticSeverity.Error, exception.Message)]);
                StatusText = "Compile failed.";
            }
        }
        finally
        {
            if (version == Interlocked.Read(ref compileVersion))
            {
                IsCompiling = false;
                NotifyCommands();
            }
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A preview failure is shown in the panel and must not crash the document.")]
    private async Task PreviewNowAsync()
    {
        if (disposed
            || compiled is not { IsSuccess: true } compilation
            || !TryBuildInputs(out var request, out var dopings, out _))
        {
            ValidateInputs();
            return;
        }

        scheduler.CancelPending();
        var version = Interlocked.Increment(ref previewVersion);
        IsPreviewing = true;
        StatusText = "Previewing…";
        try
        {
            var snapshot = project;
            var (result, diagnostics) = await Task.Run(() =>
                CreatePreviewSafely(snapshot, compilation, request, dopings));
            if (version != Interlocked.Read(ref previewVersion) || disposed)
            {
                return;
            }

            await dispatcher.InvokeAsync(() => ApplyPreview(result, diagnostics, dopings));
        }
        catch (Exception exception)
        {
            if (version == Interlocked.Read(ref previewVersion))
            {
                ClearPreview();
                ApplyDiagnostics([new Diagnostic("PREVIEW", DiagnosticSeverity.Error, exception.Message)]);
                StatusText = "Preview failed.";
            }
        }
        finally
        {
            if (version == Interlocked.Read(ref previewVersion))
            {
                IsPreviewing = false;
                NotifyCommands();
            }
        }
    }

    private void SchedulePreview()
    {
        if (disposed
            || compiled is not { IsSuccess: true } compilation
            || !TryBuildInputs(out var request, out var dopings, out _))
        {
            return;
        }

        scheduler.CancelPending();
        var version = Interlocked.Increment(ref previewVersion);
        var snapshot = project;
        scheduler.Schedule(
            () => CreatePreviewSafely(snapshot, compilation, request, dopings),
            result =>
            {
                if (!disposed && version == Interlocked.Read(ref previewVersion))
                {
                    ApplyPreview(result.Preview, result.Diagnostics, dopings);
                }
            });
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A preview-service exception becomes a panel diagnostic, including on the debounce thread.")]
    private (LatticePreview? Preview, ImmutableArray<Diagnostic> Diagnostics) CreatePreviewSafely(
        ProjectModel snapshot,
        LatticePreviewCompilation compilation,
        LatticeRequest request,
        ImmutableArray<DopingValue> dopings)
    {
        try
        {
            return CreatePreview(snapshot, compilation, request, dopings);
        }
        catch (Exception exception)
        {
            return (null, [new Diagnostic("PREVIEW", DiagnosticSeverity.Error, exception.Message)]);
        }
    }

    private (LatticePreview? Preview, ImmutableArray<Diagnostic> Diagnostics) CreatePreview(
        ProjectModel snapshot,
        LatticePreviewCompilation compilation,
        LatticeRequest request,
        ImmutableArray<DopingValue> dopings)
    {
        var result = source.TryCreatePreview(
            snapshot,
            compilation,
            request,
            dopings,
            out var diagnostics);
        return (result, diagnostics.IsDefault ? noDiagnostics : diagnostics);
    }

    private void ApplyPreview(
        LatticePreview? result,
        ImmutableArray<Diagnostic> diagnostics,
        ImmutableArray<DopingValue> dopings)
    {
        ClearPreviewCore();
        ApplyDiagnostics(diagnostics);
        if (result is null)
        {
            StatusText = "Preview failed.";
            OnPropertyChanged(nameof(HasPreview));
            PreviewChanged?.Invoke(this, EventArgs.Empty);
            NotifyCommands();
            return;
        }

        preview = result;
        report = result.Report;
        OnPropertyChanged(nameof(RequestEchoText));
        var requested = dopings
            .Where(static value => value is not null)
            .ToDictionary(static value => value.DopingId, static value => value.Fraction);
        foreach (var application in result.Report.Applications)
        {
            var name = project.Find(application.DopingId)?.Name
                ?? application.DopingId.Value.ToString("D", CultureInfo.InvariantCulture);
            var fraction = requested.TryGetValue(application.DopingId, out var value) ? value : 0.0;
            Applications.Add(new DopingApplicationRowViewModel(
                name,
                application.Priority,
                fraction.ToString("R", CultureInfo.InvariantCulture),
                application.AvailablePrimary,
                application.RequestedPrimary,
                application.AppliedPrimary,
                application.AppliedDependent,
                DopingText.EffectiveFractionText(application.EffectiveFraction)));
        }

        foreach (var site in result.RemainingPopulations)
        {
            var siteName = project.Find(site.SiteId)?.Name
                ?? site.SiteId.Value.ToString("D", CultureInfo.InvariantCulture);
            foreach (var particle in site.Particles)
            {
                var particleName = project.Find(particle.ParticleId)?.Name
                    ?? particle.ParticleId.Value.ToString("D", CultureInfo.InvariantCulture);
                RemainingPopulations.Add(new RemainingPopulationRowViewModel(
                    siteName,
                    particleName,
                    particle.Count));
            }
        }

        TotalPositions = result.Report.TotalPositions;
        TotalChargeBefore = result.Report.TotalChargeBefore;
        TotalChargeAfter = result.Report.TotalChargeAfter;
        IsChargeNeutral = result.Report.IsChargeNeutral;
        StatusText = "Compiled.";
        OnPropertyChanged(nameof(HasPreview));
        PreviewChanged?.Invoke(this, EventArgs.Empty);
        NotifyCommands();
    }

    private void ApplyDiagnostics(ImmutableArray<Diagnostic> diagnostics)
    {
        Diagnostics.Clear();
        if (!diagnostics.IsDefault)
        {
            foreach (var diagnostic in diagnostics)
            {
                Diagnostics.Add(DiagnosticRowViewModel.From(diagnostic));
            }
        }

        OnPropertyChanged(nameof(HasDiagnostics));
    }

    private void ClearPreview()
    {
        ClearPreviewCore();
        OnPropertyChanged(nameof(HasPreview));
        PreviewChanged?.Invoke(this, EventArgs.Empty);
        NotifyCommands();
    }

    private void ClearPreviewCore()
    {
        preview = null;
        report = null;
        OnPropertyChanged(nameof(RequestEchoText));
        Applications.Clear();
        RemainingPopulations.Clear();
        Diagnostics.Clear();
        TotalPositions = 0;
        TotalChargeBefore = 0;
        TotalChargeAfter = 0;
        IsChargeNeutral = false;
        OnPropertyChanged(nameof(HasPreview));
        OnPropertyChanged(nameof(HasDiagnostics));
    }
}
