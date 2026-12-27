// SPDX-License-Identifier: MIT

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

/// <summary>
/// One visible row of the virtualized flat job-template tree.
/// </summary>
internal sealed class JobTemplateTreeNodeViewModel : ObservableObject
{
    private bool isExpanded;

    public JobTemplateTreeNodeViewModel(
        JobTemplateNodeRef reference,
        string kindLabel,
        string name,
        string secondaryText,
        string statusText,
        string severity,
        int depth,
        string parentPath,
        bool hasChildren,
        bool isExpanded)
    {
        Reference = reference;
        KindLabel = kindLabel;
        Name = name;
        SecondaryText = secondaryText;
        StatusText = statusText;
        Severity = severity;
        Depth = depth;
        ParentPath = parentPath;
        HasChildren = hasChildren;
        this.isExpanded = isExpanded;
    }

    public JobTemplateNodeRef Reference { get; }

    public string KindLabel { get; }

    public string Name { get; }

    public string SecondaryText { get; }

    public string StatusText { get; }

    public string Severity { get; }

    public int Depth { get; }

    public string ParentPath { get; }

    public bool HasChildren { get; }

    public double Indent => Depth * 16d;

    public bool IsExpanded
    {
        get => isExpanded;
        set
        {
            if (SetProperty(ref isExpanded, value))
            {
                OnPropertyChanged(nameof(ExpansionStateText));
                OnPropertyChanged(nameof(AccessibleName));
            }
        }
    }

    public string ExpansionStateText => HasChildren
        ? IsExpanded ? "expanded" : "collapsed"
        : "leaf";

    public string AccessibleName
    {
        get
        {
            var hierarchy = string.IsNullOrEmpty(ParentPath)
                ? $"depth {Depth}"
                : $"depth {Depth} of {ParentPath}";
            var expansion = HasChildren ? $", {ExpansionStateText}" : string.Empty;
            return string.Create(CultureInfo.InvariantCulture, $"{KindLabel} {Name}, {hierarchy}{expansion}");
        }
    }

    public string HelpText =>
        HasChildren
            ? "Use Left and Right to collapse or expand this node; Enter opens the detail."
            : "Use Enter or double-click to open the detail.";
}
