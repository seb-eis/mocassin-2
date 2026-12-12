// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Packages.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Preview;

/// <summary>
/// One displayed compiler collection.
/// </summary>
internal sealed record TransitionCompileCollectionRowViewModel(string Text);

/// <summary>
/// One displayed compiler rule with decoded node, movement, and charge-transport text.
/// </summary>
internal sealed record TransitionCompileRuleRowViewModel(
    string RuleGeometryId,
    string HeaderText,
    string NodeText,
    string MovementText,
    string ChargeTransportText);

/// <summary>
/// One displayed compiler diagnostic.
/// </summary>
internal sealed record TransitionCompileDiagnosticRowViewModel(string Code, string Message, string? Path);

/// <summary>
/// The KMC/MMC compiler preview panel. The run is explicit, cancellable, off the UI thread, and cached by
/// project reference through <see cref="TransitionCompilePreviewController"/>.
/// </summary>
internal sealed partial class TransitionCompilePreviewPanelViewModel : ObservableObject, IDisposable
{
    private readonly TransitionCompilePreviewController controller;
    private Project? project;
    private TransitionRef? transition;
    private CancellationTokenSource? cancellation;
    private bool isRunning;
    private bool isStale;
    private bool hasPreview;
    private string statusText = "Run the compiler preview for this project snapshot.";
    private string? modelSignatureText;
    private string? cmp009Text;
    private string? noSimulationText;
    private string? noCollectionText;
    private string? projectCounterText;

    /// <summary>
    /// Initializes the panel.
    /// </summary>
    /// <param name="controller">The per-document preview cache controller.</param>
    public TransitionCompilePreviewPanelViewModel(TransitionCompilePreviewController controller)
    {
        this.controller = controller ?? throw new ArgumentNullException(nameof(controller));
        RunCommand = new AsyncRelayCommand(RunAsync, () => CanRun);
        CancelCommand = new RelayCommand(Cancel, () => IsRunning);
    }

    /// <summary>Gets the run command.</summary>
    public IAsyncRelayCommand RunCommand { get; }

    /// <summary>Gets the cancel command.</summary>
    public IRelayCommand CancelCommand { get; }

    /// <summary>Gets the displayed collections.</summary>
    public ObservableCollection<TransitionCompileCollectionRowViewModel> Collections { get; } = [];

    /// <summary>Gets the displayed rules.</summary>
    public ObservableCollection<TransitionCompileRuleRowViewModel> Rules { get; } = [];

    /// <summary>Gets the displayed diagnostics.</summary>
    public ObservableCollection<TransitionCompileDiagnosticRowViewModel> Diagnostics { get; } = [];

    /// <summary>Gets or sets a value indicating whether a compiler run is active.</summary>
    public bool IsRunning
    {
        get => isRunning;
        private set
        {
            if (SetProperty(ref isRunning, value))
            {
                OnPropertyChanged(nameof(CanRun));
                RunCommand.NotifyCanExecuteChanged();
                CancelCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether the project changed after the last preview.</summary>
    public bool IsStale
    {
        get => isStale;
        private set
        {
            if (SetProperty(ref isStale, value))
            {
                OnPropertyChanged(nameof(HasStaleMessage));
            }
        }
    }

    /// <summary>Gets a value indicating whether the stale message is visible.</summary>
    public bool HasStaleMessage => IsStale;

    /// <summary>Gets a value indicating whether the run command can start.</summary>
    public bool CanRun => project is not null && transition is not null && !IsRunning;

    /// <summary>Gets or sets the status text.</summary>
    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    /// <summary>Gets the model-signature text.</summary>
    public string? ModelSignatureText
    {
        get => modelSignatureText;
        private set
        {
            if (SetProperty(ref modelSignatureText, value))
            {
                OnPropertyChanged(nameof(HasModelSignature));
            }
        }
    }

    /// <summary>Gets a value indicating whether a signature is present.</summary>
    public bool HasModelSignature => !string.IsNullOrWhiteSpace(ModelSignatureText);

    /// <summary>Gets a value indicating whether a successful preview is displayed.</summary>
    public bool HasPreview
    {
        get => hasPreview;
        private set
        {
            if (SetProperty(ref hasPreview, value))
            {
                OnPropertyChanged(nameof(HasNoSimulationText));
                OnPropertyChanged(nameof(HasCmp009));
                OnPropertyChanged(nameof(HasNoCollectionText));
                OnPropertyChanged(nameof(HasProjectCounterText));
            }
        }
    }

    /// <summary>Gets the CMP009 warning.</summary>
    public string? Cmp009Text
    {
        get => cmp009Text;
        private set
        {
            if (SetProperty(ref cmp009Text, value))
            {
                OnPropertyChanged(nameof(HasCmp009));
            }
        }
    }

    /// <summary>Gets a value indicating whether CMP009 is present.</summary>
    public bool HasCmp009 => !string.IsNullOrWhiteSpace(Cmp009Text);

    /// <summary>Gets the no-simulation explanation.</summary>
    public string? NoSimulationText
    {
        get => noSimulationText;
        private set
        {
            if (SetProperty(ref noSimulationText, value))
            {
                OnPropertyChanged(nameof(HasNoSimulationText));
            }
        }
    }

    /// <summary>Gets a value indicating whether the no-simulation explanation is present.</summary>
    public bool HasNoSimulationText => !string.IsNullOrWhiteSpace(NoSimulationText);

    /// <summary>Gets the no-collection explanation.</summary>
    public string? NoCollectionText
    {
        get => noCollectionText;
        private set
        {
            if (SetProperty(ref noCollectionText, value))
            {
                OnPropertyChanged(nameof(HasNoCollectionText));
            }
        }
    }

    /// <summary>Gets a value indicating whether the no-collection explanation is present.</summary>
    public bool HasNoCollectionText => !string.IsNullOrWhiteSpace(NoCollectionText);

    /// <summary>Gets the project-wide rejection-counter text.</summary>
    public string? ProjectCounterText
    {
        get => projectCounterText;
        private set
        {
            if (SetProperty(ref projectCounterText, value))
            {
                OnPropertyChanged(nameof(HasProjectCounterText));
            }
        }
    }

    /// <summary>Gets a value indicating whether the project-wide counter text is present.</summary>
    public bool HasProjectCounterText => !string.IsNullOrWhiteSpace(ProjectCounterText);

    /// <summary>
    /// Updates the selected project and transition. A changed project reference marks the cache stale and
    /// clears the displayed result; the same reference and transition reuses the cached preview.
    /// </summary>
    /// <param name="projectSnapshot">The current immutable project.</param>
    /// <param name="transitionReference">The selected transition.</param>
    public void Update(Project projectSnapshot, TransitionRef transitionReference)
    {
        ArgumentNullException.ThrowIfNull(projectSnapshot);
        var initial = project is null;
        var changed = !ReferenceEquals(project, projectSnapshot);
        var transitionChanged = transition != transitionReference;
        project = projectSnapshot;
        transition = transitionReference;
        if (changed)
        {
            controller.MarkStale(projectSnapshot);
            var staleFromCache = controller.IsStale;
            ClearResult(initial && !staleFromCache
                ? "Run the compiler preview for this project snapshot."
                : "The project changed; run the compiler preview again.");
            IsStale = !initial || staleFromCache;
        }
        else if (transitionChanged)
        {
            ClearResult("Run the compiler preview for the selected transition.");
        }

        if (controller.TryGet(projectSnapshot, out var cached) && cached is not null)
        {
            Apply(cached);
        }
        else if (initial)
        {
            StatusText = "Run the compiler preview for this project snapshot.";
        }

        OnPropertyChanged(nameof(CanRun));
        RunCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Marks the panel stale without changing the selected project.
    /// </summary>
    public void MarkStale() => IsStale = true;

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The preview panel reports any source/compiler failure without changing the project.")]
    private async Task RunAsync()
    {
        if (project is not { } snapshot || transition is not { } reference)
        {
            return;
        }

        IsRunning = true;
        IsStale = false;
        StatusText = "Running the real compiler preview…";
        ClearDiagnostics();
        cancellation = new CancellationTokenSource();
        try
        {
            var preview = await Task.Run(
                () => controller.Create(snapshot, cancellation.Token),
                cancellation.Token);
            if (!ReferenceEquals(project, snapshot) || transition != reference)
            {
                IsStale = true;
                StatusText = "The project or transition changed while the preview was running; run it again.";
                return;
            }

            Apply(preview);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Preview cancelled.";
        }
        catch (Exception exception)
        {
            ClearResult($"Preview failed: {exception.Message}");
        }
        finally
        {
            cancellation.Dispose();
            cancellation = null;
            IsRunning = false;
        }
    }

    private void Cancel()
    {
        cancellation?.Cancel();
    }

    private void Apply(TransitionRulePreview preview)
    {
        ClearResult(null);
        if (preview.ModelSignature is null)
        {
            HasPreview = false;
            StatusText = "No preview is available; see the diagnostics.";
            AddDiagnostics(preview.Diagnostics);
            ProjectCounterText = null;
            return;
        }

        HasPreview = true;
        IsStale = false;
        ModelSignatureText = $"Model signature: {preview.ModelSignature}";
        var reference = transition!.Value;
        var collections = preview.Collections
            .Where(collection => collection.Transition == reference)
            .ToArray();
        var collectionIndices = collections.Select(static collection => collection.Index).ToHashSet();
        var rules = preview.Rules
            .Where(rule => collectionIndices.Contains(rule.CollectionIndex))
            .ToArray();
        foreach (var collection in collections)
        {
            Collections.Add(new TransitionCompileCollectionRowViewModel(
                $"Collection {collection.Index}: {collection.Kind}, {collection.DirectionCount} direction(s), " +
                $"{collection.RuleCount} rule(s)"));
        }

        foreach (var rule in rules)
        {
            Rules.Add(MapRule(rule));
        }

        AddDiagnostics(preview.Diagnostics);
        ProjectCounterText =
            $"Project-wide rejected combinations — mass: {preview.ProjectRejectedByMass}, " +
            $"charge: {preview.ProjectRejectedByCharge}, invalid state: {preview.ProjectRejectedByInvalidState}.";
        NoSimulationText = project!.Model.Simulations.IsDefaultOrEmpty
            ? "No simulation references any transition; the compiler produced no rules."
            : null;
        Cmp009Text = FindCmp009(preview.Diagnostics, reference);
        NoCollectionText = collections.Length == 0 && !HasNoSimulationText
            ? "The compiler produced no collection for the selected transition."
            : null;
        StatusText = string.Create(
            CultureInfo.InvariantCulture,
            $"{collections.Length} collection(s), {rules.Length} rule(s) for the selected transition.");
    }

    private TransitionCompileRuleRowViewModel MapRule(TransitionRulePreviewRule rule)
    {
        var nodeText = string.Join(
            " | ",
            rule.Nodes.Select(node =>
                $"{ParticleName(node.State0Particle)}/{ParticleName(node.State1Particle)}/{ParticleName(node.State2Particle)}"));
        var movementText = string.Join(
            ", ",
            rule.Movement.Select(point => string.Create(
                CultureInfo.InvariantCulture,
                $"({point.A:0.###}, {point.B:0.###}, {point.C:0.###})")));
        var chargeText = string.Create(
            CultureInfo.InvariantCulture,
            $"({rule.ChargeTransportVector.X:0.###}, {rule.ChargeTransportVector.Y:0.###}, {rule.ChargeTransportVector.Z:0.###}) e·Å");
        return new TransitionCompileRuleRowViewModel(
            rule.RuleGeometryId,
            $"{rule.RuleGeometryId} · collection {rule.CollectionIndex} · direction {rule.DirectionIndex}" +
            (rule.IsInverse ? " · inverse" : string.Empty),
            nodeText,
            $"Movement: {movementText}",
            $"Charge transport: {chargeText}");
    }

    private string ParticleName(ParticleId id)
    {
        if (id == ParticleId.Void)
        {
            return "∅";
        }

        return project?.Model.Particles.IsDefault == false
            ? project.Model.Particles.FirstOrDefault(particle => particle.Id == id)?.Name
                ?? id.Value.ToString("D", CultureInfo.InvariantCulture)
            : id.Value.ToString("D", CultureInfo.InvariantCulture);
    }

    private static string? FindCmp009(
        ImmutableArray<Diagnostic> diagnostics,
        TransitionRef transition)
    {
        var domain = transition.IsKinetic ? "kineticTransition" : "metropolisTransition";
        var diagnostic = diagnostics.FirstOrDefault(candidate =>
            string.Equals(candidate.Code, "CMP009", StringComparison.Ordinal) &&
            candidate.Path is { } path &&
            path.ObjectId == transition.Id &&
            string.Equals(path.Domain, domain, StringComparison.Ordinal));
        return diagnostic is null
            ? null
            : $"{diagnostic.Code}: {diagnostic.Message} (no simulation references this transition).";
    }

    private void AddDiagnostics(ImmutableArray<Diagnostic> diagnostics)
    {
        if (diagnostics.IsDefaultOrEmpty)
        {
            return;
        }

        foreach (var diagnostic in diagnostics)
        {
            Diagnostics.Add(new TransitionCompileDiagnosticRowViewModel(
                diagnostic.Code,
                diagnostic.Message,
                diagnostic.Path?.ToString()));
        }
    }

    private void ClearDiagnostics() => Diagnostics.Clear();

    /// <inheritdoc />
    public void Dispose()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
        cancellation = null;
    }

    private void ClearResult(string? status)
    {
        if (status is not null)
        {
            StatusText = status;
        }

        Collections.Clear();
        Rules.Clear();
        Diagnostics.Clear();
        ModelSignatureText = null;
        Cmp009Text = null;
        NoSimulationText = null;
        NoCollectionText = null;
        ProjectCounterText = null;
        HasPreview = false;
    }
}
