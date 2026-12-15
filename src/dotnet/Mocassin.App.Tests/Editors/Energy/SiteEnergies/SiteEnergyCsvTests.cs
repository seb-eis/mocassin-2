// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Platform;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Units;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the full-snapshot site-energy CSV format, positional metadata, quote/invariant parsing, the void rule,
/// and the all-or-nothing failures.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyCsvTests
{
    [Fact]
    public async Task CeriaRoundTripsWithTheExactHeader()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var text = SiteEnergyCsv.Format(entry.Project, template);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("siteId,siteName,Ce4+,O2-,Vacancy", lines[0]);
        Assert.Contains(lines, line => line.StartsWith("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f06,O,,-0.5,0", StringComparison.Ordinal));

        var parsed = SiteEnergyCsv.Parse(text, entry.Project);
        Assert.True(parsed.IsSuccess);
        var oxygenSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        Assert.Contains(parsed.Cells, cell =>
            cell.SiteId == oxygenSite.Id && cell.ParticleId == oxygen && Math.Abs(cell.Value + 0.5) < 1e-12);
    }

    [Fact]
    public async Task PositionalMetadataAllowsParticlesNamedSiteIdAndSiteName()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var project = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Particles =
                [
                    .. entry.Project.Model.Particles.Select(particle => particle.Name == "Ce4+"
                        ? particle with { Name = "siteId" }
                        : particle.Name == "Vacancy"
                            ? particle with { Name = "siteName" }
                            : particle),
                ],
            },
        };

        var template = Assert.Single(project.Parameterizations);
        var text = SiteEnergyCsv.Format(project, template);
        Assert.StartsWith("siteId,siteName,", text, StringComparison.Ordinal);
        Assert.Contains("siteId,siteName", text, StringComparison.Ordinal);

        var parsed = SiteEnergyCsv.Parse(text, project);
        Assert.True(parsed.IsSuccess, parsed.Error);
    }

    [Fact]
    public async Task VoidSetIsNeverAColumnButTheSiteAndCustomMembersRemain()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var oxygenSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var set = entry.Project.Model.ParticleSets.First(candidate => candidate.Id == oxygenSite.ParticleSetId);
        var project = entry.Project with
        {
            Model = entry.Project.Model with
            {
                ParticleSets =
                [
                    .. entry.Project.Model.ParticleSets.Where(candidate => candidate.Id != set.Id),
                    set with { ParticleIds = [.. set.ParticleIds, ParticleId.Void] },
                ],
            },
        };

        var template = Assert.Single(project.Parameterizations);
        var text = SiteEnergyCsv.Format(project, template);
        Assert.DoesNotContain("∅", text, StringComparison.Ordinal);
        Assert.Contains("O2-", text.Split('\n')[0], StringComparison.Ordinal);
        Assert.Contains("O transition", text, StringComparison.Ordinal);
        var parsed = SiteEnergyCsv.Parse(text, project);
        Assert.True(parsed.IsSuccess, parsed.Error);
    }

    [Fact]
    public async Task ImportReplacesOnlySelectedTemplateSiteEnergies()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var template = Assert.Single(entry.Project.Parameterizations);
        var other = new ParameterizationTemplate(
            ParameterizationId.New(),
            "Other parameters",
            template.ModelSignature,
            DateTimeOffset.UnixEpoch,
            siteEnergies:
            [
                new SiteEnergyValue(oSite.Id, oxygen, new EnergyEv(0.7)),
            ]);
        var project = entry.Project with { Parameterizations = [template, other] };
        var session = ProjectSession.CreateStandalone(project, entry.Path);
        var csvTemplate = Assert.Single(project.Parameterizations, item => item.Id == template.Id);
        var csv = SiteEnergyCsv.Format(project, csvTemplate);
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        var header = lines[0].Split(',');
        var oxygenColumn = Array.IndexOf(header, "O2-");
        var oxygenRow = lines.FindIndex(line => line.Contains(",O,", StringComparison.Ordinal));
        var fields = lines[oxygenRow].Split(',');
        fields[oxygenColumn] = "0.3";
        lines[oxygenRow] = string.Join(',', fields);
        var storage = new FakeStorageService
        {
            OpenPath = "in.csv",
            Files = { ["in.csv"] = string.Join('\n', lines) },
        };
        using var editor = new EnergySiteEnergiesEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            new RecordingClipboardService(),
            storage);
        editor.SelectedTemplate = csvTemplate;

        await editor.Matrix.ImportCommand.ExecuteAsync(null);
        Assert.NotNull(editor.Matrix.PendingImport);
        editor.Matrix.ApplyImportCommand.Execute(null);

        var updatedProject = session.Project;
        var updated = Assert.Single(updatedProject.Parameterizations, item => item.Id == template.Id);
        var untouched = Assert.Single(updatedProject.Parameterizations, item => item.Id == other.Id);
        Assert.Equal(0.3, SiteEnergyTable.Value(updated, oSite.Id, oxygen), 10);
        Assert.Equal(template.StablePairSets.ToArray(), updated.StablePairSets.ToArray());
        Assert.Equal(template.GroupSets.ToArray(), updated.GroupSets.ToArray());
        Assert.Equal(other.SiteEnergies.ToArray(), untouched.SiteEnergies.ToArray());
        Assert.Equal(template.Id, editor.SelectedTemplate!.Id);
    }

    [Fact]
    public async Task MissingOrDuplicateSitesColumnsAndRowsFail()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var text = SiteEnergyCsv.Format(entry.Project, template);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

        var missingColumn = string.Join('\n', [string.Join(',', lines[0].Split(',').Take(4)), .. lines.Skip(1)]);
        Assert.False(SiteEnergyCsv.Parse(missingColumn, entry.Project).IsSuccess);

        var missingSite = string.Join('\n', lines.Take(lines.Count - 1));
        Assert.False(SiteEnergyCsv.Parse(missingSite, entry.Project).IsSuccess);

        var duplicateSite = string.Join('\n', [.. lines, lines[^1]]);
        Assert.False(SiteEnergyCsv.Parse(duplicateSite, entry.Project).IsSuccess);

        var unknownSite = lines[1].Remove(0, 36).Insert(0, Guid.NewGuid().ToString("D"));
        Assert.False(SiteEnergyCsv.Parse(string.Join('\n', [lines[0], unknownSite, .. lines.Skip(2)]), entry.Project).IsSuccess);
    }

    [Fact]
    public async Task QuotedNamesAndInvariantCultureRoundTrip()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var project = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Structure = entry.Project.Model.Structure with
                {
                    Sites =
                    [
                        .. entry.Project.Model.Structure.Sites.Select(site => site.Name == "O"
                            ? site with { Name = "O, \"quoted\"" }
                            : site),
                    ],
                },
            },
        };
        var template = Assert.Single(project.Parameterizations);
        var text = SiteEnergyCsv.Format(project, template);
        Assert.Contains("\"O, \"\"quoted\"\"\"", text, StringComparison.Ordinal);

        var previous = CultureInfo.CurrentCulture;
        try
        {
            foreach (var culture in new[] { "de-DE", "en-US" })
            {
                CultureInfo.CurrentCulture = new CultureInfo(culture);
                var parsed = SiteEnergyCsv.Parse(text, project);
                Assert.True(parsed.IsSuccess, $"{culture}: {parsed.Error}");
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task NonNumericRangeAndForbiddenCellsFailAllOrNothing()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var text = SiteEnergyCsv.Format(entry.Project, template);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        var oxygenLine = lines.FindIndex(line => line.Contains(",O,", StringComparison.Ordinal));
        var fields = lines[oxygenLine].Split(',');

        fields[3] = "abc";
        Assert.False(SiteEnergyCsv.Parse(string.Join('\n', [.. lines.Take(oxygenLine), string.Join(',', fields), .. lines.Skip(oxygenLine + 1)]), entry.Project).IsSuccess);

        fields[3] = "101";
        Assert.False(SiteEnergyCsv.Parse(string.Join('\n', [.. lines.Take(oxygenLine), string.Join(',', fields), .. lines.Skip(oxygenLine + 1)]), entry.Project).IsSuccess);

        fields[3] = "1.0";
        // The Ce row's O2- column is not occupiable; write a value there instead.
        var ceLine = lines.FindIndex(line => line.Contains(",Ce,", StringComparison.Ordinal));
        var ceFields = lines[ceLine].Split(',');
        ceFields[3] = "1.0";
        Assert.False(SiteEnergyCsv.Parse(string.Join('\n', [.. lines.Take(ceLine), string.Join(',', ceFields), .. lines.Skip(ceLine + 1)]), entry.Project).IsSuccess);
    }

    [Fact]
    public async Task ImportPreviewCanBeCancelledAndExportWritesTheSnapshot()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var storage = new FakeStorageService
        {
            OpenPath = "in.csv",
            SavePath = "out.csv",
            Files = { ["in.csv"] = SiteEnergyCsv.Format(entry.Project, Assert.Single(entry.Project.Parameterizations)) },
        };
        using var editor = new EnergySiteEnergiesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new RecordingClipboardService(),
            storage);

        await editor.Matrix.ImportCommand.ExecuteAsync(null);
        Assert.NotNull(editor.Matrix.PendingImport);
        editor.Matrix.CancelImportCommand.Execute(null);
        Assert.Null(editor.Matrix.PendingImport);

        await editor.Matrix.ExportCommand.ExecuteAsync(null);
        Assert.NotNull(storage.LastWritten);
        Assert.StartsWith("siteId,siteName,", storage.LastWritten!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidUtf8IsRejectedByTheStorageBoundary()
    {
        using var workspace = new TempWorkspace();
        var path = Path.Combine(workspace.Path, "bad.csv");
        await File.WriteAllBytesAsync(path, [0xC3, 0x28]);
        var storage = new AvaloniaStorageService(
            new SettingsService(new InMemorySettingsStore(), AppSettingsLoadResult.Missing()));

        await Assert.ThrowsAsync<DecoderFallbackException>(() => storage.ReadTextAsync(path));
    }

    [Fact]
    public async Task EditorImportSurfacesAnInvalidUtf8Error()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var storage = new FakeStorageService
        {
            OpenPath = "bad.csv",
            ReadException = new DecoderFallbackException("invalid bytes"),
        };
        using var editor = new EnergySiteEnergiesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new RecordingClipboardService(),
            storage);

        await editor.Matrix.ImportCommand.ExecuteAsync(null);

        Assert.Null(editor.Matrix.PendingImport);
        Assert.Contains("UTF-8", editor.Matrix.ImportError, StringComparison.Ordinal);
    }
}
