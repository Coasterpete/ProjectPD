namespace PD.Serialization;

// Compiled for Studio preview and embedded in generated project source.
internal sealed class PageHistory
{
    private sealed record Entry(string Name, global::System.Func<global::Avalonia.Controls.Control> Create);
    private readonly global::System.Collections.Generic.List<Entry> _history = new();
    private readonly global::System.Collections.Generic.Dictionary<string, global::Avalonia.Controls.Control> _cache = new();
    private readonly global::Avalonia.Controls.TransitioningContentControl? _content;
    private readonly global::Avalonia.Controls.TabControl? _tabs;
    private int _index = -1;
    internal global::System.Action<global::Avalonia.Controls.Control>? TabReplaced { get; set; }

    internal PageHistory(global::Avalonia.Controls.Control host)
    {
        if (host is global::Avalonia.Controls.Border border)
        {
            border.Child = _content = new global::Avalonia.Controls.TransitioningContentControl
            {
                HorizontalContentAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch,
                VerticalContentAlignment = global::Avalonia.Layout.VerticalAlignment.Stretch
            };
        }
        else
        {
            _tabs = (global::Avalonia.Controls.TabControl)host;
            _tabs.SelectionChanged += (_, e) =>
            {
                if (e.Source == _tabs && _tabs.SelectedIndex >= 0) { _index = _tabs.SelectedIndex; }
            };
        }
    }

    internal void Navigate(string name, global::System.Func<global::Avalonia.Controls.Control> create,
        bool persistent, bool share, global::Avalonia.Animation.IPageTransition? transition)
    {
        global::Avalonia.Controls.Control Create()
        {
            if (persistent && _cache.TryGetValue(name, out var cached)) { return cached; }
            var page = create();
            if (!share && !page.IsSet(global::Avalonia.StyledElement.DataContextProperty)) { page.DataContext = null; }
            if (persistent) { _cache.Add(name, page); }
            return page;
        }
        if (_tabs != null)
        {
            int existing = _history.FindIndex(entry => entry.Name == name);
            if (existing >= 0)
            {
                if (!persistent)
                {
                    var tabItem = (global::Avalonia.Controls.TabItem)_tabs.Items[existing]!;
                    var previous = tabItem.Content;
                    tabItem.Content = Create();
                    if (previous is global::Avalonia.Controls.Control old) { TabReplaced?.Invoke(old); }
                }
                _tabs.SelectedIndex = existing;
                return;
            }
            var tab = new global::Avalonia.Controls.TabItem { Header = name, Content = Create() };
            _history.Add(new(name, Create));
            _tabs.Items.Add(tab);
            _tabs.SelectedIndex = _history.Count - 1;
            return;
        }
        var next = Create();
        _history.RemoveRange(_index + 1, _history.Count - _index - 1);
        _history.Add(new(name, Create));
        _index++;
        _content!.PageTransition = transition;
        _content.Content = next;
    }

    internal void Move(int direction, global::Avalonia.Animation.IPageTransition? transition)
    {
        int next = _index + direction;
        if (next < 0 || next >= _history.Count) { return; }
        if (_tabs != null) { _tabs.SelectedIndex = next; }
        else
        {
            var page = _history[next].Create();
            _content!.PageTransition = transition;
            _content.Content = page;
        }
        _index = next;
    }

    internal sealed class Command(global::System.Action run) : global::System.Windows.Input.ICommand
    {
        public event global::System.EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => run();
    }
}
