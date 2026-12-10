// SPDX-License-Identifier: MIT

using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Mocassin.App.Views.Editors.Matrix;

/// <summary>
/// The table-role peer for the shared read-only matrix.
/// </summary>
internal sealed class MatrixAutomationPeer : ControlAutomationPeer
{
    /// <summary>
    /// Initializes the peer.
    /// </summary>
    public MatrixAutomationPeer(Control owner)
        : base(owner)
    {
    }

    /// <inheritdoc />
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Table;

    /// <inheritdoc />
    protected override string GetClassNameCore() => "MatrixControl";
}
