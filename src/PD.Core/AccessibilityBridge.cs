using System.Collections.Immutable;
using PD.Geometry;

namespace PD.Core;

internal enum SemanticRole
{
    Group, Text, Button, Check, Radio, Edit, Spinner, Slider, Progress, ScrollBar, List, ListItem, Combo,
    Tree, TreeItem, Tabs, TabItem, Menu, MenuBar, MenuItem, ToolBar, StatusBar, Image, Separator, TitleBar, Grid
}

internal enum SemanticAction { Focus, Invoke, Toggle, Select, AddSelection, RemoveSelection, SetText, SetNumber }

[Flags]
internal enum SemanticPatterns { None = 0, Invoke = 1, Toggle = 2, Selection = 4, Item = 8, Text = 16, Range = 32 }

internal sealed record SemanticRange(double Value, double Minimum, double Maximum, double Step, double LargeStep);
internal sealed record SemanticItem(string Id, string? ParentId, SemanticRole Role, string? Name, Rect2D? Bounds, bool Selected);
internal sealed record SemanticControl(SemanticRole Role, string? Name, SemanticPatterns Patterns = SemanticPatterns.None,
    bool Focusable = false, bool Enabled = true, bool ReadOnly = false, bool Checked = false, string? Text = null,
    SemanticRange? Range = null, bool RequiresSelection = false, ImmutableArray<SemanticItem> Items = default);

internal interface IAccessibleVisual
{
    SemanticControl ReadAccessibility();
    bool PerformAccessibilityAction(SemanticAction action, string? item, object? value);
}
