using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;
using Avalonia.VisualTree;
using PD.Controls;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Text;
using AvaloniaControl = Avalonia.Controls.Control;
using DrawingBrush = PD.Rendering.DrawingBrush;
using SolidBrush = PD.Rendering.SolidBrush;
using PdContext = PD.Rendering.DrawingContext;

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

/// <summary>
/// The visual authoring surface. It hosts the realized Avalonia controls of the session's document on a zoomable
/// artboard, draws selection and placement adornments over them, and turns pointer and keyboard input into validated
/// document edits. In Design mode the authored controls never receive input; in Preview mode they are interactive.
/// </summary>
public sealed partial class DesignerSurface : AvaloniaControl, ICustomHitTest
{
    private const double MinimumZoom = 0.125;
    private const double MaximumZoom = 8;
    private readonly DesignerSession _session;
    private readonly Canvas _camera = new() { ClipToBounds = true };
    private readonly Artboard _artboard;
    private readonly Hints _hints;
    private readonly Adornments _adornments;
    private AvaloniaControl? _layer;
    private DesignRealization? _preview;
    private IInputElement? _previousFocus;
    private long _revision;
    private DesignerView _view = new(1, new(24, 24));
    private DesignerSurfaceOptions _options = new(new(249, 249, 251));
    private DesignerAdornments _adornmentPalette = new();
    private DrawingBrush? _artboardPaint;
    private DrawingBrush _workspacePaint = new SolidBrush(new(218, 221, 225));
    private Size2D _surfaceSize;
    private bool _showRulers;
    private bool _showLayoutGuides;
    private GridAppearance _artboardGrid = GridAppearance.Artboard;

    public DesignerSurface(DesignerSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _revision = session.DocumentRevision;
        ClipToBounds = true;
        Focusable = true;
        _artboard = new(this) { IsHitTestVisible = false };
        _hints = new(this) { IsHitTestVisible = false };
        _adornments = new(this) { IsHitTestVisible = false };
        _camera.RenderTransformOrigin = RelativePoint.TopLeft;
        _camera.Children.Add(_artboard);
        _camera.Children.Add(_hints);
        foreach (var child in new AvaloniaControl[] { _camera, _adornments })
        {
            LogicalChildren.Add(child);
            VisualChildren.Add(child);
        }
        Mount(_session.Realization.Root);
        ApplyCamera();
    }

    internal ControlTextServices? AdornmentText { get; set; }
    internal DesignerInteractionOptions InteractionOptions { get; set; } = new();
    internal bool UseDesignerKeymap { get; set; }
    internal string? LastInteractionError { get; private set; }
    internal event EventHandler? InteractionFinished;

    /// <summary>Raised for a double-click on an authored element, or a click on a resource placeholder badge.</summary>
    internal event EventHandler<DesignerActivation>? ElementActivated;

    /// <summary>The physical pixels per device-independent unit of the hosting window.</summary>
    public double DisplayScale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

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
            if (!double.IsFinite(value.Zoom) || value.Zoom < MinimumZoom || value.Zoom > MaximumZoom ||
                !double.IsFinite(value.Pan.X) || !double.IsFinite(value.Pan.Y))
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
            _artboard.InvalidateRender();
        }
    }

    public GridAppearance ArtboardGrid
    {
        get { _session.VerifyLive(); return _artboardGrid; }
        set
        {
            _session.VerifyLive();
            if (value is not { IsValid: true }) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (value == _artboardGrid) { return; }
            _artboardGrid = value;
            _artboard.InvalidateRender();
        }
    }

    internal bool ShowRulers
    {
        get => _showRulers;
        set
        {
            if (_showRulers == value) { return; }
            _showRulers = value;
            _hints.InvalidateRender();
            _adornments.InvalidateRender();
        }
    }

    internal bool ShowLayoutGuides
    {
        get => _showLayoutGuides;
        set { if (_showLayoutGuides != value) { _showLayoutGuides = value; _adornments.InvalidateRender(); } }
    }

    internal void SetAdornments(DesignerAdornments palette, DrawingBrush? artboardPaint)
    {
        _adornmentPalette = palette;
        _artboardPaint = artboardPaint;
        _artboard.InvalidateRender();
        _hints.InvalidateRender();
        _adornments.InvalidateRender();
    }

    internal void SetWorkspacePaint(ColorRgba32 paint) => SetWorkspaceBrush(new SolidBrush(paint));

    internal void SetWorkspaceBrush(DrawingBrush paint)
    {
        if (Equals(_workspacePaint, paint)) { return; }
        _workspacePaint = paint;
        InvalidateVisual();
    }

    private double LocalZoom => _view.Zoom;
    private double HandleExtent => HandleSize;
    private Affine2D Camera => new(LocalZoom, 0, 0, LocalZoom, _view.Pan.X, _view.Pan.Y);

    /// <summary>Maps a surface point to the document (authored client) space.</summary>
    private Point2D ToDocument(Point2D surface) => new((surface.X - _view.Pan.X) / LocalZoom, (surface.Y - _view.Pan.Y) / LocalZoom);

    private Rect2D SurfaceBounds => new(0, 0, _surfaceSize.Width, _surfaceSize.Height);

    public bool TryViewportToDocument(Point2D viewport, out Point2D document)
    {
        document = ToDocument(viewport);
        return _surfaceSize.Width > 0;
    }

    public bool TryDocumentToViewport(Point2D document, out Point2D viewport)
    {
        viewport = Camera.Transform(document);
        return _surfaceSize.Width > 0;
    }

    public bool FitToView()
    {
        _session.VerifyLive();
        if (_surfaceSize.Width <= 0 || _surfaceSize.Height <= 0) { return false; }
        WindowSize size = _session.Document.Window.ClientSize;
        double scale = Math.Clamp(Math.Min(Math.Max(1, _surfaceSize.Width - 48) / size.Width,
            Math.Max(1, _surfaceSize.Height - 48) / size.Height), MinimumZoom, MaximumZoom);
        View = new(scale, new((_surfaceSize.Width - size.Width * scale) / 2, (_surfaceSize.Height - size.Height * scale) / 2));
        return true;
    }

    internal void CenterView(double zoom)
    {
        Size2D size = _session.Realization.ViewportSize;
        View = new(zoom, new((_surfaceSize.Width - size.Width * zoom) / 2, (_surfaceSize.Height - size.Height * zoom) / 2));
    }

    internal bool FitSelection()
    {
        var realization = _session.Realization;
        realization.EnsureLayout();
        var areas = _session.SelectedIds.Select(id => realization.Visuals.GetValueOrDefault(id))
            .Where(visual => visual is not null && realization.IsShown(visual))
            .Select(visual => realization.GetClippedBounds(visual!, DesignRealization.LocalBounds(visual!)))
            .Where(bounds => bounds.Width > 0 && bounds.Height > 0).ToArray();
        if (areas.Length == 0 || _surfaceSize.Width <= 0 || _surfaceSize.Height <= 0) { return false; }
        double left = areas.Min(area => area.X), top = areas.Min(area => area.Y);
        double right = areas.Max(area => area.Right), bottom = areas.Max(area => area.Bottom);
        double zoom = Math.Clamp(Math.Min(Math.Max(1, _surfaceSize.Width - 48) / (right - left),
            Math.Max(1, _surfaceSize.Height - 48) / (bottom - top)), MinimumZoom, MaximumZoom);
        View = new(zoom, new((_surfaceSize.Width - (right - left) * zoom) / 2 - left * zoom,
            (_surfaceSize.Height - (bottom - top) * zoom) / 2 - top * zoom));
        return true;
    }

    internal DesignDrop? FindClipboardDrop(Point2D document, string type) =>
        DesignPlacement.Find(_session, document, type, null, Options, false, View.Zoom, DisplayScale, InteractionOptions, ArtboardGrid);

    public bool TrySetMode(DesignerMode mode, out string? error)
    {
        _session.VerifyLive();
        if (!Enum.IsDefined(mode)) { throw new ArgumentOutOfRangeException(nameof(mode)); }
        error = null;
        if (mode == Mode) { return true; }
        CancelGesture();
        Cursor = null;
        if (mode == DesignerMode.Design)
        {
            ExitPreview();
            return true;
        }

        DesignRealization? candidate = null;
        var focus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        try
        {
            candidate = _session.BuildPreview();
            candidate.ShowWindowBackground();
            _preview = candidate;
            Mount(candidate.Root);
            _previousFocus = focus;
            _adornments.InvalidateRender();
            _hints.InvalidateRender();
            return true;
        }
        catch (Exception failure)
        {
            _preview = null;
            _previousFocus = null;
            Mount(_session.Realization.Root);
            candidate?.Dispose();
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
        try { Mount(_session.Realization.Root); }
        finally
        {
            try { preview.Dispose(); }
            finally
            {
                if (focus is null || !focus.Focus()) { Focus(); }
                _adornments.InvalidateRender();
                _hints.InvalidateRender();
            }
        }
    }

    /// <summary>Places a realization root between the artboard background and the hint layer.</summary>
    private void Mount(AvaloniaControl layer)
    {
        if (ReferenceEquals(_layer, layer)) { return; }
        if (_layer is { } previous)
        {
            previous.LayoutUpdated -= LayerUpdated;
            _camera.Children.Remove(previous);
        }
        _layer = layer;
        _artboard.InvalidateRender();
        // Authored controls receive input only in Preview mode.
        layer.IsHitTestVisible = _preview is not null && ReferenceEquals(layer, _preview.Root);
        _camera.Children.Insert(1, layer);
        layer.LayoutUpdated += LayerUpdated;
        SizeLayers();
    }

    private void LayerUpdated(object? sender, EventArgs e)
    {
        _hints.InvalidateRender();
        _adornments.InvalidateRender();
    }

    private void SizeLayers()
    {
        WindowSize size = _session.Document.Window.ClientSize;
        foreach (var child in _camera.Children)
        {
            child.Width = size.Width;
            child.Height = size.Height;
        }
        _camera.Width = size.Width;
        _camera.Height = size.Height;
    }

    internal event Action? ZoomChanged;

    private void ApplyView(DesignerView value)
    {
        if (value == _view) { return; }
        bool changed = value.Zoom != _view.Zoom;
        _view = value;
        if (changed) { ZoomChanged?.Invoke(); }
        ApplyCamera();
        _artboard.InvalidateRender();
        _hints.InvalidateRender();
        _adornments.InvalidateRender();
    }

    private void ApplyCamera() => _camera.RenderTransform = new MatrixTransform(AvaloniaRealization.ToMatrix(Camera));

    protected override Size MeasureOverride(Size availableSize)
    {
        WindowSize size = _session.Document.Window.ClientSize;
        _camera.Measure(new Size(size.Width, size.Height));
        _adornments.Measure(availableSize);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        WindowSize size = _session.Document.Window.ClientSize;
        _surfaceSize = new(finalSize.Width, finalSize.Height);
        _camera.Arrange(new Rect(0, 0, size.Width, size.Height));
        _adornments.Arrange(new Rect(finalSize));
        return finalSize;
    }

    public override void Render(Avalonia.Media.DrawingContext context) =>
        context.FillRectangle(AvaloniaRealization.Brush(_workspacePaint)!, new Rect(Bounds.Size));

    bool ICustomHitTest.HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _session.Changed += SessionChanged;
        if (_revision != _session.DocumentRevision || !ReferenceEquals(_layer, _session.Realization.Root) && _preview is null)
        {
            SessionChanged(this, EventArgs.Empty);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _session.Changed -= SessionChanged;
        _gesture = null;
        _draft = null;
        _marquee = null;
        if (_preview is { } preview)
        {
            _preview = null;
            _previousFocus = null;
            if (!_session.IsDisposed)
            {
                _revision = _session.DocumentRevision;
                Mount(_session.Realization.Root);
            }
            preview.Dispose();
        }
        base.OnDetachedFromVisualTree(e);
    }

    private void SessionChanged(object? sender, EventArgs e)
    {
        long revision = _session.DocumentRevision;
        if (_revision != revision)
        {
            CancelGesture();
            _revision = revision;
            if (_preview is not null) { ExitPreview(); }
            else { Mount(_session.Realization.Root); }
            SizeLayers();
            InvalidateMeasure();
        }
        else if (_gesture is { } active && !active.Selection.AsSpan().SequenceEqual(_session.SelectedIds.AsSpan()))
        {
            CancelGesture();
        }
        _hints.InvalidateRender();
        _adornments.InvalidateRender();
    }

    internal static string? EmptyContentHint(string typeId, AvaloniaControl visual) => (typeId, visual) switch
    {
        (_, GraphEditor { Series.IsEmpty: true, SharedRegions: null }) => "Assign a graph resource",
        (_, TimelineEditor { Channels.IsEmpty: true, SharedRegions: null }) => "Assign a timeline resource",
        (_, PD.Controls.PropertyGrid { Rows.IsEmpty: true }) => "Declare an inspection source",
        (_, TreeView { ItemCount: 0 }) => "Add sample tree items",
        ("pd.menu-bar", Menu { ItemCount: 0 }) => "Add a menu item",
        ("pd.tool-bar", Panel { Children.Count: 0 }) => "Add toolbar items",
        ("pd.status-bar", Panel { Children.Count: 0 }) => "Add status bar items",
        ("pd.window-title-bar", Border { Child: null }) => "Add title bar content",
        ("pd.workspace-host", TabControl { ItemCount: 0 }) => "Add a workspace pane",
        (_, TabControl { ItemCount: 0 }) => "Add a tab",
        (_, Image { Source: null }) => "Assign an image resource",
        (_, VectorView { Source: null }) => "Assign a vector resource",
        _ => null
    };

    /// <summary>Placeholders that open resource commands when clicked in Design mode.</summary>
    internal static bool IsResourcePlaceholder(AvaloniaControl visual) => visual is GraphEditor or TimelineEditor or Image or VectorView;

    // A connected plot whose resource has no series or channels yet points at its editor rather than at assignment.
    private static string? ArtboardHint(DesignRealization realization, Guid id, AvaloniaControl visual)
    {
        if (!realization.Model.Nodes.TryGetValue(id, out var node)) { return null; }
        string? hint = EmptyContentHint(node.Element.TypeId, visual);
        if (hint is null || visual is not (GraphEditor or TimelineEditor) || node.Element.PlotResourceId is null) { return hint; }
        return visual is GraphEditor ? "Double-click to add graph series" : "Double-click to add timeline channels";
    }

    private ControlTextServices TextServices => AdornmentText ?? _session.Services.TextServices;

    private static (Rect2D Badge, TextLayout Text, Rect2D Ink)? HintBadge(ControlTextServices services, string hint, Rect2D area)
    {
        TextLayout text = services.Engine.Layout(hint, services.Fonts, services.DefaultFormat, default);
        Rect2D ink = text.Measurement.InkBounds;
        if (area.Width < ink.Width + 12 || area.Height < ink.Height + 8) { return null; }
        return (new Rect2D(area.X + (area.Width - ink.Width) / 2 - 6, area.Y + (area.Height - ink.Height) / 2 - 4,
            ink.Width + 12, ink.Height + 8), text, ink);
    }

    /// <summary>The placeholder hints of the current realization, each with its local-to-document transform.</summary>
    private IEnumerable<(Guid Id, string Text, Affine2D Transform, Rect2D Bounds, bool Resource)> CurrentHints()
    {
        if (_preview is not null) { yield break; }
        var realization = _session.Realization;
        foreach (var (id, visual) in realization.Visuals)
        {
            if (ArtboardHint(realization, id, visual) is { } hint && realization.IsShown(visual) &&
                DesignRealization.LocalBounds(visual) is { Width: > 0, Height: > 0 } bounds &&
                realization.TryGetTransform(visual, null, out var transform))
            {
                yield return (id, hint, transform, bounds, IsResourcePlaceholder(visual));
            }
        }
    }

    /// <summary>
    /// Finds the resource placeholder badge under a document point and returns the document point below the badge
    /// where its menu opens. A menu below the badge leaves the second click of a double-click on the control.
    /// </summary>
    internal (Guid Id, Point2D MenuAnchor)? PlaceholderAt(Point2D document)
    {
        var services = TextServices;
        foreach (var hint in CurrentHints().Where(hint => hint.Resource).Reverse())
        {
            if (HintBadge(services, hint.Text, hint.Bounds)?.Badge is { } badge && hint.Transform.TryInvert(out var inverse) &&
                DesignPlacement.Contains(badge, inverse.Transform(document)))
            {
                return (hint.Id, hint.Transform.Transform(new Point2D(badge.X, badge.Bottom + 2)));
            }
        }
        return null;
    }

    /// <summary>The artboard background and grid, beneath the realized controls in document space.</summary>
    private sealed class Artboard(DesignerSurface owner) : PdControl
    {
        protected override void OnRenderContent(PdContext context, Rect2D bounds)
        {
            context.FillRectangle(bounds, owner._preview is null && owner._artboardPaint is { } paint ? paint : new SolidBrush(owner._options.Background));
            if (owner._options.ShowGrid && owner._preview is null) { context.DrawGrid(bounds, owner._artboardGrid); }
        }
    }

    /// <summary>Placeholder badges and rulers, above the realized controls in document space.</summary>
    private sealed class Hints(DesignerSurface owner) : PdControl
    {
        protected override void OnRenderContent(PdContext context, Rect2D bounds)
        {
            if (owner._preview is not null) { return; }
            var services = owner.TextServices;
            var palette = owner._adornmentPalette;
            foreach (var hint in owner.CurrentHints())
            {
                if (HintBadge(services, hint.Text, hint.Bounds) is not { } shown) { continue; }
                var (badge, text, ink) = shown;
                context.PushTransform(hint.Transform);
                context.FillRectangle(badge, palette.HintBackground);
                context.DrawText(text, new(badge.X + 6 - ink.X, badge.Y + 4 - ink.Y), palette.HintText);
                context.Pop();
            }
            if (!owner.ShowRulers) { return; }
            double zoom = owner._view.Zoom;
            double thickness = 13 / zoom;
            double tickSpacing = Math.Pow(10, Math.Floor(Math.Log10(48 / zoom)));
            double interval = tickSpacing * (tickSpacing * zoom < 24 ? 5 : 2);
            var pen = new StrokeStyle(1 / zoom);
            context.FillRectangle(new(0, 0, bounds.Width, Math.Min(bounds.Height, thickness)), palette.RulerBackground);
            context.FillRectangle(new(0, 0, Math.Min(bounds.Width, thickness), bounds.Height), palette.RulerBackground);
            for (int i = 1; i <= 512 && i * interval < Math.Max(bounds.Width, bounds.Height); i++)
            {
                double at = i * interval, length = i % 5 == 0 ? thickness : thickness * .55;
                if (at < bounds.Width) { context.DrawLine(new(new(at, 0), new(at, length)), palette.RulerTick, pen); }
                if (at < bounds.Height) { context.DrawLine(new(new(0, at), new(length, at)), palette.RulerTick, pen); }
            }
        }
    }

    /// <summary>Selection, handles, drop previews, guides and the marquee, in surface space.</summary>
    private sealed class Adornments(DesignerSurface owner) : PdControl
    {
        protected override void OnRenderContent(PdContext context, Rect2D bounds) => owner.DrawAdornments(context);
    }
}
