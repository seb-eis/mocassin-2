// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Mocassin.App.ViewModels.Editors.Matrix;

/// <summary>
/// The shared read-only matrix state: a title, both axes, a cell grid, and an optional explanatory note. The
/// 24B previews and the later site-energy editor share the control; the previews never recompute the values.
/// </summary>
internal sealed class MatrixViewModel : ObservableObject
{
    private string title = string.Empty;
    private string accessibleName = "Matrix";
    private string cornerLabel = string.Empty;
    private ImmutableArray<string> columnLabels = [];
    private string notes = string.Empty;
    private readonly bool isReadOnly = true;

    /// <summary>Gets the matrix title.</summary>
    public string Title
    {
        get => title;
        private set => SetProperty(ref title, value);
    }

    /// <summary>Gets the accessible name of the matrix surface.</summary>
    public string AccessibleName
    {
        get => accessibleName;
        private set => SetProperty(ref accessibleName, value);
    }

    /// <summary>Gets the label of the corner cell that names the two axes.</summary>
    public string CornerLabel
    {
        get => cornerLabel;
        private set => SetProperty(ref cornerLabel, value);
    }

    /// <summary>Gets the column-axis labels in source order.</summary>
    public ImmutableArray<string> ColumnLabels
    {
        get => columnLabels;
        private set
        {
            if (SetProperty(ref columnLabels, value))
            {
                OnPropertyChanged(nameof(ColumnCount));
            }
        }
    }

    /// <summary>Gets the number of data columns.</summary>
    public int ColumnCount => ColumnLabels.IsDefault ? 0 : ColumnLabels.Length;

    /// <summary>Gets the rows in source order; each row carries its own axis label.</summary>
    public ObservableCollection<MatrixRowViewModel> Rows { get; } = [];

    /// <summary>
    /// Raised once after <see cref="Set"/> replaces the whole matrix, so a view rebuilds the grid once rather than
    /// once per property.
    /// </summary>
    public event EventHandler? ContentChanged;

    /// <summary>Gets the explanatory note shown below the matrix.</summary>
    public string Notes
    {
        get => notes;
        private set
        {
            if (SetProperty(ref notes, value))
            {
                OnPropertyChanged(nameof(HasNotes));
            }
        }
    }

    /// <summary>Gets a value indicating whether an explanatory note is present.</summary>
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);

    /// <summary>Gets a value indicating whether the matrix is read-only.</summary>
    public bool IsReadOnly
    {
        get => isReadOnly;
    }

    /// <summary>Gets a value indicating whether the matrix has data.</summary>
    public bool HasData => Rows.Count > 0;

    /// <summary>
    /// Replaces the matrix content.
    /// </summary>
    /// <param name="title">The matrix title, for example the chain position.</param>
    /// <param name="accessibleName">The accessible name of the matrix surface.</param>
    /// <param name="cornerLabel">The corner cell that names the axes.</param>
    /// <param name="columnLabels">The column-axis labels in source order.</param>
    /// <param name="rows">The rows in source order.</param>
    /// <param name="notes">The optional explanatory note.</param>
    public void Set(
        string title,
        string accessibleName,
        string cornerLabel,
        IEnumerable<string> columnLabels,
        IEnumerable<MatrixRowViewModel> rows,
        string? notes = null)
    {
        ArgumentNullException.ThrowIfNull(columnLabels);
        ArgumentNullException.ThrowIfNull(rows);
        Title = title ?? string.Empty;
        AccessibleName = accessibleName ?? "Matrix";
        CornerLabel = cornerLabel ?? string.Empty;
        ColumnLabels = [.. columnLabels];
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(row);
        }

        Notes = notes ?? string.Empty;
        OnPropertyChanged(nameof(HasData));
        ContentChanged?.Invoke(this, EventArgs.Empty);
    }
}
