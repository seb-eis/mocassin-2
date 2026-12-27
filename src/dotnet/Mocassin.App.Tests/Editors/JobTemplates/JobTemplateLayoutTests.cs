// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.Views.Documents;
using Mocassin.App.Views.Editors.JobTemplates;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateLayoutTests
{
    [Fact]
    public Task NarrowWidthsKeepTreeDetailAndFormsContained() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                var template = entry.Project.JobTemplates[0];
                editor.SelectNode(JobTemplateNodeRef.Config(template.Collections!.Value[0].Configs!.Value[0].Id));
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 760, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.True(view.TreeCard.IsEffectivelyVisible);
                    Assert.True(view.DetailCard.IsEffectivelyVisible);
                    Assert.True(view.TreeCard.Bounds.Width >= 279d);
                    Assert.Equal(4d, view.EditorSplitter.Width);
                    Assert.Contains(view.GetVisualDescendants(), visual => visual is JobTemplateConfigDetailView);
                    Assert.True(view.DetailCard.Bounds.Width > 0);
                }
                finally
                {
                    window.Close();
                }
            });



    [Fact]
    public Task TemplateCollectionRowsAndPreviewDiagnosticsAreInteractive() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                var template = entry.Project.JobTemplates[0];
                Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
                await editor.CompileAsync();
                await editor.RefreshPreviewNowAsync();
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var collectionButton = view.GetVisualDescendants().OfType<Button>()
                        .Single(button => AutomationProperties.GetName(button) == "Open collection T973");
                    collectionButton.Command!.Execute(collectionButton.CommandParameter);
                    HeadlessSession.Pump(window);
                    Assert.Equal(JobTemplateNodeRef.Collection(template.Collections!.Value[1].Id), editor.SelectedNode);

                    Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
                    HeadlessSession.Pump(window);
                    Mocassin.Core.Diagnostics.ModelPath? navigated = null;
                    editor.NavigationRequested += (_, path) => navigated = path;
                    var diagnosticButton = view.GetVisualDescendants().OfType<Button>()
                        .First(button => AutomationProperties.GetName(button) == "Navigate to preview diagnostic owner" && button.IsEnabled);
                    diagnosticButton.Command!.Execute(diagnosticButton.CommandParameter);
                    Assert.NotNull(navigated);
                }
                finally
                {
                    window.Close();
                }
            });
    [Fact]
    public Task ConfigAndTemplateFormsExposeBottomApplyRevertAndCompileCancelControls() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                var template = entry.Project.JobTemplates[0];
                var config = template.Collections!.Value[0].Configs!.Value[0];
                editor.SelectNode(JobTemplateNodeRef.Config(config.Id));
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1100, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var names = view.GetVisualDescendants().OfType<Button>()
                        .Select(static button => AutomationProperties.GetName(button))
                        .ToArray();
                    Assert.Contains("Apply job configuration changes bottom", names);
                    Assert.Contains("Revert job configuration changes bottom", names);
                    Assert.Contains("Compile configuration preview", names);
                    Assert.Contains("Cancel configuration preview", names);

                    Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
                    HeadlessSession.Pump(window);
                    names = view.GetVisualDescendants().OfType<Button>()
                        .Select(static button => AutomationProperties.GetName(button))
                        .ToArray();
                    Assert.Contains("Apply job template name bottom", names);
                    Assert.Contains("Revert job template name bottom", names);
                }
                finally
                {
                    window.Close();
                }
            });
    [Fact]
    public Task FormGridsWrapAtNarrowWidthsAndTablesKeepScrollGutters() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                var template = entry.Project.JobTemplates[0];
                editor.SelectNode(JobTemplateNodeRef.Config(template.Collections!.Value[0].Configs!.Value[0].Id));
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 760, Height = 720, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var detail = view.DetailCard;
                    var scrolls = detail.GetVisualDescendants().OfType<ScrollViewer>().ToArray();
                    Assert.Contains(scrolls, scroll => scroll.Classes.Contains("scroll-gutter-right"));
                    var lists = detail.GetVisualDescendants().OfType<ListBox>().ToArray();
                    Assert.NotEmpty(lists);
                    Assert.All(lists, list => Assert.Contains("scroll-gutter-right", list.Classes));
                    Assert.All(
                        detail.GetVisualDescendants().OfType<TextBox>().Where(static box => box.IsEffectivelyVisible),
                        box => Assert.True(box.Bounds.Width > 0, $"{AutomationProperties.GetName(box)} has no width."));

                    Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(template.Collections!.Value[0].Id)));
                    HeadlessSession.Pump(window);
                    Assert.Contains(view.GetVisualDescendants(), visual => visual is JobTemplateCollectionDetailView);
                    var collectionScrolls = view.DetailCard.GetVisualDescendants().OfType<ScrollViewer>().ToArray();
                    Assert.Contains(collectionScrolls, scroll => scroll.Classes.Contains("scroll-gutter-right"));
                    var optimizerList = view.DetailCard.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => AutomationProperties.GetName(list) == "Selection optimizers");
                    Assert.Contains("scroll-gutter-right", optimizerList.Classes);
                    Assert.True(view.DetailCard.Bounds.Width > 0);
                }
                finally
                {
                    window.Close();
                }
            });

}
