// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// The value filter for pair, group, and frequency editors.
/// </summary>
internal enum ParameterizationValueFilter
{
    /// <summary>All values.</summary>
    All,

    /// <summary>Slots/sets/rules without an explicit entry or with an unset slot.</summary>
    Unset,

    /// <summary>Entries whose value differs from the default.</summary>
    NonZero,
}

/// <summary>
/// One site filter option.
/// </summary>
/// <param name="SiteId">The site id, or null for all sites.</param>
/// <param name="Name">The display name.</param>
internal sealed record SiteFilterOption(CellSiteId? SiteId, string Name);

/// <summary>
/// One distance filter option.
/// </summary>
/// <param name="BucketFm">The bucket, or null for all distances.</param>
/// <param name="Name">The display name.</param>
internal sealed record DistanceFilterOption(int? BucketFm, string Name);

/// <summary>
/// One pair-set catalog row.
/// </summary>
/// <param name="Entry">The catalog entry.</param>
/// <param name="CenterSiteName">The centre site name.</param>
/// <param name="PartnerSiteName">The partner site name.</param>
internal sealed record PairSetRowViewModel(
    ParameterizationPairSetCatalogEntry Entry,
    string CenterSiteName,
    string PartnerSiteName)
{
    /// <summary>Gets the distance in ångström.</summary>
    public string DistanceText => string.Create(
        CultureInfo.InvariantCulture,
        $"{Entry.DistanceBucketFm / 100000.0:0.#####} Å ({Entry.DistanceBucketFm} fm)");

    /// <summary>Gets the chiral label.</summary>
    public string ChiralText => Entry.IsChiral ? "Chiral (shared)" : "Achiral";

    /// <summary>Gets the explicit/required slot text.</summary>
    public string SlotText => string.Create(
        CultureInfo.InvariantCulture,
        $"{Entry.ExplicitCount}/{Entry.RequiredSlotCount}");

    /// <summary>Gets the status text.</summary>
    public string StatusText => Entry.HasUnsetSlots
        ? "Unset"
        : Entry.NonZeroCount > 0 ? "Non-default" : "Explicit default";
}

/// <summary>
/// The stable/unstable pair-energy editor section: grouped set list, filters, particle-permutation matrix,
/// chiral linked editing, bulk operations, and CSV exchange.
/// </summary>
internal sealed partial class PairEnergyEditorViewModel : ObservableObject, IMatrixEditHandler
{
    private readonly ParameterizationTemplateDetailViewModel detail;
    private readonly ParameterizationValueKind kind;
    private readonly List<PairSetRowViewModel> allSets = [];
    private ParameterizationPairSetCatalogEntry? selectedEntry;
    private SiteFilterOption? selectedSiteFilter;
    private DistanceFilterOption? selectedDistanceFilter;
    private ParameterizationValueFilter valueFilter;
    private PairSetRowViewModel? selectedSet;
    private ImmutableArray<ParticleId> rowParticles = [];
    private ImmutableArray<ParticleId> columnParticles = [];
    private Dictionary<(Guid Center, Guid Partner), ParameterizationPairSlot> slotsByKey = [];
    private string? statusMessage;
    private bool isBusy;

    /// <summary>
    /// Initializes the pair editor for one kind.
    /// </summary>
    /// <param name="detail">The owning template detail.</param>
    /// <param name="kind">Stable or unstable pair energies.</param>
    public PairEnergyEditorViewModel(ParameterizationTemplateDetailViewModel detail, ParameterizationValueKind kind)
    {
        this.detail = detail ?? throw new ArgumentNullException(nameof(detail));
        this.kind = kind;
        selectedSiteFilter = new SiteFilterOption(null, "All sites");
        selectedDistanceFilter = new DistanceFilterOption(null, "All distances");
        Matrix = new MatrixViewModel();
        Matrix.EnableEditing(this);
        SetAllZeroCommand = new AsyncRelayCommand(SetAllZeroAsync, () => CanEditCurrent && SelectedSet is not null);
        ClearEntriesCommand = new AsyncRelayCommand(ClearEntriesAsync, () => CanEditCurrent && SelectedSet is not null);
        ClearRowCommand = new RelayCommand(ClearSelectedRow, () => CanEditCurrent && SelectedSet is not null && Matrix.Rows.Count > 0);
        ClearColumnCommand = new RelayCommand(ClearSelectedColumn, () => CanEditCurrent && SelectedSet is not null && Matrix.ColumnCount > 0);
        PasteCommand = new AsyncRelayCommand(PasteAtActiveCellAsync, () => CanEditCurrent && SelectedSet is not null);
        CopyCommand = new AsyncRelayCommand(CopySelectionAsync, () => SelectedSet is not null && Matrix.Rows.Count > 0);
        ImportCsvCommand = new AsyncRelayCommand(ImportCsvAsync, () => CanEditCurrent && SelectedSet is not null);
        ExportCsvCommand = new AsyncRelayCommand(ExportCsvAsync, () => SelectedSet is not null);
    }

    /// <summary>Gets the shared matrix surface.</summary>
    public MatrixViewModel Matrix { get; }

    /// <summary>Gets the filtered pair-set rows.</summary>
    public ObservableCollection<PairSetRowViewModel> Sets { get; } = [];

    /// <summary>Gets the site filter options.</summary>
    public ObservableCollection<SiteFilterOption> SiteFilters { get; } = [];

    /// <summary>Gets the distance filter options.</summary>
    public ObservableCollection<DistanceFilterOption> DistanceFilters { get; } = [];

    /// <summary>Gets the value filter options.</summary>
    public IReadOnlyList<ParameterizationValueFilter> ValueFilters { get; } =
        [ParameterizationValueFilter.All, ParameterizationValueFilter.Unset, ParameterizationValueFilter.NonZero];

    /// <summary>Gets a value indicating whether a compiled current template is available.</summary>
    public bool IsAvailable => detail.IsCurrentTemplate;

    /// <summary>Gets a value indicating whether editing is allowed.</summary>
    public bool CanEditCurrent => detail.Workspace.CanEdit && !detail.Workspace.HasStructuralProjectErrors && detail.IsCurrentTemplate;

    /// <summary>Gets or sets the selected site filter.</summary>
    public SiteFilterOption? SelectedSiteFilter
    {
        get => selectedSiteFilter;
        set
        {
            if (SetProperty(ref selectedSiteFilter, value) && value is not null)
            {
                ApplyFilters();
            }
        }
    }

    /// <summary>Gets or sets the selected distance filter.</summary>
    public DistanceFilterOption? SelectedDistanceFilter
    {
        get => selectedDistanceFilter;
        set
        {
            if (SetProperty(ref selectedDistanceFilter, value) && value is not null)
            {
                ApplyFilters();
            }
        }
    }

    /// <summary>Gets or sets the value filter.</summary>
    public ParameterizationValueFilter ValueFilter
    {
        get => valueFilter;
        set
        {
            if (SetProperty(ref valueFilter, value))
            {
                ApplyFilters();
            }
        }
    }

    /// <summary>Gets or sets the selected pair set.</summary>
    public PairSetRowViewModel? SelectedSet
    {
        get => selectedSet;
        set
        {
            if (SetProperty(ref selectedSet, value))
            {
                selectedEntry = value?.Entry;
                OnPropertyChanged(nameof(SelectedSetHeader));
                OnPropertyChanged(nameof(SelectedChiralPartnerText));
                BuildMatrix();
                NotifyCommands();
            }
        }
    }

    /// <summary>Gets the selected set header text.</summary>
    public string SelectedSetHeader => selectedEntry is null
        ? "Select a pair set to edit particle permutations."
        : string.Create(
            CultureInfo.InvariantCulture,
            $"{SiteName(selectedEntry.CenterSiteId)} → {SiteName(selectedEntry.PartnerSiteId)} "
            + $"at {selectedEntry.DistanceBucketFm / 100000.0:0.#####} Å ({selectedEntry.DistanceBucketFm} fm)");

    /// <summary>Gets the chiral partner summary for the selected set.</summary>
    public string SelectedChiralPartnerText => selectedEntry is null || !selectedEntry.IsChiral
        ? string.Empty
        : "Chiral shared pair: both directions share one EnergyId and value."
            + (selectedEntry.ChiralPartners.IsDefaultOrEmpty
                ? string.Empty
                : " Partner: " + string.Join(
                    "; ",
                    selectedEntry.ChiralPartners.Select(static partner =>
                        $"{partner.CenterSiteId:D} → {partner.PartnerSiteId:D} at {partner.DistanceBucketFm} fm")));

    /// <summary>Gets the inline status message.</summary>
    public string? StatusMessage
    {
        get => statusMessage;
        private set
        {
            if (SetProperty(ref statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    /// <summary>Gets a value indicating whether a status message is present.</summary>
    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);

    /// <summary>Gets a value indicating whether a bulk operation is running.</summary>
    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (SetProperty(ref isBusy, value))
            {
                NotifyCommands();
            }
        }
    }

    /// <summary>Gets the set-all-zero command.</summary>
    public IAsyncRelayCommand SetAllZeroCommand { get; }

    /// <summary>Gets the clear-entries command.</summary>
    public IAsyncRelayCommand ClearEntriesCommand { get; }

    /// <summary>Gets the clear-row command.</summary>
    public IRelayCommand ClearRowCommand { get; }

    /// <summary>Gets the clear-column command.</summary>
    public IRelayCommand ClearColumnCommand { get; }

    /// <summary>Gets the paste-block command.</summary>
    public IAsyncRelayCommand PasteCommand { get; }

    /// <summary>Gets the copy-selection command.</summary>
    public IAsyncRelayCommand CopyCommand { get; }

    /// <summary>Gets the CSV import command.</summary>
    public IAsyncRelayCommand ImportCsvCommand { get; }

    /// <summary>Gets the CSV export command.</summary>
    public IAsyncRelayCommand ExportCsvCommand { get; }

    /// <summary>
    /// Refreshes the catalog and selected set from the current project/compilation/template.
    /// </summary>
    public void Refresh()
    {
        StatusMessage = null;
        allSets.Clear();
        SiteFilters.Clear();
        SiteFilters.Add(new SiteFilterOption(null, "All sites"));
        DistanceFilters.Clear();
        DistanceFilters.Add(new DistanceFilterOption(null, "All distances"));
        var project = detail.Workspace.Session.Project;
        var compilation = detail.Workspace.Compilation;
        var template = detail.Template;
        if (!detail.IsCurrentTemplate || compilation is not { IsSuccess: true } || template is null)
        {
            selectedEntry = null;
            ApplyFilters();
            return;
        }

        var entries = detail.Workspace.Source.DescribePairSets(project, compilation, template)
            .Where(entry => entry.Kind == kind)
            .ToArray();
        var siteIds = entries.SelectMany(static entry => new[] { entry.CenterSiteId, entry.PartnerSiteId })
            .Distinct()
            .OrderBy(id => SiteName(id), StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var siteId in siteIds)
        {
            SiteFilters.Add(new SiteFilterOption(siteId, SiteName(siteId)));
        }

        foreach (var bucket in entries.Select(static entry => entry.DistanceBucketFm).Distinct().Order())
        {
            DistanceFilters.Add(new DistanceFilterOption(
                bucket,
                string.Create(CultureInfo.InvariantCulture, $"{bucket / 100000.0:0.#####} Å ({bucket} fm)")));
        }

        var previousKey = selectedEntry?.EnergyId;
        foreach (var entry in entries
                     .OrderBy(entry => SiteName(entry.CenterSiteId), StringComparer.OrdinalIgnoreCase)
                     .ThenBy(entry => SiteName(entry.PartnerSiteId), StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static entry => entry.DistanceBucketFm)
                     .ThenBy(static entry => entry.EnergyId, StringComparer.Ordinal))
        {
            allSets.Add(new PairSetRowViewModel(
                entry,
                SiteName(entry.CenterSiteId),
                SiteName(entry.PartnerSiteId)));
        }

        ApplyFilters();
        if (previousKey is not null && Sets.FirstOrDefault(row =>
                string.Equals(row.Entry.EnergyId, previousKey, StringComparison.Ordinal)) is { } restored)
        {
            SelectedSet = restored;
        }
        else if (SelectedSet is null && Sets.Count > 0)
        {
            SelectedSet = Sets[0];
        }
        else
        {
            SelectedSet = Sets.FirstOrDefault(row =>
                string.Equals(row.Entry.EnergyId, selectedEntry?.EnergyId, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// Selects one required pair slot in the matrix by particle ids.
    /// </summary>
    /// <param name="centerParticleId">The particle id.</param>
    /// <param name="partnerParticleId">The partner particle id.</param>
    /// <param name="focus">Whether the request is a focus request.</param>
    /// <returns><see langword="true"/> when the slot exists and was selected.</returns>
    public bool TrySelectSlot(
        ParticleId centerParticleId,
        ParticleId partnerParticleId,
        bool focus)
    {
        _ = focus;
        var key = Key(centerParticleId, partnerParticleId, selectedEntry?.IsChiral == true);
        var slotFound = selectedEntry is not null && slotsByKey.ContainsKey(key);
        if (!slotFound)
        {
            if (selectedEntry?.IsChiral == true && slotsByKey.ContainsKey(Key(partnerParticleId, centerParticleId, true)))
            {
                (centerParticleId, partnerParticleId) = (partnerParticleId, centerParticleId);
                key = Key(centerParticleId, partnerParticleId, true);
            }
            else
            {
                return false;
            }
        }

        var row = -1;
        for (var index = 0; index < rowParticles.Length; index++)
        {
            if (rowParticles[index] == centerParticleId)
            {
                row = index;
                break;
            }
        }

        var column = -1;
        for (var index = 0; index < columnParticles.Length; index++)
        {
            if (columnParticles[index] == partnerParticleId)
            {
                column = index;
                break;
            }
        }

        if (row < 0 || column < 0 || !slotsByKey.ContainsKey(key))
        {
            return false;
        }

        Matrix.Select(new MatrixCellAddress(row, column), extend: false);
        return true;
    }

    private void ApplyFilters()
    {
        IEnumerable<PairSetRowViewModel> query = allSets;
        if (SelectedSiteFilter?.SiteId is { } siteId)
        {
            query = query.Where(row => row.Entry.CenterSiteId == siteId || row.Entry.PartnerSiteId == siteId);
        }

        if (SelectedDistanceFilter?.BucketFm is { } bucket)
        {
            query = query.Where(row => row.Entry.DistanceBucketFm == bucket);
        }

        query = ValueFilter switch
        {
            ParameterizationValueFilter.Unset => query.Where(static row => row.Entry.HasUnsetSlots),
            ParameterizationValueFilter.NonZero => query.Where(static row => row.Entry.NonZeroCount > 0),
            _ => query,
        };
        Sets.Clear();
        foreach (var row in query)
        {
            Sets.Add(row);
        }

        if (SelectedSet is not null && !Sets.Contains(SelectedSet))
        {
            SelectedSet = Sets.FirstOrDefault();
        }

        NotifyCommands();
    }

    private void BuildMatrix()
    {
        slotsByKey = [];
        rowParticles = [];
        columnParticles = [];
        if (selectedEntry is null || detail.Template is null || !detail.IsCurrentTemplate || detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            Matrix.Set("Pair energies", "Pair-energy matrix", "Centre \\ Partner", [], [], "Compile the model to edit pair energies.");
            return;
        }

        var slots = detail.Workspace.Source.GetPairSetSlots(
            detail.Workspace.Session.Project,
            compilation,
            detail.Template,
            kind,
            selectedEntry.EnergyId);
        if (selectedEntry.IsChiral)
        {
            rowParticles = [.. slots.CenterParticles.Concat(slots.PartnerParticles)
                .Distinct().OrderBy(ParticleName, StringComparer.OrdinalIgnoreCase).ThenBy(static id => id.Value)];
            columnParticles = rowParticles;
        }
        else
        {
            rowParticles = [.. slots.CenterParticles.OrderBy(ParticleName, StringComparer.OrdinalIgnoreCase).ThenBy(static id => id.Value)];
            columnParticles = [.. slots.PartnerParticles.OrderBy(ParticleName, StringComparer.OrdinalIgnoreCase).ThenBy(static id => id.Value)];
        }

        foreach (var slot in slots.RequiredSlots)
        {
            var key = Key(slot.CenterParticleId, slot.PartnerParticleId, selectedEntry.IsChiral);
            slotsByKey[key] = slot;
        }

        var rows = new List<MatrixRowViewModel>();
        foreach (var rowParticle in rowParticles)
        {
            var cells = ImmutableArray.CreateBuilder<MatrixCellViewModel>();
            foreach (var columnParticle in columnParticles)
            {
                var key = Key(rowParticle, columnParticle, selectedEntry.IsChiral);
                slotsByKey.TryGetValue(key, out var slot);
                var required = slot is not null;
                var value = slot?.TemplateValue ?? 0.0;
                var state = !required
                    ? MatrixCellState.Disabled
                    : value != 0.0 ? MatrixCellState.Highlighted : MatrixCellState.Normal;
                var accessible = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Pair centre {ParticleName(rowParticle)}, partner {ParticleName(columnParticle)}, {(required ? $"{value:G} eV" : "not a required slot")}");
                if (slot?.IsExplicit == true)
                {
                    accessible += ", template-edited";
                }
                cells.Add(new MatrixCellViewModel(
                    !required ? "—" : value.ToString("G", CultureInfo.InvariantCulture),
                    required
                        ? string.Create(CultureInfo.InvariantCulture, $"{value:G} eV")
                        : "Not a required particle permutation for this pair set.",
                    state,
                    accessible)
                {
                    IsEditable = required && CanEditCurrent,
                    IsExplicit = slot?.IsExplicit == true,
                });
            }

            rows.Add(new MatrixRowViewModel(ParticleName(rowParticle), cells.ToImmutable())
            {
                AccessibleName = $"Centre particle {ParticleName(rowParticle)}",
            });
        }

        Matrix.Set(
            selectedEntry.IsChiral ? "Chiral pair energies — linked shared EnergyId" : "Pair energies",
            string.Create(CultureInfo.InvariantCulture, $"Pair energy matrix, {rowParticles.Length} rows, {columnParticles.Length} columns"),
            "Centre \\ Partner",
            columnParticles.Select(ParticleName),
            rows,
            selectedEntry.IsChiral
                ? "Mirror cells are linked through the shared EnergyId; editing either orientation updates one value. Values are eV."
                : "Rows are centre particles; columns are partner particles. Values are eV; blank clears to the sparse default 0 eV.",
            columnParticles.Select(particle => $"Particle {ParticleName(particle)}"));
    }

    private static (Guid Center, Guid Partner) Key(ParticleId center, ParticleId partner, bool chiral)
    {
        if (chiral && partner.Value.CompareTo(center.Value) < 0)
        {
            return (partner.Value, center.Value);
        }

        return (center.Value, partner.Value);
    }

    private bool TryMap(MatrixCellAddress address, out ParameterizationPairSlot slot)
    {
        slot = null!;
        if (selectedEntry is null ||
            address.Row < 0 || address.Row >= rowParticles.Length ||
            address.Column < 0 || address.Column >= columnParticles.Length)
        {
            return false;
        }

        var key = Key(rowParticles[address.Row], columnParticles[address.Column], selectedEntry.IsChiral);
        return slotsByKey.TryGetValue(key, out slot!);
    }

    /// <inheritdoc />
    public bool IsCellEditable(MatrixCellAddress address) => CanEditCurrent && TryMap(address, out _);

    /// <inheritdoc />
    public string? GetError(MatrixCellAddress address) =>
        TryMap(address, out _) ? null : "The cell is not a required pair slot.";

    /// <inheritdoc />
    public MatrixEditResult Commit(MatrixCellAddress address, string text)
    {
        if (!CanEditCurrent || detail.Template is not { } template)
        {
            return MatrixEditResult.Rejected(detail.Workspace.GateMessage);
        }

        if (!TryMap(address, out var slot))
        {
            return MatrixEditResult.Rejected("The cell is not a required pair slot.");
        }

        if (!TryParseEnergy(text, out var value, out var error))
        {
            return MatrixEditResult.Rejected(error!);
        }

        var energyId = selectedEntry!.EnergyId;
        var currentOrientation = slot.CenterParticleId;
        var currentPartner = slot.PartnerParticleId;
        var edit = string.IsNullOrWhiteSpace(text) || value == 0.0 && string.IsNullOrWhiteSpace(text)
            ? ParameterizationTemplateEditor.ClearPairEnergy(template, energyId, currentOrientation, currentPartner)
            : ParameterizationTemplateEditor.SetPairEnergy(
                template,
                energyId,
                currentOrientation,
                currentPartner,
                new EnergyEv(value));
        if (!edit.IsSuccess)
        {
            return MatrixEditResult.Rejected(edit.Diagnostics.FirstOrDefault()?.Message ?? "Pair energy refused.");
        }

        var result = detail.Workspace.CommitTemplate(edit.Template, "Set pair energy", 4096);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
        return result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied && result.Edit?.IsSuccess == true
            ? MatrixEditResult.Applied(result.HasChange)
            : MatrixEditResult.Rejected(result.Message ?? "Pair energy refused.");
    }

    /// <inheritdoc />
    public async Task CopyAsync(MatrixSelection selection)
    {
        var rows = new List<IReadOnlyList<string>>();
        for (var row = selection.MinRow; row <= selection.MaxRow; row++)
        {
            var values = new List<string>();
            for (var column = selection.MinColumn; column <= selection.MaxColumn; column++)
            {
                var cell = Matrix.GetCell(new MatrixCellAddress(row, column));
                values.Add(cell is null || cell.State == MatrixCellState.Disabled ? string.Empty : cell.Text);
            }

            rows.Add(values);
        }

        await detail.Workspace.Clipboard.SetTextAsync(MatrixClipboard.Format(rows));
        StatusMessage = $"Copied {rows.Count} × {selection.ColumnCount} cell(s).";
    }

    /// <inheritdoc />
    public async Task PasteAsync(MatrixCellAddress target)
    {
        if (!CanEditCurrent || detail.Template is not { } template || selectedEntry is null)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        var text = await detail.Workspace.Clipboard.GetTextAsync();
        var block = MatrixClipboard.Parse(text ?? string.Empty);
        if (!block.IsSuccess)
        {
            StatusMessage = block.Error;
            return;
        }

        if (target.Row + block.RowCount > Matrix.Rows.Count || target.Column + block.ColumnCount > Matrix.ColumnCount)
        {
            StatusMessage = "The pasted block is larger than the visible pair matrix.";
            return;
        }

        var candidate = template;
        for (var row = 0; row < block.RowCount; row++)
        {
            for (var column = 0; column < block.ColumnCount; column++)
            {
                var address = new MatrixCellAddress(target.Row + row, target.Column + column);
                var field = block.Rows[row][column];
                var mapped = TryMap(address, out var slot);
                if (!mapped)
                {
                    var numeric = 0.0;
                    if (!string.IsNullOrWhiteSpace(field) &&
                        (!double.TryParse(field.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out numeric) ||
                         numeric != 0.0))
                    {
                        StatusMessage = $"Cell {row + 1},{column + 1}: the cell is not a required pair slot.";
                        return;
                    }

                    continue;
                }

                if (!TryParseEnergy(field, out var value, out var error))
                {
                    StatusMessage = $"Cell {row + 1},{column + 1}: {error}";
                    return;
                }

                if (!string.IsNullOrWhiteSpace(field) && field.Trim() == "0")
                {
                    value = 0.0;
                }

                var edited = string.IsNullOrWhiteSpace(field)
                    ? ParameterizationTemplateEditor.ClearPairEnergy(
                        candidate,
                        selectedEntry.EnergyId,
                        slot.CenterParticleId,
                        slot.PartnerParticleId)
                    : ParameterizationTemplateEditor.SetPairEnergy(
                        candidate,
                        selectedEntry.EnergyId,
                        slot.CenterParticleId,
                        slot.PartnerParticleId,
                        new EnergyEv(value));
                if (!edited.IsSuccess)
                {
                    StatusMessage = $"Cell {row + 1},{column + 1}: {edited.Diagnostics.FirstOrDefault()?.Message}";
                    return;
                }

                candidate = edited.Template;
            }
        }

        var result = await detail.Workspace.CommitTemplateAsync(candidate, "Paste pair energies", exactPreflight: true);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied
            ? result.HasChange ? null : "No changes."
            : result.Message;
    }

    /// <inheritdoc />
    public void Clear(MatrixSelection selection)
    {
        if (!CanEditCurrent || detail.Template is not { } template || selectedEntry is null)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        var candidate = template;
        for (var row = selection.MinRow; row <= selection.MaxRow; row++)
        {
            for (var column = selection.MinColumn; column <= selection.MaxColumn; column++)
            {
                if (!TryMap(new MatrixCellAddress(row, column), out var slot))
                {
                    continue;
                }

                var edited = ParameterizationTemplateEditor.ClearPairEnergy(
                    candidate,
                    selectedEntry.EnergyId,
                    slot.CenterParticleId,
                    slot.PartnerParticleId);
                if (edited.IsSuccess)
                {
                    candidate = edited.Template;
                }
            }
        }

        var result = detail.Workspace.CommitTemplate(candidate, "Clear pair energies", 4096);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
    }

    private async Task SetAllZeroAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template || selectedEntry is null)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        IsBusy = true;
        try
        {
            var candidate = template;
            foreach (var slot in slotsByKey.Values)
            {
                var edited = ParameterizationTemplateEditor.SetPairEnergy(
                    candidate,
                    selectedEntry.EnergyId,
                    slot.CenterParticleId,
                    slot.PartnerParticleId,
                    new EnergyEv(0.0));
                if (!edited.IsSuccess)
                {
                    StatusMessage = edited.Diagnostics.FirstOrDefault()?.Message;
                    return;
                }

                candidate = edited.Template;
            }

            var result = await detail.Workspace.CommitTemplateAsync(candidate, "Set pair set to 0 eV", exactPreflight: true);
            StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ClearEntriesAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template || selectedEntry is null)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        var candidate = template;
        foreach (var slot in slotsByKey.Values)
        {
            var edited = ParameterizationTemplateEditor.ClearPairEnergy(
                candidate,
                selectedEntry.EnergyId,
                slot.CenterParticleId,
                slot.PartnerParticleId);
            if (edited.IsSuccess)
            {
                candidate = edited.Template;
            }
        }

        var result = await detail.Workspace.CommitTemplateAsync(candidate, "Clear pair entries", exactPreflight: true);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
    }

    private void ClearSelectedRow() => ClearRowOrColumn(true);

    private void ClearSelectedColumn() => ClearRowOrColumn(false);

    private void ClearRowOrColumn(bool row)
    {
        if (selectedEntry is null)
        {
            return;
        }

        if (row)
        {
            Clear(new MatrixSelection(
                new MatrixCellAddress(Matrix.Selection.MinRow, 0),
                new MatrixCellAddress(Matrix.Selection.MaxRow, Math.Max(0, Matrix.ColumnCount - 1))));
        }
        else
        {
            Clear(new MatrixSelection(
                new MatrixCellAddress(0, Matrix.Selection.MinColumn),
                new MatrixCellAddress(Math.Max(0, Matrix.Rows.Count - 1), Matrix.Selection.MaxColumn)));
        }
    }

    private async Task CopySelectionAsync() => await CopyAsync(Matrix.Selection);

    private async Task PasteAtActiveCellAsync() => await PasteAsync(Matrix.ActiveCell);

    private async Task ExportCsvAsync()
    {
        if (detail.Template is not { } template || detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            StatusMessage = "Compile the model to export pair energies.";
            return;
        }

        try
        {
            var text = ParameterizationValueCsv.FormatPairs(
                detail.Workspace.Session.Project,
                compilation,
                template,
                detail.Workspace.Source);
            var path = await detail.Workspace.Storage.PickSaveTextAsync(
                "Export pair energies",
                "pair-energies.csv",
                "csv");
            if (path is null)
            {
                return;
            }

            await detail.Workspace.Storage.WriteTextAsync(path, text);
            StatusMessage = $"Exported {FileName(path)}.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusMessage = $"The CSV could not be written: {exception.Message}";
        }
    }

    private async Task ImportCsvAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template ||
            detail.Workspace.Compilation is not { IsSuccess: true } compilation ||
            detail.Workspace.Session.Project is not { } project)
        {
            StatusMessage = "Compile the model and select a Current template before importing pair energies.";
            return;
        }

        try
        {
            var path = await detail.Workspace.Storage.PickOpenTextAsync("Import pair energies", "csv");
            if (path is null)
            {
                return;
            }

            var text = await detail.Workspace.Storage.ReadTextAsync(path);
            var parsed = ParameterizationValueCsv.ParsePairs(
                text,
                project,
                compilation,
                template,
                detail.Workspace.Source);
            if (!parsed.IsSuccess)
            {
                StatusMessage = parsed.Error;
                return;
            }

            var candidate = parsed.Apply(template);
            var result = await detail.Workspace.CommitTemplateAsync(candidate, "Import pair energies", exactPreflight: true);
            StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied
                ? result.HasChange ? $"Imported {parsed.RowCount} pair entries." : "No changes."
                : result.Message;
        }
        catch (DecoderFallbackException exception)
        {
            StatusMessage = $"The CSV is not valid UTF-8: {exception.Message}";
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            StatusMessage = $"The CSV could not be read: {exception.Message}";
        }
    }

    private static bool TryParseEnergy(string text, out double value, out string? error)
    {
        value = 0.0;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
            !double.IsFinite(value))
        {
            error = "Enter a finite invariant number or leave the cell blank.";
            return false;
        }

        if (value < EnergyLimits.MinEnergy.Value || value > EnergyLimits.MaxEnergy.Value)
        {
            error = "Pair energy must be within -100..100 eV.";
            return false;
        }

        return true;
    }

    private static string FileName(string path)
    {
        var normalized = path.Replace('\\', '/');
        var index = normalized.LastIndexOf('/');
        return index >= 0 ? normalized[(index + 1)..] : normalized;
    }

    private string SiteName(CellSiteId id) =>
        detail.Workspace.Session.Project.Structure.Sites.FirstOrDefault(site => site.Id == id)?.Name
        ?? id.Value.ToString("D", CultureInfo.InvariantCulture);

    private string ParticleName(ParticleId id) =>
        id == ParticleId.Void
            ? "∅"
            : detail.Workspace.Session.Project.Particles.FirstOrDefault(particle => particle.Id == id)?.Name
                ?? id.Value.ToString("D", CultureInfo.InvariantCulture);

    private void NotifyCommands()
    {
        SetAllZeroCommand.NotifyCanExecuteChanged();
        ClearEntriesCommand.NotifyCanExecuteChanged();
        ClearRowCommand.NotifyCanExecuteChanged();
        ClearColumnCommand.NotifyCanExecuteChanged();
        PasteCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        ImportCsvCommand.NotifyCanExecuteChanged();
        ExportCsvCommand.NotifyCanExecuteChanged();
    }
}
