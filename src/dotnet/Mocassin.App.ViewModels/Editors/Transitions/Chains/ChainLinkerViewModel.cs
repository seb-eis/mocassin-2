// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Chains;

/// <summary>
/// One connector between adjacent chain positions. A built-in pattern fixes the linker; only a Custom chain
/// accepts edits.
/// </summary>
internal sealed class ChainLinkerViewModel : ObservableObject
{
    private TransitionLinker linker;
    private readonly bool isReadOnly;
    private readonly Action? changed;

    /// <summary>
    /// Initializes a linker.
    /// </summary>
    /// <param name="index">The zero-based linker index.</param>
    /// <param name="linker">The linker value.</param>
    /// <param name="isReadOnly">Whether the pattern fixes the value.</param>
    /// <param name="changed">The callback for an editable change.</param>
    public ChainLinkerViewModel(int index, TransitionLinker linker, bool isReadOnly, Action? changed)
    {
        Index = index;
        this.linker = linker;
        this.isReadOnly = isReadOnly;
        this.changed = changed;
    }

    /// <summary>Gets the zero-based linker index.</summary>
    public int Index { get; }

    /// <summary>Gets the available linker values.</summary>
    public IReadOnlyList<TransitionLinker> Choices { get; } = [TransitionLinker.Dynamic, TransitionLinker.Static];

    /// <summary>Gets or sets the linker value.</summary>
    public TransitionLinker Linker
    {
        get => linker;
        set
        {
            if (SetProperty(ref linker, value) && !isReadOnly)
            {
                changed?.Invoke();
            }
        }
    }

    /// <summary>Gets a value indicating whether the linker is read-only for the selected pattern.</summary>
    public bool IsReadOnly => isReadOnly;

    /// <summary>Gets a value indicating whether the linker is editable.</summary>
    public bool IsEditable => !isReadOnly;
}
