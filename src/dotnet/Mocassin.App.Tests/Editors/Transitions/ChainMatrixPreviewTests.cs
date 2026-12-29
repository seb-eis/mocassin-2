// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.ViewModels.Editors.Transitions.Chains;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Matrix;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// Pins the 24B slice-2 chain matrix preview: one matrix per position, both axes taken verbatim from
/// <see cref="TransitionPreview.ParticleOrder"/> (void last), the bound-transition picker, the no-bound
/// explanation and group-role skeleton, and the shared matrix control's table role.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ChainMatrixPreviewTests
{

    [Fact]
    public async Task NameOnlyCommitRefreshesTheCommittedMatrix()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry, new TransitionPreviewService());
        var chain = entry.Project.Chains.Single();
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        Assert.True(detail.HasMatrices);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.Name = "Renamed after matrix";
        var result = detail.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.False(detail.HasUncommittedChanges);
        Assert.True(detail.HasMatrices);
        Assert.Equal(3, detail.Matrices.Count);
        Assert.Contains("3 position matrix(es) for O migration (KMC)", detail.MatrixExplanation, StringComparison.Ordinal);
        Assert.DoesNotContain("unapplied changes", detail.MatrixExplanation, StringComparison.OrdinalIgnoreCase);
        var kinetic = entry.Session.Project.Model.KineticTransitions.Single();
        var preview = new TransitionPreviewService().TryCreatePreview(kinetic, entry.Session.Project, 1, 1, 1, out _);
        Assert.NotNull(preview);
        AssertMatricesMatch(detail, preview!, entry.Session.Project);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task CommittedPatternEditRefreshesTheMatrixFromTheCommittedChain()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "vehicle5.mocprj");
        using var editor = CreateEditor(entry, new TransitionPreviewService());
        var chain = entry.Project.Chains.Single(candidate => candidate.Name == "Vehicle5");
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        Assert.Equal(5, detail.Matrices.Count);

        detail.SelectedPattern = TransitionPattern.Custom;
        Assert.True(detail.CanApply);
        var result = detail.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.False(detail.HasUncommittedChanges);
        Assert.True(detail.HasMatrices);
        Assert.Equal(5, detail.Matrices.Count);
        Assert.Contains("5 position matrix(es) for Vehicle forward (KMC)", detail.MatrixExplanation, StringComparison.Ordinal);
        Assert.DoesNotContain("unapplied changes", detail.MatrixExplanation, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(TransitionPattern.Custom, entry.Session.Project.Find(chain.Id)!.Pattern);
        var kinetic = entry.Session.Project.Model.KineticTransitions.Single(candidate => candidate.Name == "Vehicle forward");
        var preview = new TransitionPreviewService().TryCreatePreview(kinetic, entry.Session.Project, 1, 1, 1, out _);
        Assert.NotNull(preview);
        AssertMatricesMatch(detail, preview!, entry.Session.Project);
    }

    [Fact]
    public async Task CommittedLinkerEditRefreshesTheMatrix()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "vehicle5.mocprj");
        using var editor = CreateEditor(entry, new TransitionPreviewService());
        var chain = entry.Project.Chains.Single(candidate => candidate.Name == "Vehicle5");
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        detail.SelectedPattern = TransitionPattern.Custom;
        Assert.Equal(EditApplyOutcome.Applied, detail.Commit().Outcome);

        detail.Linkers[1].Linker = TransitionLinker.Dynamic;
        var result = detail.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.False(detail.HasUncommittedChanges);
        Assert.True(detail.HasMatrices);
        Assert.Equal(5, detail.Matrices.Count);
        Assert.DoesNotContain("unapplied changes", detail.MatrixExplanation, StringComparison.OrdinalIgnoreCase);
        var kinetic = entry.Session.Project.Model.KineticTransitions.Single(candidate => candidate.Name == "Vehicle forward");
        var preview = new TransitionPreviewService().TryCreatePreview(kinetic, entry.Session.Project, 1, 1, 1, out _);
        Assert.NotNull(preview);
        AssertMatricesMatch(detail, preview!, entry.Session.Project);
    }

    [Fact]
    public async Task InverseRepairRefreshesTheCommittedMatrix()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var chain = entry.Project.Chains.Single();
        var session = ProjectSession.CreateStandalone(
            entry.Project with
            {
                Model = entry.Project.Model with { Chains = [chain with { GeneratesReverse = false }] },
            },
            entry.Path,
            entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(modified, new TransitionPreviewService());
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        Assert.True(detail.HasInverseMismatch);
        Assert.False(detail.HasMatrices);
        var undoDepth = modified.Session.Document.UndoStack.Length;

        detail.RepairInverseCommand.Execute(null);

        Assert.False(detail.HasInverseMismatch);
        Assert.False(detail.HasUncommittedChanges);
        Assert.True(detail.HasMatrices);
        Assert.Equal(3, detail.Matrices.Count);
        Assert.Contains("3 position matrix(es) for O migration (KMC)", detail.MatrixExplanation, StringComparison.Ordinal);
        Assert.DoesNotContain("unapplied changes", detail.MatrixExplanation, StringComparison.OrdinalIgnoreCase);
        var kinetic = modified.Session.Project.Model.KineticTransitions.Single();
        var preview = new TransitionPreviewService().TryCreatePreview(kinetic, modified.Session.Project, 1, 1, 1, out _);
        Assert.NotNull(preview);
        AssertMatricesMatch(detail, preview!, modified.Session.Project);
        Assert.Equal(undoDepth + 1, modified.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task NoBoundCommitKeepsTheCommittedNoBoundExplanation()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var chain = entry.Project.Chains.Single();
        var session = ProjectSession.CreateStandalone(
            entry.Project with
            {
                Model = entry.Project.Model with { KineticTransitions = [] },
            },
            entry.Path,
            entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(modified, new TransitionPreviewService());
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        Assert.False(detail.HasBoundTransitions);
        Assert.False(detail.HasMatrices);

        detail.Name = "Renamed without a bound transition";
        var result = detail.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.False(detail.HasUncommittedChanges);
        Assert.False(detail.HasMatrices);
        Assert.Contains("Bind a KMC or MMC transition", detail.MatrixExplanation, StringComparison.Ordinal);
        Assert.DoesNotContain("unapplied changes", detail.MatrixExplanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CraftedPreviewRendersOneMatrixPerPositionWithExactAxesAndValues()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var chain = entry.Project.Chains.Single();
        var preview = CraftPreview(entry.Project, chain);
        var service = new StubPreviewService(preview);
        using var editor = CreateEditor(entry, service);
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        var names = Names(entry.Project, preview.ParticleOrder);

        Assert.Equal(3, detail.Matrices.Count);
        for (var position = 0; position < detail.Matrices.Count; position++)
        {
            var matrix = detail.Matrices[position];
            Assert.Equal(names, matrix.ColumnLabels.ToArray());
            Assert.Equal("∅", matrix.ColumnLabels[^1]);
            Assert.Equal("Donor \\ Acceptor", matrix.CornerLabel);
            Assert.Equal($"Position {position + 1}", matrix.Title);
            for (var donor = 0; donor < names.Length; donor++)
            {
                Assert.Equal(names[donor], matrix.Rows[donor].Label);
                for (var acceptor = 0; acceptor < names.Length; acceptor++)
                {
                    Assert.Equal(
                        preview.StateChangeMatrices[position][(donor * names.Length) + acceptor]
                            .ToString(CultureInfo.InvariantCulture),
                        matrix.Rows[donor].Cells[acceptor].Text);
                }
            }
        }

        Assert.Equal(1, service.KineticCalls);
        Assert.Equal((1, 1, 1), service.Counts);
    }


    [Fact]
    public async Task RealCeriaPreviewValuesAndLabelsMatchTheSharedService()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var chain = entry.Project.Chains.Single();
        var kinetic = entry.Project.Model.KineticTransitions.Single();
        var service = new TransitionPreviewService();
        var preview = service.TryCreatePreview(kinetic, entry.Project, 1, 1, 1, out var diagnostics);
        Assert.NotNull(preview);
        Assert.Empty(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        using var editor = CreateEditor(entry, service);
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        var names = Names(entry.Project, preview!.ParticleOrder);
        Assert.Equal("∅", names[^1]);
        Assert.Equal(2, preview.StateChangeMatrices[0].Count(static value => value != 0));
        Assert.Equal(2, preview.StateChangeMatrices[2].Count(static value => value != 0));

        Assert.Equal(preview.StateChangeMatrices.Length, detail.Matrices.Count);
        for (var position = 0; position < detail.Matrices.Count; position++)
        {
            var matrix = detail.Matrices[position];
            Assert.Equal(names, matrix.ColumnLabels.ToArray());
            for (var donor = 0; donor < names.Length; donor++)
            {
                Assert.Equal(names[donor], matrix.Rows[donor].Label);
                for (var acceptor = 0; acceptor < names.Length; acceptor++)
                {
                    Assert.Equal(
                        preview.StateChangeMatrices[position][(donor * names.Length) + acceptor]
                            .ToString(CultureInfo.InvariantCulture),
                        matrix.Rows[donor].Cells[acceptor].Text);
                }
            }
        }
    }

    [Fact]
    public async Task NoBoundTransitionShowsTheExplanationAndSkeletonAndNeverComputesMatrices()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var chain = entry.Project.Chains.Single();
        var service = new StubPreviewService(CraftPreview(entry.Project, chain)) { ThrowOnCall = true };
        var session = ProjectSession.CreateStandalone(
            entry.Project with
            {
                Model = entry.Project.Model with { KineticTransitions = [] },
            },
            entry.Path,
            entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(modified, service);
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);

        Assert.False(detail.HasMatrices);
        Assert.Contains("Bind a KMC or MMC transition", detail.MatrixExplanation, StringComparison.Ordinal);
        Assert.Contains(detail.PositionSkeleton, line => line.Contains("O vacancy", StringComparison.Ordinal));
        Assert.Contains(detail.PositionSkeleton, line => line.Contains("start", StringComparison.Ordinal));
        Assert.Contains(detail.PositionSkeleton, line => line.Contains("unstable", StringComparison.Ordinal));
        Assert.Equal(0, service.KineticCalls + service.MetropolisCalls);
    }

    [Fact]
    public async Task MultipleBoundTransitionsOfferAPicker()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var chain = entry.Project.Chains.Single();
        var kinetic = entry.Project.Model.KineticTransitions.Single();
        var second = kinetic with { Id = KineticTransitionId.New(), Name = "Second migration" };
        var session = ProjectSession.CreateStandalone(
            entry.Project with
            {
                Model = entry.Project.Model with { KineticTransitions = [kinetic, second] },
            },
            entry.Path,
            entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        var service = new StubPreviewService(CraftPreview(modified.Project, chain));
        using var editor = CreateEditor(modified, service);
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);

        Assert.Equal(2, detail.BoundTransitions.Count);
        Assert.NotNull(detail.SelectedBoundTransition);
        Assert.Contains(detail.BoundTransitions, transition => transition.Name == "Second migration");

        detail.SelectedBoundTransition = detail.BoundTransitions.Single(
            transition => transition.Name == "Second migration");

        Assert.Equal(2, service.KineticCalls);
    }

    [Fact]
    public async Task MetropolisBoundChainUsesTheMetropolisPreviewAndVoidLastLabels()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "polaron-hop.mocprj");
        using var editor = CreateEditor(entry, new TransitionPreviewService());
        var chain = entry.Project.Chains.Single();
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);

        Assert.True(detail.HasMatrices);
        Assert.Equal(2, detail.Matrices.Count);
        Assert.All(detail.Matrices, matrix => Assert.Equal("∅", matrix.ColumnLabels[^1]));
        Assert.All(detail.Matrices, matrix => Assert.Equal(matrix.ColumnLabels.Length, matrix.Rows.Count));
    }

    [Fact]
    public Task MatrixControlExposesTableRoleNameAndReadOnlyCells() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var matrix = new MatrixViewModel();
                matrix.Set(
                    "Position 1",
                    "Chain position 1 donor/acceptor matrix",
                    "Donor \\ Acceptor",
                    ["A", "∅"],
                    [
                        new MatrixRowViewModel("A", [
                            new MatrixCellViewModel("2", "Position 1: A → A", MatrixCellState.Highlighted, "A to A: 2"),
                            new MatrixCellViewModel("0", null, MatrixCellState.Normal, "A to void: 0"),
                        ]),
                        new MatrixRowViewModel("∅", [
                            new MatrixCellViewModel("0", null, MatrixCellState.Normal, "void to A: 0"),
                            new MatrixCellViewModel("0", null, MatrixCellState.Normal, "void to void: 0"),
                        ]),
                    ],
                    "Read-only preview.");
                var control = new MatrixControl { DataContext = matrix };
                var window = new Window { Width = 600, Height = 400, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var peer = ControlAutomationPeer.CreatePeerForElement(control);
                    Assert.NotNull(peer);
                    Assert.Equal(AutomationControlType.Table, peer!.GetAutomationControlType());
                    Assert.Equal("Chain position 1 donor/acceptor matrix", AutomationProperties.GetName(control));
                    Assert.True(matrix.IsReadOnly);
                    Assert.False(control.Focusable);
                    Assert.Empty(control.GetVisualDescendants().OfType<TextBox>());
                    Assert.Empty(control.GetVisualDescendants().OfType<Button>());

                    var names = control.GetVisualDescendants()
                        .OfType<TextBlock>()
                        .Select(AutomationProperties.GetName)
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .ToArray();
                    Assert.Contains("Donor row A", names);
                    Assert.Contains("Acceptor column A", names);
                    Assert.Contains("Acceptor column ∅", names);
                    Assert.Contains("A to A: 2", names);
                }
                finally
                {
                    window.Close();
                }
            });


    private static void AssertMatricesMatch(
        TransitionChainDetailViewModel detail,
        TransitionPreview preview,
        ProjectModel project)
    {
        var names = Names(project, preview.ParticleOrder);
        Assert.Equal(preview.StateChangeMatrices.Length, detail.Matrices.Count);
        for (var position = 0; position < detail.Matrices.Count; position++)
        {
            var matrix = detail.Matrices[position];
            Assert.Equal(names, matrix.ColumnLabels.ToArray());
            for (var donor = 0; donor < names.Length; donor++)
            {
                Assert.Equal(names[donor], matrix.Rows[donor].Label);
                for (var acceptor = 0; acceptor < names.Length; acceptor++)
                {
                    Assert.Equal(
                        preview.StateChangeMatrices[position][(donor * names.Length) + acceptor]
                            .ToString(CultureInfo.InvariantCulture),
                        matrix.Rows[donor].Cells[acceptor].Text);
                }
            }
        }
    }

    private static TransitionPreview CraftPreview(ProjectModel project, TransitionChain chain)
    {
        var vacancy = project.Model.Particles.Single(particle => particle.Name == "Vacancy").Id;
        var oxygen = project.Model.Particles.Single(particle => particle.Name == "O2-").Id;
        var order = ImmutableArray.Create(vacancy, oxygen, ParticleId.Void);
        var matrices = ImmutableArray.Create(
            ImmutableArray.Create(1, 2, 3, 4, 5, 6, 7, 8, 9),
            ImmutableArray.Create(9, 8, 7, 6, 5, 4, 3, 2, 1),
            ImmutableArray.Create(0, 0, 0, 0, 1, 0, 0, 0, 2));
        return new TransitionPreview(
            TransitionRef.From(project.Model.KineticTransitions[0].Id),
            chain,
            order,
            ImmutableArray<Fractional3>.Empty,
            ImmutableArray<ResolvedPathPosition>.Empty,
            ImmutableArray<ImmutableArray<Fractional3>>.Empty,
            matrices,
            0,
            1,
            1,
            1);
    }

    private static string[] Names(ProjectModel project, ImmutableArray<ParticleId> order) =>
        [.. order.Select(id => id == ParticleId.Void
            ? "∅"
            : project.Model.Particles.First(particle => particle.Id == id).Name)];

    private static TransitionChainEditorViewModel CreateEditor(
        ProjectWorkspaceEntry entry,
        ITransitionPreviewService previewService) =>
        new(entry.Session, new ShellRegionsViewModel(), previewService);

    private sealed class StubPreviewService : ITransitionPreviewService
    {
        private readonly TransitionPreview? preview;

        public StubPreviewService(TransitionPreview? preview)
        {
            this.preview = preview;
        }

        public bool ThrowOnCall { get; init; }

        public int KineticCalls { get; private set; }

        public int MetropolisCalls { get; private set; }

        public (int A, int B, int C) Counts { get; private set; }

        public TransitionPreview? TryCreatePreview(
            KineticTransition transition,
            IProjectQuery project,
            int cellCountA,
            int cellCountB,
            int cellCountC,
            out ImmutableArray<Diagnostic> diagnostics)
        {
            if (ThrowOnCall)
            {
                throw new InvalidOperationException("The chain preview must not compute matrices without a bound transition.");
            }

            KineticCalls++;
            Counts = (cellCountA, cellCountB, cellCountC);
            diagnostics = [];
            return preview;
        }

        public TransitionPreview? TryCreatePreview(
            MetropolisTransition transition,
            IProjectQuery project,
            int cellCountA,
            int cellCountB,
            int cellCountC,
            out ImmutableArray<Diagnostic> diagnostics)
        {
            if (ThrowOnCall)
            {
                throw new InvalidOperationException("The chain preview must not compute matrices without a bound transition.");
            }

            MetropolisCalls++;
            Counts = (cellCountA, cellCountB, cellCountC);
            diagnostics = [];
            return preview;
        }
    }
}
