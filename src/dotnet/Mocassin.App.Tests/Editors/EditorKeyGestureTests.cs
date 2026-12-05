// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.Views.Editors;

namespace Mocassin.App.Tests.Editors;

/// <summary>
/// Pins the shared document <c>Enter</c> rule: a focused single-line field applies the form, but an open
/// <see cref="ComboBox"/> keeps <c>Enter</c> to commit its highlighted item.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EditorKeyGestureTests
{
    private static readonly string[] comboItems = ["One", "Two"];

    [Fact]
    public Task EnterOnAnOpenComboBoxDoesNotApplyTheForm() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var applied = 0;
                var command = new RelayCommand(() => applied++);
                var combo = new ComboBox
                {
                    ItemsSource = comboItems,
                    SelectedIndex = 0,
                };
                var owner = new StackPanel { Children = { combo } };
                EditorKeyGestures.ApplyOnEnter(owner, () => command);
                var window = new Window { Width = 400, Height = 300, Content = owner };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    combo.Focus();
                    combo.IsDropDownOpen = true;
                    HeadlessSession.Pump(window);

                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);

                    Assert.Equal(0, applied);

                    combo.IsDropDownOpen = false;
                    combo.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);

                    Assert.Equal(1, applied);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public void TheEnterGuardExcludesAnOpenComboAndMultilineText()
    {
        Assert.True(EditorKeyGestures.ShouldApplyOnEnter(new TextBox()));
        Assert.False(EditorKeyGestures.ShouldApplyOnEnter(new TextBox { AcceptsReturn = true }));
        Assert.True(EditorKeyGestures.ShouldApplyOnEnter(new ComboBox()));
        Assert.False(EditorKeyGestures.ShouldApplyOnEnter(new ComboBox { IsDropDownOpen = true }));
        Assert.False(EditorKeyGestures.ShouldApplyOnEnter(new Button()));
        Assert.False(EditorKeyGestures.ShouldApplyOnEnter(null));
    }
}
