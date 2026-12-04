using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using PD.Controls;
using PD.Designer;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private readonly ConditionalWeakTable<DesignerSession, SourceRevision> _sourceHistory = new();

    private sealed class SourceRevision
    {
        internal (DesignDocument Form, DesignDocument? Library)? Before;
        internal (DesignDocument Form, DesignDocument? Library)? Current;
    }

    private void ObserveSource(DesignerSession session)
    {
        var state = _sourceHistory.GetOrCreateValue(session);
        var current = (session.Document, _applicationProject?.Library);
        if (state.Current is { } previous && ReferenceEquals(previous.Form, current.Document) &&
            ReferenceEquals(previous.Library, current.Item2)) { return; }
        state.Before = state.Current;
        state.Current = current;
    }

    private void InspectGeneratedSource(CSharpFormSourceStyle style)
    {
        const int linesPerPage = 100;
        Guid selected = _session.SelectedIds.LastOrDefault();
        var current = _session.Document;
        var project = _applicationProject;
        string nameSpace = project?.Manifest.Namespace ?? _sourceNamespace;
        var result = _exporter.Inspect(current, nameSpace, style, project?.Library, project is not null || FormatRules.RequiresVersion3(current));
        var file = result.Files.First(item => item.RelativePath.EndsWith(".g.cs", StringComparison.Ordinal));
        string source = Encoding.UTF8.GetString(file.Bytes.AsSpan());
        string[] after = source.ReplaceLineEndings("\n").Split('\n');
        string[]? before = null;
        string comparisonStatus = "Make a visual edit to compare the generated C#.";
        ObserveSource(_session);
        if (_sourceHistory.GetOrCreateValue(_session).Before is { } past)
        {
            try
            {
                var previous = _exporter.Inspect(past.Form, nameSpace, style, past.Library,
                    project is not null || FormatRules.RequiresVersion3(past.Form));
                before = Encoding.UTF8.GetString(previous.Files.First(item => item.RelativePath.EndsWith(".g.cs", StringComparison.Ordinal))
                    .Bytes.AsSpan()).ReplaceLineEndings("\n").Split('\n');
            }
            catch (IOException error) { comparisonStatus = error.Message; }
        }
        int declaration = result.Declarations.TryGetValue(selected, out var at) ? at.Line : 1;
        int firstDifference = 0, lastAfter = after.Length - 1, lastBefore = (before?.Length ?? 1) - 1;
        if (before is not null)
        {
            while (firstDifference <= lastAfter && firstDifference <= lastBefore && after[firstDifference] == before[firstDifference]) { firstDifference++; }
            while (lastAfter >= firstDifference && lastBefore >= firstDifference && after[lastAfter] == before[lastBefore]) { lastAfter--; lastBefore--; }
        }
        var code = new ScrollViewer { AccessibleName = "Generated C#" };
        var comparison = new DockPanel();
        var previousPane = new ScrollViewer { Width = 445, AccessibleName = "Before the edit" };
        var nextPane = new ScrollViewer { AccessibleName = "After the edit" };
        Dock(comparison, DockSide.Left, previousPane);
        comparison.AddChild(nextPane);
        var body = new DockPanel();
        var content = new Border();
        var range = Label("");
        int page = 0;
        Dock(body, DockSide.Top, Commands(("Declaration", () => ShowCode((declaration - 1) / linesPerPage, declaration)),
            ("Previous page", () => ShowCode(page - 1)), ("Next page", () => ShowCode(page + 1)),
            ("Compare last edit", ShowComparison), ("API reference", ShowReference)));
        Dock(body, DockSide.Bottom, range);
        body.AddChild(content);
        ShowCode((declaration - 1) / linesPerPage, declaration);
        ShowPanel("Generated C# — " + file.RelativePath, new(1030, 660), body,
            ("Copy generated C#", () => Report(Root.Clipboard?.TryWriteText(source) == true ? "Copied generated C#." : "Clipboard unavailable.")),
            ("Close", null));

        void ShowCode(int requestedPage, int line = 0)
        {
            page = Math.Clamp(requestedPage, 0, (after.Length - 1) / linesPerPage);
            int first = page * linesPerPage;
            content.Child = code;
            code.Content = CodeRows(after, first, Math.Min(after.Length, first + linesPerPage), line - 1, line - 1);
            code.ScrollTo(0, line == 0 ? 0 : 19 * Math.Max(0, line - 1 - first));
            range.Text = $"{style} · lines {first + 1}–{Math.Min(after.Length, first + linesPerPage)} · declaration {declaration}";
        }

        void ShowComparison()
        {
            if (before is null) { range.Text = comparisonStatus; return; }
            if (firstDifference == after.Length && firstDifference == before.Length)
            {
                range.Text = "The last visual edit produced identical generated C#.";
                return;
            }
            int start = Math.Max(0, firstDifference - 4);
            previousPane.Content = CompareColumn("Before", before, lastBefore);
            nextPane.Content = CompareColumn("After", after, lastAfter);
            content.Child = comparison;
            previousPane.ScrollTo(0, 0); nextPane.ScrollTo(0, 0);
            range.Text = $"First change at line {firstDifference + 1} · use pages to inspect the full generated file";

            StackPanel CompareColumn(string title, string[] lines, int end)
            {
                var panel = new StackPanel();
                panel.AddChild(Label(title));
                panel.AddChild(CodeRows(lines, start, Math.Min(lines.Length, Math.Min(end + 5, start + linesPerPage)), firstDifference, end));
                return panel;
            }
        }

        void ShowReference()
        {
            var references = new StackPanel { Padding = new(8), Spacing = 5 };
            var node = _session.Realization.Model.Nodes.TryGetValue(selected, out var hit) ? hit.Element : null;
            var descriptor = node is null ? null : _registry.Get(node.TypeId);
            references.AddChild(Label("The partial class describes the window. InitializeComponent constructs the controls, assigns typed properties, and attaches child objects through the registered slots."));
            references.AddChild(Label("Add application behavior in your handwritten partial class, model, commands, or startup. Build and Run are separate actions."));
            if (descriptor is not null)
            {
                references.AddChild(Label(descriptor.RuntimeType.FullName!));
                foreach (var property in descriptor.Properties.Where(property => node!.Properties.ContainsKey(property.Id)))
                {
                    var api = property.Property;
                    var field = api.OwnerType.GetField(api.Name + "Property",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.FlattenHierarchy);
                    string member = field is not null && ReferenceEquals(field.GetValue(null), api) ? $"{field.DeclaringType!.FullName}.{field.Name}" :
                        $"{api.OwnerType.FullName} registered property {api.Name}";
                    references.AddChild(Label($"{property.DisplayName} · {member} · {api.ValueType.Name}"));
                }
            }
            var events = descriptor?.Events ?? _registry.WindowEvents;
            var handlers = node?.EventHandlers ?? current.Window.EventHandlers;
            foreach (var entry in events.Where(value => value.HandlerEventArgsType is not null))
            {
                string handler = CSharpFormGenerator.Identifier(handlers.GetValueOrDefault(entry.Id) ?? "On" +
                    string.Concat(entry.DisplayName.Where(char.IsLetterOrDigit)));
                references.AddChild(Label($"{entry.DisplayName} · private void {handler}(object? sender, {ValueCodec.TypeName(entry.HandlerEventArgsType!)} e)"));
            }
            foreach (var binding in current.Features.Bindings.Where(value => value.TargetId == selected))
            {
                references.AddChild(Label($"Binding · {binding.SourceId} → {binding.PropertyId} · {binding.Mode} · {binding.UpdateTrigger}"));
            }
            foreach (var command in current.Features.Commands.Where(value => value.TargetId == selected))
            {
                references.AddChild(Label($"Command · {command.CommandId} · register the command in ApplicationHost.Commands"));
            }
            content.Child = new ScrollViewer { Content = references, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            range.Text = "ProjectPD API references for the selected element";
        }
    }

    private StackPanel CodeRows(string[] lines, int first, int end, int markStart, int markEnd)
    {
        var rows = new StackPanel();
        var format = new TextFormat(new FontDescription(_appearance.Text.Fonts.Families.Contains("Consolas") ? "Consolas" :
            _appearance.Text.DefaultFormat.Font.Family, 13), direction: TextDirection.LeftToRight, alignment: TextAlignment.Left);
        var colors = _preferences.Dark ? new[] { new SolidBrush(new(127, 184, 241)), new SolidBrush(new(153, 197, 155)),
            new SolidBrush(new(216, 166, 131)), new SolidBrush(new(195, 162, 230)) } :
            [new SolidBrush(new(11, 73, 149)), new SolidBrush(new(47, 109, 64)), new SolidBrush(new(153, 68, 26)), new SolidBrush(new(108, 52, 136))];
        for (int index = first; index < end; index++)
        {
            string line = lines[index];
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 19 };
            row.AddChild(new TextBlock { Text = (index + 1).ToString(), Width = 56, TextFormat = format });
            int offset = 0;
            foreach (Match match in SourceTokens().Matches(line))
            {
                if (match.Index > offset) { Run(line[offset..match.Index], null); }
                int kind = match.Groups[1].Success ? 1 : match.Groups[2].Success ? 2 : match.Groups[3].Success ? 3 : 0;
                Run(match.Value, colors[kind]);
                offset = match.Index + match.Length;
            }
            if (offset < line.Length) { Run(line[offset..], null); }
            rows.AddChild(index >= markStart && index <= markEnd ? new Border { Child = row, Background = new SolidBrush(
                _preferences.Dark ? new(43, 62, 85) : new(221, 236, 253)) } : row);

            void Run(string text, DrawingBrush? foreground)
            {
                var token = new TextBlock { Text = text, TextFormat = format };
                if (foreground is not null) { token.Foreground = foreground; }
                row.AddChild(token);
            }
        }
        return rows;
    }

    [GeneratedRegex("(//.*|/\\*.*?\\*/)|(\"(?:\\\\.|[^\"\\\\])*\"|'(?:\\\\.|[^'\\\\])*')|(\\b[0-9]+(?:\\.[0-9]+)?(?:[Ee][+-]?[0-9]+)?[dDfFmMlLuU]*\\b)|\\b(?:using|namespace|new|global|class|partial|private|public|internal|readonly|static|return|bool|int|double|string|void|var|null|true|false|if|throw|this|typeof)\\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex SourceTokens();

    [GeneratedRegex(@"^(.*?)\((\d+),(\d+)\):\s*(error|warning)\s+([A-Z]+\d+):\s*(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex CompilerLine();

    private void ShowBuildResults(string output)
    {
        var diagnostics = output.ReplaceLineEndings("\n").Split('\n').Select(line => CompilerLine().Match(line.Trim()))
            .Where(match => match.Success).Select(match => $"{match.Groups[4]} {match.Groups[5]} · {match.Groups[1]}     " +
                $"line {match.Groups[2]}, column {match.Groups[3]}\n{match.Groups[6]}").Distinct(StringComparer.Ordinal).ToArray();
        if (diagnostics.Length == 0) { ShowText("Build results", output); return; }
        var panel = new DockPanel();
        var list = new ListBox { Items = [.. diagnostics.Select((item, index) => new SelectionItem(item.Split('\n')[0], $"Diagnostic {index + 1}"))],
            SelectedIndex = 0, Height = 168, AccessibleName = "Compiler diagnostics" };
        var text = new TextBox { IsMultiline = true, IsReadOnly = true, Text = diagnostics[0], AccessibleName = "Selected diagnostic" };
        list.SelectionChanged += (_, edit) => { if (edit.NewValue >= 0) { text.Text = diagnostics[edit.NewValue]; } };
        Dock(panel, DockSide.Top, list);
        panel.AddChild(text);
        ShowPanel("Build diagnostics", new(960, 510), panel,
            ("Copy full build output", () => Report(Root.Clipboard?.TryWriteText(output) == true ? "Copied build output." : "Clipboard unavailable.")),
            ("Close", null));
    }
}
