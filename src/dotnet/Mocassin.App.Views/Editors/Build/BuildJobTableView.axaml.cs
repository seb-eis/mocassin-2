// SPDX-License-Identifier: MIT

using Avalonia.Controls;

namespace Mocassin.App.Views.Editors.Build;

/// <summary>
/// Paged read-only package job table directly composed inside the Build panel.
/// </summary>
internal sealed partial class BuildJobTableView : UserControl
{
    public BuildJobTableView() => InitializeComponent();
}
