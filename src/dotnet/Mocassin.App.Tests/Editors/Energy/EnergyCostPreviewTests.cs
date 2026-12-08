// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Energy;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins the advisory panel's unavailable state.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyCostPreviewTests
{
    [Fact]
    public void NullPreviewIsUnavailableRatherThanZero()
    {
        var panel = new EnergyCostPreviewViewModel();

        panel.Update(null, null, []);

        Assert.False(panel.IsAvailable);
        Assert.Equal("Preview unavailable", panel.AvailabilityText);
        Assert.Equal(0, panel.PairImages);
        Assert.Equal(0, panel.PairGeometries);
    }
}
