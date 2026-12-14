using System.Globalization;
using Avalonia.Controls;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    internal async Task Structure()
    {
        if (_project is not { } project || !Designing || _cancelResourceDraft != null) { return; }
        var dialog = Dialog("Application structure · " + project.Manifest.Name, out var body);
        dialog.Width = 935;
        var feedback = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var map = new StackPanel { Spacing = 7 };
        var editor = new StackPanel { Spacing = 8 };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("320,16,*") };
        Add(grid, map, 0, 0);
        Add(grid, editor, 2, 0);
        var name = new TextBox { PlaceholderText = "New C# class name", Width = 190 };
        bool resources = false;
        body.Children.Add(new WrapPanel { ItemSpacing = 5, LineSpacing = 5, Children =
        {
            name, ActionButton("+ Window", () => Create(DesignViewKind.Window)),
            ActionButton("+ Page", () => Create(DesignViewKind.Page)),
            ActionButton("+ Component", () => Create(DesignViewKind.Component)),
            ActionButton("Copy design as component", () => Create(DesignViewKind.Component, true)),
            ActionButton("Done", dialog.Close)
        } });
        body.Children.Add(feedback);
        body.Children.Add(grid);
        name.TextChanged += (_, _) => feedback.Text = "";
        Render();
        await dialog.ShowDialog(this);
        if (resources) { await OpenResourceManager(); }

        void Attempt(Action action)
        {
            try { action(); Render(); feedback.Text = "Applied. Save the project to keep your changes."; }
            catch (Exception e) when (Recoverable(e)) { feedback.Text = e.GetBaseException().Message; }
        }

        void Create(DesignViewKind kind, bool copy = false) => Attempt(() =>
        {
            string type = name.Text?.Trim() ?? "";
            SyncProject(project);
            if (!DesignValues.IsIdentifier(type)) { throw new ArgumentException(DesignValues.IdentifierError(type)); }
            if (project.Documents.Values.Any(d => d.Window.Name.Equals(type, StringComparison.OrdinalIgnoreCase)))
            { throw new ArgumentException("A design already uses this C# class name."); }
            var doc = NewDocument(type);
            if (copy)
            {
                var source = _session.Document;
                doc = source with
                {
                    Id = doc.Id, Window = doc.Window with { Content = source.Window.Content, ClientSize = source.Window.ClientSize },
                    Features = source.Features with { CaptionButtons = [], StartupPlacement = default, IconResourceId = null }
                };
            }
            var form = new DesignProjectForm(doc.Id, type, $"Forms/{doc.Id:N}.pdform") { ViewKind = kind };
            var old = project.Manifest;
            var candidate = old with { Forms = old.Forms.Add(form) };
            if (copy)
            {
                candidate = candidate with
                {
                    Navigation = candidate.Navigation.AddRange(old.Navigation.Where(n => n.SourceFormId == _session.Document.Id &&
                        n.Action is not (DesignNavigationAction.OpenWindow or DesignNavigationAction.CloseWindow))
                        .Select(n => n with { SourceFormId = doc.Id })),
                    Components = candidate.Components.AddRange(old.Components.Where(c => c.FormId == _session.Document.Id)
                        .Select(c => c with { FormId = doc.Id }))
                };
            }
            var docs = new Dictionary<Guid, DesignDocument>(project.Documents) { [doc.Id] = doc };
            _ = new CSharpApplicationGenerator(_registry).Generate(candidate, docs, project.Library);
            project.Documents.Add(doc.Id, doc);
            project.Hashes.Add(doc.Id, null);
            project.Manifest = candidate;
            try { SwitchForm(doc.Id); }
            catch
            {
                project.Manifest = old;
                project.Documents.Remove(doc.Id);
                project.Hashes.Remove(doc.Id);
                throw;
            }
            _projectDirty = true;
            RefreshForms();
            MarkActive(doc.Id);
            _refreshing = true;
            _forms.SelectedItem = form;
            _refreshing = false;
            name.Text = "";
        });

        void Render()
        {
            SyncProject(project);
            map.Children.Clear();
            editor.Children.Clear();
            var p = project.Manifest;
            Guid id = _session.Document.Id;
            var current = p.Forms.Single(f => f.FormId == id);
            string Title(Guid key) => p.Forms.Single(f => f.FormId == key).DisplayName;
            Button Link(Guid key, string text) => ActionButton(text, () => { SwitchForm(key); Render(); });
            map.Children.Add(Heading("Application · " + p.Name));
            foreach (var group in p.Forms.GroupBy(f => f.ViewKind).OrderBy(g => g.Key))
            {
                map.Children.Add(Heading(group.Key == DesignViewKind.Component ? "Component library" : group.Key + "s"));
                foreach (var f in group)
                {
                    var line = new WrapPanel { ItemSpacing = 4, LineSpacing = 3 };
                    line.Children.Add(Link(f.FormId, (id == f.FormId ? "▸ " : "") + (p.StartupFormId == f.FormId ? "Startup · " : "") + f.DisplayName));
                    if (f.OwnerFormId is Guid owner) { line.Children.Add(Link(owner, f.WindowKind + " → " + Title(owner))); }
                    foreach (var dest in p.Navigation.Where(n => n.SourceFormId == f.FormId && n.DestinationId != null).Select(n => n.DestinationId!.Value).Distinct())
                    { line.Children.Add(Link(dest, "→ " + Title(dest))); }
                    foreach (var c in p.Components.Where(c => c.FormId == f.FormId).GroupBy(c => c.DefinitionId))
                    { line.Children.Add(Link(c.Key, $"◇ {Title(c.Key)} ×{c.Count()}")); }
                    map.Children.Add(line);
                }
            }
            map.Children.Add(ActionButton("Shared resources…", () => { resources = true; dialog.Close(); }));
            if (project.Library is { } lib)
            {
                foreach (var r in lib.ResourceLibrary.Values.OrderBy(r => r.Name))
                {
                    map.Children.Add(new TextBlock { Text = $"{r.Name} · {r.Kind}" });
                    foreach (var d in project.Documents.Values.Where(d => d.Features.SharedResourceIds.Contains(r.Id)))
                    { map.Children.Add(Link(d.Id, "    ↳ " + Title(d.Id))); }
                }
            }
            editor.Children.Add(Heading(current.DisplayName + " · " + _session.Document.Window.Name));
            editor.Children.Add(ActionButton("Design this " + current.ViewKind, dialog.Close));
            ComboBox Choice<T>(string label, T[] values, T selected)
            {
                var box = new ComboBox { ItemsSource = values, SelectedItem = selected, MinWidth = 160, MaxWidth = 310 };
                editor.Children.Add(new WrapPanel { ItemSpacing = 8, Children = { Heading(label), box } });
                return box;
            }
            TextBox Input(string label, string? value)
            {
                var box = new TextBox { Text = value, PlaceholderText = label };
                editor.Children.Add(box);
                return box;
            }
            ComboBox OptionsFor(string label, (Guid Id, string Name)[] choices, Guid? selected)
            {
                var result = Choice(label, choices.Select(c => c.Name).ToArray(), "");
                result.SelectedIndex = Math.Max(0, Array.FindIndex(choices, c => c.Id == selected));
                result.Tag = choices;
                return result;
            }
            Guid? Value(ComboBox box)
            {
                if (box.SelectedIndex < 0) { return null; }
                var choices = ((Guid Id, string Name)[])box.Tag!;
                Guid key = choices[box.SelectedIndex].Id;
                return key == Guid.Empty ? null : key;
            }
            void Select(ComboBox box, Guid? key)
            {
                var choices = ((Guid Id, string Name)[])box.Tag!;
                box.SelectedIndex = Array.FindIndex(choices, c => c.Id == (key ?? Guid.Empty));
            }
            void Commit(DesignProjectDocument candidate) => Attempt(() => ChangeStructure(candidate));
            if (current.ViewKind == DesignViewKind.Window)
            {
                bool CanOwn(DesignProjectForm possible)
                {
                    if (possible.ViewKind != DesignViewKind.Window) { return false; }
                    while (possible.FormId != id)
                    {
                        if (possible.OwnerFormId is not Guid parent) { return true; }
                        possible = p.Forms.Single(f => f.FormId == parent);
                    }
                    return false;
                }
                var owners = p.Forms.Where(CanOwn).ToArray();
                bool fixedRole = id == p.StartupFormId || owners.Length == 0;
                var role = Choice("Window type", fixedRole ? [DesignWindowKind.Independent] : Enum.GetValues<DesignWindowKind>(), current.WindowKind);
                role.IsEnabled = !fixedRole;
                var owner = OptionsFor("Owner", [(Guid.Empty, "None"), .. owners
                    .Select(f => (f.FormId, f.DisplayName))], current.OwnerFormId);
                var startup = new CheckBox { Content = "Make startup window", IsChecked = p.StartupFormId == id };
                editor.Children.Add(startup);
                var shutdown = Choice("Shutdown", Enum.GetValues<DesignShutdownPolicy>(), p.ShutdownPolicy);
                var start = Input("Optional application startup method", p.StartupHandler);
                var exit = Input("Optional application exit method", p.ExitHandler);
                var applyWindow = ActionButton("Apply window and application", () =>
                {
                    var kind = (DesignWindowKind)role.SelectedItem!;
                    Commit(p with
                    {
                        Forms = p.Forms.Replace(current, current with { WindowKind = kind, OwnerFormId = kind == DesignWindowKind.Independent ? null : Value(owner) }),
                        StartupFormId = startup.IsChecked == true ? id : p.StartupFormId,
                        ShutdownPolicy = (DesignShutdownPolicy)shutdown.SelectedItem!,
                        StartupHandler = Clean(start), ExitHandler = Clean(exit)
                    });
                });
                editor.Children.Add(applyWindow);
                void UpdateRole()
                {
                    bool independent = role.SelectedItem is DesignWindowKind.Independent;
                    owner.IsEnabled = !independent;
                    startup.IsEnabled = independent && p.StartupFormId != id;
                    if (!independent) { startup.IsChecked = false; }
                    var issue = new[] { Clean(start), Clean(exit) }.FirstOrDefault(s => s != null && !DesignValues.IsIdentifier(s));
                    Guid? parent = Value(owner);
                    string error = issue != null ? DesignValues.IdentifierError(issue) :
                        !independent && parent == null ? "Select an owner for this window." :
                        !independent && p.Navigation.Any(n => n.DestinationId == id && n.SourceFormId != parent)
                            ? "Disconnect opening actions from other owners first." : "";
                    applyWindow.IsEnabled = error.Length == 0;
                    feedback.Text = error;
                }
                role.SelectionChanged += (_, _) => UpdateRole();
                owner.SelectionChanged += (_, _) => UpdateRole();
                start.TextChanged += (_, _) => UpdateRole();
                exit.TextChanged += (_, _) => UpdateRole();
                UpdateRole();
                var features = _session.Document.Features;
                var placement = Choice("Startup position", Enum.GetValues<WindowStartupPlacement>(), features.StartupPlacement);
                editor.Children.Add(ActionButton("Apply position", () => Attempt(() => SetFeatures(features with
                    { StartupPlacement = (WindowStartupPlacement)placement.SelectedItem! }))));
                editor.Children.Add(ActionButton("Size, title, chrome and events in Inspector", () =>
                { _session.TrySelect([_session.Document.Window.Id]); ShowPane("inspector"); dialog.Close(); }));
            }
            if (current.ViewKind == DesignViewKind.Page)
            {
                var lifetime = Choice("Keep page", Enum.GetValues<DesignInstanceLifetime>(), current.Lifetime);
                editor.Children.Add(ActionButton("Apply page lifetime", () => Commit(p with
                    { Forms = p.Forms.Replace(current, current with { Lifetime = (DesignInstanceLifetime)lifetime.SelectedItem! }) })));
            }
            if (current.ViewKind == DesignViewKind.Component)
            {
                foreach (var use in p.Components.Where(c => c.DefinitionId == id))
                { editor.Children.Add(Link(use.FormId, $"Used by {Title(use.FormId)} · {use.HostId.ToString("N")[..6]}")); }
            }
            var elements = _session.Realization.Model.Nodes.Values.Select(n => n.Element).ToArray();
            string Label(DesignElement e) => (e.Name ?? _registry.Get(e.TypeId).DisplayName) + " · " + e.Id.ToString("N")[..6];
            Guid selected = _session.SelectedIds.FirstOrDefault();
            if (current.ViewKind == DesignViewKind.Component)
            {
                if (_session.Document.Window.Content?.Metadata.GetValueOrDefault("studio.libraryVersion") is string version)
                { editor.Children.Add(Heading("Imported from library " + version)); }
                editor.Children.Add(Heading("Instance properties"));
                foreach (var field in elements)
                {
                    string? property = ComponentFields.Property(_session.Document, field, includePrivate: true);
                    if (property == null) { continue; }
                    var alias = field.Metadata.GetValueOrDefault(ComponentFields.Declaration);
                    var expose = new CheckBox { Content = Label(field) + " · " + property, IsChecked = alias != "-" };
                    var input = new TextBox { PlaceholderText = "Optional property name", Text = alias == "-" ? "" : alias, Width = 200 };
                    input.IsEnabled = expose.IsChecked == true;
                    expose.IsCheckedChanged += (_, _) => input.IsEnabled = expose.IsChecked == true;
                    var save = ActionButton("Apply", () => Attempt(() =>
                    {
                        string? name = expose.IsChecked == true ? Clean(input) : "-";
                        if (name != null && expose.IsChecked == true)
                        {
                            if (!DesignValues.IsIdentifier(name)) { throw new ArgumentException(DesignValues.IdentifierError(name)); }
                            if (elements.Any(e => e.Id != field.Id && (e.Metadata.GetValueOrDefault(ComponentFields.Declaration) ?? e.Name) == name))
                            { throw new ArgumentException("Another component property uses this name."); }
                        }
                        if (!_session.TryApply(new DesignEdit.SetMetadata(field.Id, ComponentFields.Declaration, name), out var error))
                        { throw new InvalidOperationException(error); }
                    }));
                    editor.Children.Add(new WrapPanel { ItemSpacing = 6, Children = { expose, input, save } });
                }
            }
            var triggers = elements.Where(e => e.TypeId is "pd.button" or "pd.menu-item").ToArray();
            var hosts = elements.Where(e => e.TypeId is "pd.border" or "pd.tab-control" && e.Children.IsEmpty).ToArray();
            editor.Children.Add(Heading("Navigation and window actions"));
            foreach (var n in p.Navigation.Where(n => n.SourceFormId == id))
            {
                editor.Children.Add(ActionButton($"Disconnect {Label(elements.First(e => e.Id == n.TriggerId))} · {n.Action} {n.Command}",
                    () => Commit(p with { Navigation = p.Navigation.Remove(n) })));
            }
            if (triggers.Length > 0)
            {
                var trigger = OptionsFor("Trigger", [.. triggers.Select(e => (e.Id, Label(e)))], selected);
                var action = Choice("Action", Enum.GetValues<DesignNavigationAction>().Where(a =>
                    current.ViewKind == DesignViewKind.Window || a is not (DesignNavigationAction.OpenWindow or DesignNavigationAction.CloseWindow)).ToArray(), DesignNavigationAction.Navigate);
                var destination = OptionsFor("Destination", [.. p.Forms.Where(f => f.ViewKind != DesignViewKind.Component)
                    .OrderByDescending(f => f.ViewKind).Select(f => (f.FormId, f.DisplayName))], null);
                var host = OptionsFor("Page host", [.. hosts.Select(e => (e.Id, Label(e)))], null);
                var effect = Choice("Transition", Enum.GetValues<DesignNavigationTransition>(), DesignNavigationTransition.None);
                var duration = Input("Transition duration in ms", "200");
                var share = new CheckBox { Content = "Share source DataContext" };
                editor.Children.Add(share);
                var command = Input("Command name (required for ApplicationCommand)", null);
                void UpdateAction()
                {
                    var kind = (DesignNavigationAction)action.SelectedItem!;
                    bool page = kind is DesignNavigationAction.Navigate or DesignNavigationAction.Back or DesignNavigationAction.Forward;
                    destination.IsEnabled = share.IsEnabled = kind is DesignNavigationAction.Navigate or DesignNavigationAction.OpenWindow;
                    host.IsEnabled = effect.IsEnabled = duration.IsEnabled = page;
                    var choices = p.Forms.Where(f => page ? f.ViewKind == DesignViewKind.Page :
                        f.ViewKind == DesignViewKind.Window && (f.OwnerFormId == null || f.OwnerFormId == id))
                        .Select(f => (f.FormId, f.DisplayName)).ToArray();
                    destination.Tag = choices;
                    destination.ItemsSource = choices.Select(c => c.DisplayName).ToArray();
                    destination.SelectedIndex = choices.Length == 0 ? -1 : 0;
                }
                action.SelectionChanged += (_, _) => UpdateAction();
                UpdateAction();
                void LoadRoute()
                {
                    var route = p.Navigation.FirstOrDefault(n => n.SourceFormId == id && n.TriggerId == Value(trigger));
                    action.SelectedItem = route?.Action ?? DesignNavigationAction.Navigate;
                    if (route?.DestinationId != null) { Select(destination, route.DestinationId); }
                    if (route?.HostId != null) { Select(host, route.HostId); }
                    effect.SelectedItem = route?.Transition ?? DesignNavigationTransition.None;
                    duration.Text = (route?.DurationMilliseconds ?? 200).ToString("R", CultureInfo.InvariantCulture);
                    share.IsChecked = route?.ShareDataContext == true;
                    command.Text = route?.Command;
                }
                command.TextChanged += (_, _) => feedback.Text = "";
                trigger.SelectionChanged += (_, _) => LoadRoute();
                LoadRoute();
                var reusable = p.Navigation.Where(n => n.Action == DesignNavigationAction.ApplicationCommand)
                    .Select(n => n.Command!).Distinct().Order().ToArray();
                if (reusable.Length > 0)
                {
                    var reuse = Choice("Application commands", reusable, "");
                    reuse.SelectionChanged += (_, _) =>
                    {
                        if (reuse.SelectedItem is string value) { command.Text = value; action.SelectedItem = DesignNavigationAction.ApplicationCommand; }
                    };
                }
                editor.Children.Add(ActionButton("Connect or replace action", () =>
                {
                    if (Clean(command) is string cmd && !DesignValues.IsIdentifier(cmd)) { feedback.Text = DesignValues.IdentifierError(cmd); return; }
                    if (!TryNumber(duration.IsEnabled ? duration.Text : "200", out var time)) { feedback.Text = "Enter a duration in milliseconds."; return; }
                    var kind = (DesignNavigationAction)action.SelectedItem!;
                    bool opens = kind is DesignNavigationAction.Navigate or DesignNavigationAction.OpenWindow;
                    bool page = kind is DesignNavigationAction.Navigate or DesignNavigationAction.Back or DesignNavigationAction.Forward;
                    var link = new DesignNavigation(id, Value(trigger)!.Value, kind, opens ? Value(destination) : null, page ? Value(host) : null,
                        page ? (DesignNavigationTransition)effect.SelectedItem! : DesignNavigationTransition.None, time, opens && share.IsChecked == true, Clean(command));
                    Commit(p with { Navigation = p.Navigation.RemoveAll(n => n.SourceFormId == id && n.TriggerId == link.TriggerId).Add(link) });
                }));
                if (current.ViewKind == DesignViewKind.Window)
                {
                    var caption = Choice("Title bar action", new[] { "None", "Minimize", "ToggleMaximize", "Close" }, "None");
                    editor.Children.Add(ActionButton("Set caption action on trigger", () => Attempt(() =>
                    {
                        var features = _session.Document.Features;
                        var set = features.CaptionButtons.RemoveAll(c => c.TargetId == Value(trigger));
                        if (caption.SelectedIndex > 0) { set = set.Add(new(Value(trigger)!.Value, Enum.Parse<WindowCaptionAction>((string)caption.SelectedItem!))); }
                        SetFeatures(features with { CaptionButtons = set });
                    })));
                }
            }
            else { editor.Children.Add(Heading("Add a button or menu item to connect an action.")); }
            editor.Children.Add(Heading("Component instances"));
            foreach (var c in p.Components.Where(c => c.FormId == id))
            {
                editor.Children.Add(ActionButton($"Detach {Title(c.DefinitionId)} from {Label(elements.First(e => e.Id == c.HostId))}",
                    () => Commit(p with { Components = p.Components.Remove(c) })));
            }
            var definitions = p.Forms.Where(f => f.ViewKind == DesignViewKind.Component && f.FormId != id).ToArray();
            if (definitions.Length > 0 && hosts.Any(e => e.TypeId == "pd.border"))
            {
                var host = OptionsFor("Border", [.. hosts.Where(e => e.TypeId == "pd.border").Select(e => (e.Id, Label(e)))], selected);
                var definition = OptionsFor("Definition", [.. definitions.Select(f => (f.FormId, f.DisplayName))], null);
                var fields = new StackPanel { Spacing = 4 };
                var readers = new List<Func<DesignComponentOverride?>>();
                editor.Children.Add(new ScrollViewer { MaxHeight = 200, Content = fields });
                void Targets()
                {
                    readers.Clear();
                    fields.Children.Clear();
                    if (Value(definition) is not Guid key) { return; }
                    var instance = p.Components.FirstOrDefault(c => c.FormId == id && c.HostId == Value(host) && c.DefinitionId == key);
                    var values = instance?.Overrides.ToDictionary(o => o.TargetId) ?? [];
                    var doc = project.Documents[key];
                    void Visit(DesignElement e)
                    {
                        if (ComponentFields.Property(doc, e) is { } property)
                        {
                            var value = values.GetValueOrDefault(e.Id);
                            var use = new CheckBox { Content = "Override " + (e.Metadata.GetValueOrDefault(ComponentFields.Declaration) ?? Label(e)), IsChecked = value != null };
                            var row = new WrapPanel { ItemSpacing = 8, Children = { use } };
                            if (property == "value")
                            {
                                var input = new TextBox { Text = value?.Number?.ToString("R", CultureInfo.InvariantCulture), PlaceholderText = "Value", Width = 140 };
                                row.Children.Add(input);
                                readers.Add(() => use.IsChecked != true ? null : TryNumber(input.Text, out double x)
                                    ? new(e.Id) { Number = x } : throw new ArgumentException("Enter a finite component value."));
                            }
                            else if (property == "is-checked")
                            {
                                var toggle = new CheckBox { Content = "Checked", IsChecked = value?.IsChecked ?? false };
                                row.Children.Add(toggle);
                                readers.Add(() => use.IsChecked == true ? new(e.Id, IsChecked: toggle.IsChecked == true) : null);
                            }
                            else
                            {
                                var input = new TextBox { Text = value?.Text, PlaceholderText = "Instance text", Width = 200 };
                                row.Children.Add(input);
                                readers.Add(() => use.IsChecked == true ? new(e.Id, Text: input.Text ?? "") : null);
                            }
                            fields.Children.Add(row);
                        }
                        foreach (var child in e.Children) { Visit(child.Element); }
                    }
                    if (doc.Window.Content is { } root) { Visit(root); }
                }
                definition.SelectionChanged += (_, _) => Targets();
                void LoadInstance()
                {
                    var currentLink = p.Components.FirstOrDefault(c => c.FormId == id && c.HostId == Value(host));
                    if (currentLink != null) { Select(definition, currentLink.DefinitionId); }
                    Targets();
                }
                host.SelectionChanged += (_, _) => LoadInstance();
                LoadInstance();
                editor.Children.Add(ActionButton("Place or replace component", () => Attempt(() =>
                {
                    var link = new DesignComponentInstance(id, Value(host)!.Value, Value(definition)!.Value)
                    { Overrides = [.. readers.Select(read => read()).OfType<DesignComponentOverride>()] };
                    ChangeStructure(p with { Components = p.Components.RemoveAll(c => c.FormId == id && c.HostId == link.HostId).Add(link) });
                })));
            }
            else { editor.Children.Add(Heading("Add an empty Border and a component definition.")); }
        }

        void SetFeatures(DesignFormFeatures features)
        {
            if (!_session.TryApply(new DesignEdit.SetFormFeatures(features), out var error)) { throw new InvalidOperationException(error); }
        }
        static string? Clean(TextBox box) => string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim();
    }
}
