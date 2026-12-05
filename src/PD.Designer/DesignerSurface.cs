using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Themes;

namespace PD.Designer;

public enum DesignerMode { Design, Preview }
public readonly record struct DesignerView(double Zoom, Vector2D Pan);

/// <summary>A Design-mode request to open an element's authoring commands, anchored at a surface-local point.</summary>
internal sealed class DesignerActivation(Guid elementId, Point2D surfacePoint, bool placeholder) : EventArgs
{
    internal Guid ElementId { get; } = elementId;
    internal Point2D SurfacePoint { get; } = surfacePoint;
    internal bool Placeholder { get; } = placeholder;
    /// <summary>Set when a handler accepts a double-click. An unhandled double-click begins an ordinary move gesture.</summary>
    internal bool Handled { get; set; }
}

public sealed record DesignerSurfaceOptions(
    ColorRgba32 Background, bool ShowGrid = true, bool SnapToGrid = true,
    bool SnapToAlignment = true, double GridSpacing = 8, double AlignmentThresholdPixels = 6);

public sealed partial class DesignerSurface : LayoutElement
{
    private const double MinimumZoom = 0.125;
    private const double MaximumZoom = 8;
    private readonly DesignerSession _session;
    private readonly Adornments _adornments;
    private LayoutElement _layer;
    private PreviewMount? _preview;
    private Visual? _previousFocus;
    private long _revision;
    private DesignerView _view = new(1, new(24, 24));
    private DesignerSurfaceOptions _options = new(new(249, 249, 251));
    private double _displayScale = 1;
    private double _interfaceScale = 1;
    private DesignerAdornments _adornmentPalette = new();
    private DrawingBrush? _artboardPaint;
    internal ControlTextServices? AdornmentText { get; set; }

    internal void SetAdornments(DesignerAdornments palette, DrawingBrush? artboardPaint)
    {
        _adornmentPalette = palette;
        _artboardPaint = artboardPaint;
        InvalidateRender();
        _layer.InvalidateRender();
        _adornments.InvalidateRender();
    }

    internal double InterfaceScale
    {
        get => _interfaceScale;
        set
        {
            if (!double.IsFinite(value) || value is < 0.75 or > 2) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (_interfaceScale == value) { return; }
            CancelGesture();
            _interfaceScale = value;
            _layer.LocalTransform = Camera;
            InvalidateRender();
            _layer.InvalidateRender();
            _adornments.InvalidateRender();
        }
    }

    private double LocalZoom => _view.Zoom / _interfaceScale;
    internal DesignerInteractionOptions InteractionOptions { get; set; } = new();
    internal bool UseDesignerKeymap { get; set; }
    private double HandleExtent => UseDesignerKeymap ? HandleSize / (_displayScale * _interfaceScale) : HandleSize;

    internal void CenterView(double zoom)
    {
        Size2D size = _session.Realization.Snapshot.ViewportSize;
        double local = zoom / _interfaceScale;
        View = new(zoom, new((_surfaceSize.Width - size.Width * local) / 2, (_surfaceSize.Height - size.Height * local) / 2));
    }

    internal bool FitSelection()
    {
        var realization = _session.Realization;
        var areas = _session.SelectedIds.Select(id => realization.Visuals.GetValueOrDefault(id))
            .Where(visual => visual is not null)
            .Select(visual => realization.Snapshot.TryGetPlacement(visual!, out var placement) && placement.IsVisible
                ? realization.Snapshot.GetClippedBounds(visual!, placement.LocalBounds) : default)
            .Where(bounds => bounds.Width > 0 && bounds.Height > 0).ToArray();
        if (areas.Length == 0 || _surfaceSize.Width <= 0 || _surfaceSize.Height <= 0) { return false; }
        double left = areas.Min(area => area.X), top = areas.Min(area => area.Y);
        double right = areas.Max(area => area.Right), bottom = areas.Max(area => area.Bottom);
        double view = Math.Clamp(Math.Min(Math.Max(1, _surfaceSize.Width - 48) / (right - left),
            Math.Max(1, _surfaceSize.Height - 48) / (bottom - top)) * _interfaceScale, MinimumZoom, MaximumZoom);
        double local = view / _interfaceScale;
        View = new(view, new((_surfaceSize.Width - (right - left) * local) / 2 - left * local,
            (_surfaceSize.Height - (bottom - top) * local) / 2 - top * local));
        return true;
    }

    internal DesignDrop? FindClipboardDrop(Point2D document, string type) =>
        DesignPlacement.Find(_session, document, type, null, Options, false, View.Zoom, DisplayScale, InteractionOptions, ArtboardGrid);
    private Size2D _surfaceSize;
    private bool _showRulers;
    private bool _showLayoutGuides;
    private GridAppearance _artboardGrid = GridAppearance.Artboard;

    public GridAppearance ArtboardGrid
    {
        get { _session.VerifyLive(); return _artboardGrid; }
        set
        {
            _session.VerifyLive();
            if (value is not { IsValid: true }) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (value == _artboardGrid) { return; }
            _artboardGrid = value;
            _layer.InvalidateRender();
        }
    }

    internal bool ShowRulers
    {
        get => _showRulers;
        set
        {
            if (_showRulers == value) { return; }
            _showRulers = value;
            _layer.InvalidateRender();
            _adornments.InvalidateRender();
        }
    }

    internal bool ShowLayoutGuides
    {
        get => _showLayoutGuides;
        set { if (_showLayoutGuides != value) { _showLayoutGuides = value; _adornments.InvalidateRender(); } }
    }

    public DesignerSurface(DesignerSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _revision = session.DocumentRevision;
        ClipToBounds = true;
        Focusable = true;
        _layer = NewArtboard();
        _adornments = new(this) { HitTestMode = HitTestMode.None };
        AddChild(_layer);
        AddChild(_adornments);

        AddHandler(InputEvents.PointerPressed, Press);
        AddHandler(InputEvents.PointerMoved, Hover);
        AddHandler(InputEvents.PointerWheel, Wheel);
        AddHandler(InputEvents.DragUpdated, (_, e) => UpdateGesture(e.Position));
        AddHandler(InputEvents.DragCompleted, (_, e) => CompleteGesture(e.Position));
        AddHandler(InputEvents.DragCanceled, (_, _) => ClearGesture(restorePan: true));
        AddHandler(InputEvents.KeyPressed, KeyPressed);
    }

    public DesignerMode Mode
    {
        get { _session.VerifyLive(); return _preview is null ? DesignerMode.Design : DesignerMode.Preview; }
    }

    public DesignerView View
    {
        get { _session.VerifyLive(); return _view; }
        set
        {
            _session.VerifyLive();
            if (!double.IsFinite(value.Zoom) || value.Zoom < MinimumZoom || value.Zoom > MaximumZoom)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Zoom must be between 12.5% and 800%.");
            }
            if (value == _view) { return; }
            CancelGesture();
            ApplyView(value);
        }
    }

    public DesignerSurfaceOptions Options
    {
        get { _session.VerifyLive(); return _options; }
        set
        {
            _session.VerifyLive();
            ArgumentNullException.ThrowIfNull(value);
            if (!double.IsFinite(value.GridSpacing) || value.GridSpacing <= 0 ||
                !double.IsFinite(value.AlignmentThresholdPixels) || value.AlignmentThresholdPixels < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            if (value == _options) { return; }
            CancelGesture();
            _options = value;
            if (_preview is { } preview) { preview.SetFallbackBackground(value.Background); }
            else { _layer.InvalidateRender(); }
        }
    }

    public double DisplayScale
    {
        get { _session.VerifyLive(); return _displayScale; }
        set
        {
            _session.VerifyLive();
            if (!double.IsFinite(value) || value <= 0) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (value == _displayScale) { return; }
            CancelGesture();
            _displayScale = value;
        }
    }

    internal string? LastInteractionError { get; private set; }
    internal event EventHandler? InteractionFinished;

    /// <summary>Raised for a double-click on an authored element, or a click on a resource placeholder badge.</summary>
    internal event EventHandler<DesignerActivation>? ElementActivated;

    public bool FitToView()
    {
        _session.VerifyLive();
        if (_surfaceSize.Width <= 0 || _surfaceSize.Height <= 0) { return false; }
        WindowSize size = _session.Document.Window.ClientSize;
        double scale = Math.Min(Math.Max(1, _surfaceSize.Width - 48) / size.Width,
            Math.Max(1, _surfaceSize.Height - 48) / size.Height);
        scale = Math.Clamp(scale * _interfaceScale, MinimumZoom, MaximumZoom);
        double local = scale / _interfaceScale;
        View = new(scale, new((_surfaceSize.Width - size.Width * local) / 2,
            (_surfaceSize.Height - size.Height * local) / 2));
        return true;
    }

    public bool TryViewportToDocument(Point2D viewport, out Point2D document)
    {
        document = default;
        return Presented() is { } snapshot && snapshot.TryConvertPoint(null, _layer, viewport, out document);
    }

    public bool TryDocumentToViewport(Point2D document, out Point2D viewport)
    {
        viewport = default;
        return Presented() is { } snapshot && snapshot.TryConvertPoint(_layer, null, document, out viewport);
    }

    public bool TrySetMode(DesignerMode mode, out string? error)
    {
        _session.VerifyLive();
        if (!Enum.IsDefined(mode)) { throw new ArgumentOutOfRangeException(nameof(mode)); }
        error = null;
        if (mode == Mode) { return true; }
        CancelGesture();
        if (Cursor is not null) { Cursor = null; }
        if (mode == DesignerMode.Design)
        {
            ExitPreview();
            return true;
        }
        if (Tree is not { Root: ControlRoot } || Input is not { } input)
        {
            error = "Preview needs an attached ProjectPD control root and input manager.";
            return false;
        }

        PreviewMount? candidate = null;
        var design = _layer;
        var focus = input.FocusedVisual;
        try
        {
            using var realization = _session.BuildPreview();
            LayoutElement[] owned = realization.OwnableVisuals();
            LayoutElement? content = realization.ExtractContent();
            candidate = new(_session.Services with { Theme = realization.Model.Resources.Theme ?? _session.Services.Theme },
                _options.Background, owned);
            candidate.Content = content;
            candidate.LocalTransform = Camera;
            ReplaceLayer(candidate);
            _preview = candidate;
            _previousFocus = focus;
            _ = input.TryFocus(this);
            _adornments.InvalidateRender();
            return true;
        }
        catch (Exception failure)
        {
            _preview = null;
            _previousFocus = null;
            try
            {
                if (!ReferenceEquals(_layer, design)) { ReplaceLayer(design); }
            }
            finally { candidate?.Release(); }
            error = failure.GetBaseException().Message;
            return false;
        }
    }

    private void ExitPreview()
    {
        var preview = _preview!;
        var focus = _previousFocus;
        _preview = null;
        _previousFocus = null;
        try { ReplaceLayer(NewArtboard()); }
        finally
        {
            try { preview.Release(); }
            finally
            {
                if (Input is { } input && (focus is null || !input.TryFocus(focus))) { _ = input.TryFocus(this); }
                _adornments.InvalidateRender();
            }
        }
    }

    protected override Size2D MeasureOverride(LayoutConstraint available)
    {
        WindowSize size = _session.Document.Window.ClientSize;
        MeasureChild(_layer, new(size.Width, size.Height));
        MeasureChild(_adornments, available);
        return default;
    }

    protected override void ArrangeOverride(Rect2D bounds)
    {
        WindowSize size = _session.Document.Window.ClientSize;
        _surfaceSize = new(bounds.Width, bounds.Height);
        ArrangeChild(_layer, new(0, 0, size.Width, size.Height));
        ArrangeChild(_adornments, bounds);
    }

    private DrawingBrush _workspacePaint = new SolidBrush(new(218, 221, 225));

    internal void SetWorkspacePaint(ColorRgba32 paint) => SetWorkspaceBrush(new SolidBrush(paint));

    internal void SetWorkspaceBrush(DrawingBrush paint)
    {
        if (Equals(_workspacePaint, paint)) { return; }
        _workspacePaint = paint;
        InvalidateRender();
    }

    protected override void OnRender(DrawingContext context, Rect2D localBounds) => context.FillRectangle(localBounds, _workspacePaint);

    protected override void OnAttachedToTree(VisualTree tree)
    {
        _session.Changed += SessionChanged;
        if (_revision != _session.DocumentRevision)
        {
            tree.Dispatcher.Post(() =>
            {
                if (Tree == tree) { SessionChanged(this, EventArgs.Empty); }
            });
        }
    }

    protected override void OnDetachedFromTree(VisualTree tree)
    {
        _session.Changed -= SessionChanged;
        _gesture = null;
        _draft = null;
        _marquee = null;
        if (_preview is { } preview)
        {
            InteractionDispatch.Current.Enqueue(() =>
            {
                if (Tree is null && ReferenceEquals(_preview, preview))
                {
                    _preview = null;
                    _previousFocus = null;
                    try
                    {
                        if (_session.IsDisposed) { RemoveChild(preview); }
                        else
                        {
                            _revision = _session.DocumentRevision;
                            ReplaceLayer(NewArtboard());
                        }
                    }
                    finally { preview.Release(); }
                }
            });
        }
    }

    private void SessionChanged(object? sender, EventArgs e)
    {
        long revision = _session.DocumentRevision;
        if (_revision != revision)
        {
            CancelGesture();
            _revision = revision;
            if (_preview is null) { ReplaceLayer(NewArtboard()); }
            else { ExitPreview(); }
        }
        else if (_gesture is { } active && !active.Selection.AsSpan().SequenceEqual(_session.SelectedIds.AsSpan()))
        {
            CancelGesture();
        }
        _adornments.InvalidateRender();
    }

    private void ReplaceLayer(LayoutElement layer)
    {
        var previous = _layer;
        if (ReferenceEquals(layer, previous)) { return; }
        _layer = layer;
        try
        {
            Exception? detached = null;
            try { RemoveChild(previous); }
            catch (Exception error) when (previous.Parent is null) { detached = error; }
            InsertChild(0, layer);
            if (detached is not null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(detached); }
        }
        catch
        {
            if (layer.Parent != this)
            {
                _layer = previous;
                if (previous.Parent is null) { InsertChild(0, previous); }
            }
            throw;
        }
    }

    private void ApplyView(DesignerView value)
    {
        if (value == _view) { return; }
        _view = value;
        _layer.LocalTransform = Camera;
        if (_preview is null) { _layer.InvalidateRender(); }
        _adornments.InvalidateRender();
    }

    private Affine2D Camera => new(LocalZoom, 0, 0, LocalZoom, _view.Pan.X, _view.Pan.Y);

    private Artboard NewArtboard() => new(this, _session.Realization)
    {
        ClipToBounds = true,
        LocalTransform = Camera,
        HitTestMode = HitTestMode.None
    };

    private InputManager? Input => Tree is { } tree ? InputManager.GetForTree(tree) : null;

    private VisualSnapshot? Presented()
    {
        if (_revision != _session.DocumentRevision || Tree is not { } tree || _layer.Tree != tree ||
            _layer.Parent != this) { return null; }
        var snapshot = Input is { } input ? input.PresentedSnapshot : tree.Snapshot;
        return snapshot is not null && snapshot.TryGetPlacement(_layer, out var placement) && placement.IsVisible ? snapshot : null;
    }

    internal static string? EmptyContentHint(LayoutElement visual) => visual switch
    {
        GraphEditor { Series.IsEmpty: true, SharedRegions: null } => "Assign a graph resource",
        TimelineEditor { Channels.IsEmpty: true, SharedRegions: null } => "Assign a timeline resource",
        PropertyGrid { Source: null } => "Declare an inspection source",
        TreeView { Items.IsEmpty: true } => "Add sample tree items",
        MenuBar { Items.IsEmpty: true } => "Add a menu item",
        ToolBar { Items.IsEmpty: true } => "Add toolbar items",
        StatusBar { Items.IsEmpty: true } => "Add status bar items",
        WindowTitleBar { Content: null } => "Add title bar content",
        WorkspaceHost { Panes.IsEmpty: true } => "Add a workspace pane",
        TabControl { Items.IsEmpty: true } => "Add a tab",
        ImageView { Source: null } => "Assign an image resource",
        VectorView { Source: null } => "Assign a vector resource",
        _ => null
    };

    /// <summary>Placeholders that open resource commands when clicked in Design mode.</summary>
    internal static bool IsResourcePlaceholder(LayoutElement visual) => visual is GraphEditor or TimelineEditor or ImageView or VectorView;

    // A connected plot whose resource has no series or channels yet points at its editor rather than at assignment.
    private static string? ArtboardHint(DesignRealization realization, LayoutElement visual)
    {
        string? hint = EmptyContentHint(visual);
        if (hint is null || visual is not (GraphEditor or TimelineEditor) || !realization.Ids.TryGetValue(visual, out Guid id) ||
            !realization.Model.Nodes.TryGetValue(id, out var node) || node.Element.PlotResourceId is null) { return hint; }
        return visual is GraphEditor ? "Double-click to add graph series" : "Double-click to add timeline channels";
    }

    private static (Rect2D Badge, TextLayout Text, Rect2D Ink)? HintBadge(ControlTextServices services, string hint, Rect2D area)
    {
        TextLayout text = services.Engine.Layout(hint, services.Fonts, services.DefaultFormat, default);
        Rect2D ink = text.Measurement.InkBounds;
        if (area.Width < ink.Width + 12 || area.Height < ink.Height + 8) { return null; }
        return (new Rect2D(area.X + (area.Width - ink.Width) / 2 - 6, area.Y + (area.Height - ink.Height) / 2 - 4,
            ink.Width + 12, ink.Height + 8), text, ink);
    }

    private sealed class Artboard : LayoutElement
    {
        private readonly DesignerSurface _owner;
        private readonly DrawingCommandList _commands;
        private readonly (VisualPlacement Placement, string Text, Guid Id, bool Resource)[] _hints;
        private ControlTextServices? _badgeServices;
        private (Guid Id, VisualPlacement Placement, Rect2D Badge)[] _badges = [];

        internal Artboard(DesignerSurface owner, DesignRealization realization)
        {
            _owner = owner;
            _commands = realization.Snapshot.Commands;
            var hints = new List<(VisualPlacement, string, Guid, bool)>();
            foreach (var (id, visual) in realization.Visuals)
            {
                if (ArtboardHint(realization, visual) is { } hint && realization.Snapshot.TryGetPlacement(visual, out var placement) &&
                    placement.IsVisible && placement.LocalBounds is { Width: > 0, Height: > 0 })
                {
                    hints.Add((placement, hint, id, IsResourcePlaceholder(visual)));
                }
            }
            _hints = [.. hints];
        }

        /// <summary>
        /// Finds the resource placeholder badge under a document point and returns the document point below the badge
        /// where its menu opens. A menu below the badge leaves the second click of a double-click on the control.
        /// </summary>
        internal (Guid Id, Point2D MenuAnchor)? PlaceholderAt(Point2D document)
        {
            if ((_owner.AdornmentText ?? _owner._session.Services.TextServices) is not { } services) { return null; }
            if (!ReferenceEquals(services, _badgeServices))
            {
                _badgeServices = services;
                _badges = [.. _hints.Where(hint => hint.Resource)
                    .Select(hint => (hint.Id, hint.Placement, Badge: HintBadge(services, hint.Text, hint.Placement.LocalBounds)?.Badge))
                    .Where(hint => hint.Badge is not null).Select(hint => (hint.Id, hint.Placement, hint.Badge!.Value))];
            }
            for (int index = _badges.Length - 1; index >= 0; index--)
            {
                var (id, placement, badge) = _badges[index];
                if (placement.LocalToViewport.TryInvert(out var inverse) && DesignPlacement.Contains(badge, inverse.Transform(document)))
                {
                    return (id, placement.LocalToViewport.Transform(new Point2D(badge.X, badge.Bottom + 2)));
                }
            }
            return null;
        }

        protected override void OnRender(DrawingContext context, Rect2D bounds)
        {
            var owner = _owner;
            context.FillRectangle(bounds, owner._artboardPaint ?? new SolidBrush(owner.Options.Background));
            if (owner.Options.ShowGrid) { context.DrawGrid(bounds, owner._artboardGrid); }
            context.DrawCommands(_commands);
            if ((owner.AdornmentText ?? owner._session.Services.TextServices) is { } services)
            {
                foreach (var (placement, hint, _, _) in _hints)
                {
                    if (HintBadge(services, hint, placement.LocalBounds) is not { } shown) { continue; }
                    var (badge, text, ink) = shown;
                    context.PushTransform(placement.LocalToViewport);
                    context.FillRectangle(badge, owner._adornmentPalette.HintBackground);
                    context.DrawText(text, new(badge.X + 6 - ink.X, badge.Y + 4 - ink.Y), owner._adornmentPalette.HintText);
                    context.Pop();
                }
            }
            if (owner.ShowRulers)
            {
                var ruler = owner._adornmentPalette.RulerBackground;
                var tick = owner._adornmentPalette.RulerTick;
                double thickness = 13 / owner.View.Zoom;
                var tickSpacing = Math.Pow(10, Math.Floor(Math.Log10(48 / owner.View.Zoom)));
                double interval = tickSpacing * (tickSpacing * owner.View.Zoom < 24 ? 5 : 2);
                var pen = new StrokeStyle(1 / owner.View.Zoom);
                context.FillRectangle(new(0, 0, bounds.Width, Math.Min(bounds.Height, thickness)), ruler);
                context.FillRectangle(new(0, 0, Math.Min(bounds.Width, thickness), bounds.Height), ruler);
                for (int i = 1; i <= 512 && i * interval < Math.Max(bounds.Width, bounds.Height); i++)
                {
                    double at = i * interval, length = i % 5 == 0 ? thickness : thickness * .55;
                    if (at < bounds.Width) { context.DrawLine(new(new(at, 0), new(at, length)), tick, pen); }
                    if (at < bounds.Height) { context.DrawLine(new(new(0, at), new(length, at)), tick, pen); }
                }
            }
        }
    }

    private sealed class PreviewMount : ContentControl
    {
        private LayoutElement[] _owned;
        private readonly bool _hasReferenceBackground;

        internal PreviewMount(DesignerPreviewServices services, ColorRgba32 color, LayoutElement[] owned)
        {
            _owned = owned;
            ClipToBounds = true;
            DrawingBrush? brush = null;
            _hasReferenceBackground = services.Theme?.Resources.TryGet(ReferenceControlThemes.Window, out brush) == true;
            Background = _hasReferenceBackground ? brush : new SolidBrush(color);
            if (services.Theme?.Resources.TryGet(ReferenceControlThemes.Text, out var ink) == true) { Foreground = ink; }
            TextServices = services.TextServices;
            Styling.SetTheme(this, services.Theme);
        }

        internal void SetFallbackBackground(ColorRgba32 color)
        {
            if (!_hasReferenceBackground) { Background = new SolidBrush(color); }
        }

        internal void Release()
        {
            var previous = _owned;
            _owned = [];
            try { Content = null; }
            finally { DesignRealization.DisposeVisuals(previous.Reverse()); }
        }
    }

    private sealed class Adornments(DesignerSurface owner) : LayoutElement
    {
        protected override void OnRender(DrawingContext context, Rect2D bounds) => owner.DrawAdornments(context);
    }
}
