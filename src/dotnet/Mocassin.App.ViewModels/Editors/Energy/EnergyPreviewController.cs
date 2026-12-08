// SPDX-License-Identifier: MIT

using Mocassin.Packages.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// Completed-result LRU for the explicit compile preview. It owns no request token or in-flight task.
/// </summary>
internal sealed class EnergyPreviewController
{
    private readonly int capacity;
    private readonly LinkedList<(string Hash, EnergyCompilePreview Preview)> entries = [];
    private readonly Dictionary<string, LinkedListNode<(string Hash, EnergyCompilePreview Preview)>> byHash = [];

    /// <summary>
    /// Initializes the controller.
    /// </summary>
    /// <param name="capacity">The maximum completed entries; defaults to four.</param>
    public EnergyPreviewController(int capacity = 4)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        this.capacity = capacity;
    }

    /// <summary>
    /// Tries to get a completed preview.
    /// </summary>
    public bool TryGet(string documentHash, out EnergyCompilePreview preview)
    {
        if (byHash.TryGetValue(documentHash, out var node))
        {
            entries.Remove(node);
            entries.AddFirst(node);
            preview = node.Value.Preview;
            return true;
        }

        preview = null!;
        return false;
    }

    /// <summary>
    /// Stores one completed preview.
    /// </summary>
    public void Store(string documentHash, EnergyCompilePreview preview)
    {
        ArgumentNullException.ThrowIfNull(documentHash);
        ArgumentNullException.ThrowIfNull(preview);
        if (byHash.TryGetValue(documentHash, out var existing))
        {
            entries.Remove(existing);
            byHash.Remove(documentHash);
        }

        var node = entries.AddFirst((documentHash, preview));
        byHash[documentHash] = node;
        while (entries.Count > capacity)
        {
            var last = entries.Last!;
            entries.RemoveLast();
            byHash.Remove(last.Value.Hash);
        }
    }
}
