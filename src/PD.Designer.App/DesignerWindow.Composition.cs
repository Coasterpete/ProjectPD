using Avalonia.Controls;
using Avalonia.Animation;
using Avalonia.Media;
using PD.Serialization;
using System.Globalization;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private void ComposeProject(ApplicationProjectFiles.Project project, DesignDocument document, DesignRealization design,
        DesignDocument? library, bool preview)
    {
        var manifest = project.Manifest;
        if (!manifest.RequiresVersion2) { return; }
        SyncProject(project);
        var documents = new Dictionary<Guid, DesignDocument>(project.Documents) { [document.Id] = document };
        DesignProjectCodec.ValidateLinks(manifest, documents);
        var instances = manifest.Components.ToLookup(c => c.FormId);
        Populate(document.Id, design);

        Control Create(Guid id, DesignRealization parent, DesignComponentInstance? link = null, bool tab = false)
        {
            var child = DesignRealization.Build(documents[id], _registry, DesignerPreviewServices.Default, new(), library, editing: false);
            parent.Instances.Add(child);
            if (!tab && link == null && manifest.Forms.First(f => f.FormId == id).Lifetime == DesignInstanceLifetime.Transient)
            {
                child.Root.DetachedFromVisualTree += (_, _) =>
                {
                    if (parent.Instances.Remove(child)) { child.Dispose(); }
                };
            }
            child.Root.Width = child.Root.Height = double.NaN;
            Populate(id, child);
            if (link != null)
            {
                foreach (var value in link.Overrides)
                {
                    switch (child.Visuals[value.TargetId])
                    {
                        case TextBox input: input.Text = value.Text; break;
                        case TextBlock label: label.Text = value.Text; break;
                        case Avalonia.Controls.Primitives.RangeBase range: range.Value = value.Number!.Value; break;
                        case Avalonia.Controls.Primitives.ToggleButton check: check.IsChecked = value.IsChecked; break;
                    }
                }
            }
            return child.Root;
        }

        void Populate(Guid id, DesignRealization tree)
        {
            foreach (var link in instances[id])
            {
                ((Border)tree.Visuals[link.HostId]).Child = Create(link.DefinitionId, tree, link);
            }
            if (!preview) { return; }
            Dictionary<Guid, PageHistory> histories = [];
            foreach (var route in manifest.Navigation.Where(n => n.SourceFormId == id))
            {
                if (route.HostId is not Guid host) { continue; }
                if (!histories.TryGetValue(host, out var history))
                {
                    histories.Add(host, history = new(tree.Visuals[host]));
                    history.TabReplaced = content =>
                    {
                        var old = tree.Instances.FirstOrDefault(i => i.Root == content);
                        if (old != null) { tree.Instances.Remove(old); old.Dispose(); }
                    };
                }
                var command = new PageHistory.Command(() =>
                {
                    var duration = TimeSpan.FromMilliseconds(route.DurationMilliseconds);
                    IPageTransition? transition = route.Transition switch
                    {
                        DesignNavigationTransition.Fade => new CrossFade(duration),
                        DesignNavigationTransition.Slide => new PageSlide(duration, PageSlide.SlideAxis.Horizontal),
                        _ => null
                    };
                    if (route.DestinationId is Guid destination)
                    {
                        var page = manifest.Forms.First(f => f.FormId == destination);
                        history.Navigate(page.DisplayName, () => Create(destination, tree, tab: tree.Visuals[host] is TabControl),
                            page.Lifetime == DesignInstanceLifetime.Persistent, route.ShareDataContext, transition);
                    }
                    else { history.Move(route.Action == DesignNavigationAction.Back ? -1 : 1, transition); }
                });
                if (tree.Visuals[route.TriggerId] is Button button) { button.Command = command; }
                else { ((MenuItem)tree.Visuals[route.TriggerId]).Command = command; }
            }
        }
    }

    internal void ChangeStructure(DesignProjectDocument next)
    {
        var project = _project ?? throw new InvalidOperationException("Open a project first.");
        var before = project.Manifest;
        if (before == next) { return; }
        Publish(next);
        _projectHistory.Record(new("Edit structure", () => Publish(before), () => Publish(next)));
        RefreshToolbar();

        void Publish(DesignProjectDocument snapshot)
        {
            SyncProject(project);
            var old = project.Manifest;
            var members = snapshot.Forms.ToDictionary(f => f.FormId);
            var candidate = snapshot with
            {
                // Creation and import are additive, outside structure history. A snapshot
                // predating a member has no authority over that member's outgoing links.
                Forms = [.. old.Forms.Select(f => members.GetValueOrDefault(f.FormId, f))],
                Components = snapshot.Components.AddRange(old.Components.Where(c => !members.ContainsKey(c.FormId))),
                Navigation = snapshot.Navigation.AddRange(old.Navigation.Where(n => !members.ContainsKey(n.SourceFormId))),
                Generation = old.Generation, Namespace = old.Namespace, SharedLibraryPath = old.SharedLibraryPath
            };
            DesignProjectCodec.ValidateLinks(candidate, project.Documents);
            using var check = new MemoryStream();
            new DesignProjectCodec().Write(check, candidate);
            var staged = new List<(DesignerSession Session, DesignRealization Design)>();
            project.Manifest = candidate;
            try
            {
                foreach (var tab in _projectTabs.Values)
                { staged.Add((tab.Session, tab.Session.PrepareSharedLibrary(project.Library))); }
            }
            catch
            {
                project.Manifest = old;
                foreach (var item in staged) { item.Design.Dispose(); }
                throw;
            }
            foreach (var item in staged) { item.Session.InstallSharedLibrary(project.Library, item.Design); }
            _projectDirty = true;
            RefreshForms();
            SwitchForm(_session.Document.Id);
            foreach (var item in staged)
            {
                try { item.Session.PublishSharedLibrary(); }
                catch (Exception error) { Report($"Structure installed. Observer failed: {error.Message}"); }
            }
            Refresh();
        }
    }

    private async Task SizePreview()
    {
        var dialog = Dialog("Responsive preview", out var panel);
        dialog.Width = 1000;
        var size = _session.Document.Window.ClientSize;
        var width = new TextBox { Text = size.Width.ToString("R", CultureInfo.InvariantCulture), Width = 100 };
        var height = new TextBox { Text = size.Height.ToString("R", CultureInfo.InvariantCulture), Width = 100 };
        var scale = new ComboBox { ItemsSource = new[] { "75%", "100%", "125%", "150%", "175%", "200%" }, SelectedIndex = 1 };
        using var tree = _session.BuildPreview();
        tree.ShowWindowBackground();
        var sample = new LayoutTransformControl { Child = tree.Root };
        var message = new TextBlock();
        void Update()
        {
            if (!TryNumber(width.Text, out double w) || !TryNumber(height.Text, out double h) ||
                w is <= 0 or > 32768 || h is <= 0 or > 32768) { message.Text = "Enter dimensions from 0 to 32768 DIPs, excluding zero."; return; }
            var factor = .75 + .25 * scale.SelectedIndex;
            tree.Root.Width = w;
            tree.Root.Height = h;
            double zoom = factor / (RenderScaling * _interaction.Scale);
            sample.LayoutTransform = new ScaleTransform(zoom, zoom);
            message.Text = $"Simulated {factor * 96} DPI · actual Windows scale {RenderScaling:P0}";
        }
        panel.Children.Add(new WrapPanel { ItemSpacing = 8, Children = { Heading("Width"), width, Heading("Height"), height,
            scale, ActionButton("Resize", Update), ActionButton("Close", dialog.Close) } });
        panel.Children.Add(message);
        panel.Children.Add(new ScrollViewer { Content = sample, Height = 490, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        scale.SelectionChanged += (_, _) => Update();
        Update();
        await dialog.ShowDialog(this);
    }
}
