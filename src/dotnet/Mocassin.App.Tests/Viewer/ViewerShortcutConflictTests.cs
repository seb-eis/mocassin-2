// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Input;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.Views.Viewer;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Viewer plain-key handling leaves all shell modifier shortcuts to the shell.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerShortcutConflictTests
{
    [Fact]
    public Task ViewerFocusKeepsShellCtrlRReloadF5BuildF1ShortcutsAltLeftRightNavigateCtrlTabSwitchAndCtrlWClose() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var instance = ViewerTestSupport.CreateLoadedInstance(entry);
                var controller = new ViewerInputController(new Control());
                controller.Attach(instance);

                Assert.False(controller.HandleKey(Key.R, KeyModifiers.Control));
                Assert.False(controller.HandleKey(Key.F5, KeyModifiers.None));
                Assert.False(controller.HandleKey(Key.F1, KeyModifiers.None));
                Assert.False(controller.HandleKey(Key.Left, KeyModifiers.Alt));
                Assert.False(controller.HandleKey(Key.Right, KeyModifiers.Alt));
                Assert.False(controller.HandleKey(Key.Tab, KeyModifiers.Control));
                Assert.False(controller.HandleKey(Key.W, KeyModifiers.Control));
                Assert.False(controller.HandleKey(Key.D1, KeyModifiers.Control));

                Assert.True(controller.HandleKey(Key.R, KeyModifiers.None));
                Assert.True(controller.HandleKey(Key.F, KeyModifiers.None));
                Assert.True(controller.HandleKey(Key.F, KeyModifiers.Shift));
                Assert.True(controller.HandleKey(Key.Left, KeyModifiers.None));
                Assert.True(controller.HandleKey(Key.Add, KeyModifiers.None));
                Assert.True(controller.HandleKey(Key.Subtract, KeyModifiers.None));
                Assert.False(controller.HandleKey(Key.Escape, KeyModifiers.None));
            });
}
