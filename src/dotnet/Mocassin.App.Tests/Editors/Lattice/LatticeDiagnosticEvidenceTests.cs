// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Ids;

namespace Mocassin.App.Tests.Editors.Lattice;

/// <summary>
/// Proves the loaded-invalid diagnostic evidence for the exchange editor: the inline field, the editor summary and
/// Problems source, the ModelPath property, and Apply disabling. These tests deliberately construct the invalid
/// snapshot because the editor pre-check refuses an invalid commit.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class LatticeDiagnosticEvidenceTests
{
    [Fact]
    public async Task DuplicateNameShowsLat011InlineInProblemsAndDisablesApply()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        var oxygen = LatticeTestSupport.OxygenExchange(entry.Project);
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithExchange(entry.Project, ce with { Name = oxygen.Name }),
            entry.Path);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.Contains("LAT011", detail.NameError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Code == "LAT011" && diagnostic.Path?.Property == "name");
    }

    [Fact]
    public async Task EmptyNameShowsLat011InlineInProblemsAndDisablesApply()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithExchange(entry.Project, ce with { Name = "   " }),
            entry.Path);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.Contains("LAT011", detail.NameError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Code == "LAT011" && diagnostic.Path?.Property == "name");
    }

    [Fact]
    public async Task EditingToWhitespaceShowsLat011LocallyAndDisablesApply()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        detail.Name = "   ";

        Assert.Contains("LAT011", detail.NameError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.DoesNotContain(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Code == "LAT011");
    }

    [Fact]
    public async Task UnknownSiteAndParticleShowLat001InlineInProblems()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        var unknownSite = CellSiteId.New();
        var unknownSource = ParticleId.New();
        var unknownTarget = ParticleId.New();
        var invalid = ce with
        {
            SiteId = unknownSite,
            SourceParticleId = unknownSource,
            TargetParticleId = unknownTarget,
        };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithExchange(entry.Project, invalid),
            entry.Path);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.Contains("LAT001", detail.SiteError!, StringComparison.Ordinal);
        Assert.Contains("LAT001", detail.SourceError!, StringComparison.Ordinal);
        Assert.Contains("LAT001", detail.TargetError!, StringComparison.Ordinal);
        Assert.Equal(unknownSite, detail.RawSiteId);
        Assert.Equal(unknownSource, detail.RawSourceParticleId);
        Assert.Equal(unknownTarget, detail.RawTargetParticleId);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        var diagnostics = LatticeTestSupport.ExchangeDiagnostics(session, ce.Id.Value);
        Assert.Equal(3, diagnostics.Count(diagnostic => diagnostic.Code == "LAT001"));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Path?.Property == "siteId");
        Assert.Contains(diagnostics, diagnostic => diagnostic.Path?.Property == "sourceParticleId");
        Assert.Contains(diagnostics, diagnostic => diagnostic.Path?.Property == "targetParticleId");
    }

    [Fact]
    public async Task UnstableSiteShowsLat002InlineInProblems()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        var unstable = LatticeTestSupport.Site(entry.Project, "O transition");
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithExchange(entry.Project, ce with { SiteId = unstable.Id }),
            entry.Path);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.Contains("LAT002", detail.SiteError!, StringComparison.Ordinal);
        Assert.False(detail.HasSourceDefaultWarning);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            LatticeTestSupport.ExchangeDiagnostics(session, ce.Id.Value),
            diagnostic => diagnostic.Code == "LAT002" && diagnostic.Path?.Property == "siteId");
    }

    [Fact]
    public async Task SourceOutsideTheSetShowsLat003AndKeepsTheRawValue()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        var oxygen = LatticeTestSupport.Particle(entry.Project, "O2-").Id;
        var invalid = ce with { SourceParticleId = oxygen };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithExchange(entry.Project, invalid),
            entry.Path);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.Contains("LAT003", detail.SourceError!, StringComparison.Ordinal);
        Assert.Equal(oxygen, detail.RawSourceParticleId);
        Assert.Null(detail.SourcePicker.Selected);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            LatticeTestSupport.ExchangeDiagnostics(session, ce.Id.Value),
            diagnostic => diagnostic.Code == "LAT003" && diagnostic.Path?.Property == "sourceParticleId");
    }

    [Fact]
    public async Task TargetOutsideTheSetShowsLat004AndKeepsTheRawValue()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        var oxygen = LatticeTestSupport.Particle(entry.Project, "O2-").Id;
        var invalid = ce with { TargetParticleId = oxygen };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithExchange(entry.Project, invalid),
            entry.Path);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.Contains("LAT004", detail.TargetError!, StringComparison.Ordinal);
        Assert.Equal(oxygen, detail.RawTargetParticleId);
        Assert.Null(detail.TargetPicker.Selected);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            LatticeTestSupport.ExchangeDiagnostics(session, ce.Id.Value),
            diagnostic => diagnostic.Code == "LAT004" && diagnostic.Path?.Property == "targetParticleId");
    }

    [Fact]
    public async Task LoadedSourceEqualsTargetShowsLat005InlineInProblems()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        var source = ce.SourceParticleId;
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithExchange(entry.Project, ce with { TargetParticleId = source }),
            entry.Path);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.Contains("LAT005", detail.TargetError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            LatticeTestSupport.ExchangeDiagnostics(session, ce.Id.Value),
            diagnostic => diagnostic.Code == "LAT005" && diagnostic.Path?.Property == "targetParticleId");
    }

    [Fact]
    public async Task DiagnosticSummaryCountsEveryLoadedLatDiagnostic()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        var oxygen = LatticeTestSupport.OxygenExchange(entry.Project);
        var invalid = entry.Project with
        {
            Model = entry.Project.Model with
            {
                OccupationExchanges =
                [
                    ce with { Name = oxygen.Name },
                    oxygen with
                    {
                        SiteId = CellSiteId.New(),
                        SourceParticleId = ParticleId.New(),
                        TargetParticleId = ParticleId.New(),
                    },
                ],
            },
        };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(invalid, entry.Path);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());

        Assert.Equal(4, editor.DiagnosticSummary.ErrorCount);
        Assert.Equal(3, editor.DiagnosticSummary.Diagnostics.Count(diagnostic => diagnostic.Code == "LAT001"));
        Assert.Single(editor.DiagnosticSummary.Diagnostics, diagnostic => diagnostic.Code == "LAT011");
    }
}
