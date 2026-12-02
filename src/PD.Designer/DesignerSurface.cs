using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Themes;

namespace PD.Designer;

public enum DesignerMode { Design, Preview }
public readonly record struct DesignerView(double Zoom, Vector2D Pan);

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
    private Size2D _surfaceSize;
    private bool _showRulers;
    private bool _showLayoutGuides;
    private bool _minorGrid = true;
    private int _majorGridInterval = 5;

    internal void ConfigureGrid(bool minor, int majorInterval)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(majorInterval, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(majorInterval, 20);
        _minorGrid = minor;
        _majorGridInterval = majorInterval;
        _layer.InvalidateRender();
    }

    internal bool ShowRulers
    {
        get => _showRulers;
        set { if (_showRulers != value) { _showRulers = value; _layer.InvalidateRender(); } }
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
            if (_preview is { } preview) { preview.Background = new SolidBrush(value.Background); }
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

    public bool FitToView()
    {
        _session.VerifyLive();
        if (_surfaceSize.Width <= 0 || _surfaceSize.Height <= 0) { return false; }
        WindowSize size = _session.Document.Window.ClientSize;
        double scale = Math.Min(Math.Max(1, _surfaceSize.Width - 48) / size.Width,
            Math.Max(1, _surfaceSize.Height - 48) / size.Height);
        scale = Math.Clamp(scale, MinimumZoom, MaximumZoom);
        View = new(scale, new((_surfaceSize.Width - size.Width * scale) / 2,
            (_surfaceSize.Height - size.Height * scale) / 2));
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

    protected override void OnRender(DrawingContext context, Rect2D localBounds) =>
        context.FillRectangle(localBounds, new SolidBrush(new(218, 221, 225)));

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

    private Affine2D Camera => new(_view.Zoom, 0, 0, _view.Zoom, _view.Pan.X, _view.Pan.Y);

    private Artboard NewArtboard() => new(this, _session.Realization.Snapshot.Commands)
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

    private sealed class Artboard(DesignerSurface owner, DrawingCommandList commands) : LayoutElement
    {
        protected override void OnRender(DrawingContext context, Rect2D bounds)
        {
            context.FillRectangle(bounds, new SolidBrush(owner.Options.Background));
            if (owner.Options.ShowGrid)
            {
                double density = Math.Max(4 / owner.View.Zoom, Math.Max(bounds.Width, bounds.Height) / 512);
                var stroke = new StrokeStyle(0.5 / owner.View.Zoom);
                if (owner._minorGrid) { DrawGrid(owner.Options.GridSpacing, new SolidBrush(new(224, 226, 231))); }
                DrawGrid(owner.Options.GridSpacing * owner._majorGridInterval, new SolidBrush(new(183, 194, 206)));

                void DrawGrid(double spacing, SolidBrush brush)
                {
                    spacing = Math.Max(1, Math.Ceiling(density / spacing)) * spacing;
                    if (!double.IsFinite(spacing)) { return; }
                    for (int i = 1; i <= 512 && i * spacing < bounds.Width; i++)
                    {
                        double x = i * spacing;
                        context.DrawLine(new(new(x, 0), new(x, bounds.Height)), brush, stroke);
                    }
                    for (int i = 1; i <= 512 && i * spacing < bounds.Height; i++)
                    {
                        double y = i * spacing;
                        context.DrawLine(new(new(0, y), new(bounds.Width, y)), brush, stroke);
                    }
                }
            }
            context.DrawCommands(commands);
            if (owner.ShowRulers)
            {
                var ruler = new SolidBrush(new(221, 228, 234));
                var tick = new SolidBrush(new(57, 74, 91));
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

        internal PreviewMount(DesignerPreviewServices services, ColorRgba32 color, LayoutElement[] owned)
        {
            _owned = owned;
            ClipToBounds = true;
            Background = new SolidBrush(color);
            TextServices = services.TextServices;
            Styling.SetTheme(this, services.Theme);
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
