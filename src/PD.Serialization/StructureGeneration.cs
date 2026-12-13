using System.Text;
using PD.Designer;

namespace PD.Serialization.CSharp;

public sealed partial class CSharpApplicationGenerator
{
    private static void EmitStartup(StringBuilder source, DesignProjectDocument project, string window, string type)
    {
        if (!project.RequiresVersion2)
        {
            source.AppendLine($"    public static {window} CreateStartup() => new {type}();");
            return;
        }
        string mode = project.ShutdownPolicy switch
        {
            DesignShutdownPolicy.MainWindowClosed => "OnMainWindowClose",
            DesignShutdownPolicy.Explicit => "OnExplicitShutdown",
            _ => "OnLastWindowClose"
        };
        source.AppendLine($"    public static {window} CreateStartup()")
            .AppendLine("    {")
            .AppendLine("        if (global::Avalonia.Application.Current?.ApplicationLifetime is global::Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)")
            .AppendLine("        {")
            .AppendLine($"            desktop.ShutdownMode = global::Avalonia.Controls.ShutdownMode.{mode};");
        if (project.ExitHandler is { } exit) { source.AppendLine($"            desktop.Exit += (_, _) => @{exit}();"); }
        source.AppendLine("        }");
        if (project.StartupHandler is { } start) { source.AppendLine($"        @{start}();"); }
        source.AppendLine($"        return new {type}();").AppendLine("    }");
        foreach (var handler in new[] { project.StartupHandler, project.ExitHandler }.OfType<string>().Distinct())
        {
            source.AppendLine($"    static partial void @{handler}();");
        }
        foreach (var name in project.Navigation.Where(n => n.Action == DesignNavigationAction.ApplicationCommand)
                     .Select(n => n.Command!).Distinct().Order(StringComparer.Ordinal))
        {
            source.AppendLine($"    static partial void Execute{name}();")
                .AppendLine($"    internal static readonly global::System.Windows.Input.ICommand __{name} = new PageHistory.Command(() => Execute{name}());");
        }
    }
}

public sealed partial class CSharpFormGenerator
{
    private sealed partial class FormEmitter
    {
        private bool IsView => project != null && project.Forms.First(f => f.FormId == document.Id).ViewKind != DesignViewKind.Window;

        private void EmitStructure(SourceWriter output)
        {
            if (project == null || forms == null) { return; }
            string Factory(Guid id) => $"global::{ns}.ProjectForms.Create{forms[id].Window.Name}()";
            string history = $"global::{ns}.PageHistory";
            foreach (var field in project.Components.Where(c => c.DefinitionId == document.Id)
                         .SelectMany(c => c.Overrides).DistinctBy(f => f.TargetId).OrderBy(f => f.TargetId))
            {
                var id = field.TargetId;
                string type = field.Text != null ? "string" : field.Number != null ? "double" : "bool";
                string property = field.Text != null ? "Text" : field.Number != null ? "Value" : "IsChecked";
                string name = "__set" + id.ToString("N");
                _helpers.Add(name, $"internal global::System.Action<{type}> {name} = null!;");
                output.Line($"{name} = __value => {_byId[id].Variable}.{property} = __value;");
            }
            foreach (var c in project.Components.Where(c => c.FormId == document.Id).OrderBy(c => c.HostId))
            {
                var instance = Local("component");
                output.Line($"var {instance} = {Factory(c.DefinitionId)};");
                foreach (var field in c.Overrides.OrderBy(f => f.TargetId))
                {
                    string literal = field.Text != null ? ValueCodec.Quote(field.Text) :
                        field.Number is double number ? number.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "d" : field.IsChecked == true ? "true" : "false";
                    output.Line($"{instance}.__set{field.TargetId:N}({literal});");
                }
                output.Line($"{_byId[c.HostId].Variable}.Child = {instance};");
            }
            var routes = project.Navigation.Where(n => n.SourceFormId == document.Id).OrderBy(n => n.TriggerId).ToArray();
            var hosts = new Dictionary<Guid, string>();
            var commands = new Dictionary<string, string>();
            foreach (var route in routes)
            {
                string trigger = _byId[route.TriggerId].Variable;
                if (route.Action == DesignNavigationAction.ApplicationCommand)
                {
                    output.Line($"{trigger}.Command = global::{ns}.ProjectForms.__{route.Command};");
                    continue;
                }
                if (route.Command != null && commands.TryGetValue(route.Command, out var shared))
                {
                    output.Line($"{trigger}.Command = {shared};");
                    continue;
                }
                string action;
                if (route.HostId is Guid host)
                {
                    if (!hosts.TryGetValue(host, out string? variable))
                    {
                        variable = Local("navigation");
                        hosts.Add(host, variable);
                        output.Line($"var {variable} = new {history}({_byId[host].Variable});");
                    }
                    string duration = $"global::System.TimeSpan.FromMilliseconds({D(route.DurationMilliseconds)})";
                    string transition = route.Transition switch
                    {
                        DesignNavigationTransition.Fade => $"new global::Avalonia.Animation.CrossFade({duration})",
                        DesignNavigationTransition.Slide => $"new global::Avalonia.Animation.PageSlide({duration}, global::Avalonia.Animation.PageSlide.SlideAxis.Horizontal)",
                        _ => "null"
                    };
                    if (route.DestinationId is Guid destination)
                    {
                        var page = project.Forms.First(f => f.FormId == destination);
                        string persistent = page.Lifetime == DesignInstanceLifetime.Persistent ? "true" : "false";
                        string share = route.ShareDataContext ? "true" : "false";
                        action = $"{variable}.Navigate({ValueCodec.Quote(page.DisplayName)}, () => {Factory(destination)}, {persistent}, {share}, {transition})";
                    }
                    else { action = $"{variable}.Move({(route.Action == DesignNavigationAction.Back ? -1 : 1)}, {transition})"; }
                }
                else if (route.DestinationId is Guid id)
                {
                    var window = project.Forms.First(f => f.FormId == id);
                    string show = window.WindowKind switch
                    {
                        DesignWindowKind.Modal => "_ = __dialog.ShowDialog(this);",
                        DesignWindowKind.Owned => "__dialog.Show(this);",
                        _ => "__dialog.Show();"
                    };
                    string share = route.ShareDataContext ? "__dialog.DataContext = DataContext; " : "";
                    action = $"{{ var __dialog = new global::{ns}.{Id(forms[id].Window.Name)}(); {share}{show} }}";
                }
                else if (route.Action == DesignNavigationAction.Shutdown)
                {
                    action = "(global::Avalonia.Application.Current?.ApplicationLifetime as global::Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown()";
                }
                else { action = "Close()"; }
                string command = Local(route.Command ?? "navigate");
                output.Line($"var {command} = new {history}.Command(() => {action});");
                output.Line($"{trigger}.Command = {command};");
                if (route.Command != null) { commands.Add(route.Command, command); }
            }
        }
    }
}
