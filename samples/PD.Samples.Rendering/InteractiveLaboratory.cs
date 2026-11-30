using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Rendering.Text;

namespace PD.Samples.Rendering;

internal sealed class InteractiveLaboratory
{
    internal static readonly ColorRgba32 Background = new(243, 246, 247);
    internal static readonly Size2D ViewportSize = new(860, 535);

    private static readonly SolidBrush Ink = new(new(30, 46, 54));
    private static readonly SolidBrush Muted = new(new(83, 101, 110));
    private static readonly SolidBrush Paper = new(new(255, 255, 255));
    private static readonly SolidBrush Grid = new(new(224, 233, 237));
    private static readonly SolidBrush Accent = new(new(30, 102, 133));
    private static readonly SolidBrush Highlight = new(new(191, 104, 51));
    private static readonly StrokeStyle Thin = new(1);
    private static readonly StrokeStyle CurveStroke = new(2.5);
    // Rotate the visual rather than authoring diagonal edges in its local hit path.
    // An axis-aligned path gives the certified nearest-point query tight segment bounds.
    private static readonly Path2D HandleGeometry = new([new(new(-7, -7),
        [new LinePathSegment2D(new(7, -7)), new LinePathSegment2D(new(7, 7)),
            new LinePathSegment2D(new(-7, 7))], isClosed: true)]);

    private readonly InputManager _input;
    private readonly TextLayoutEngine _text;
    private readonly FontCollection _fonts;
    private readonly FontFace _face;
    private readonly PlotVisual _plot;
    private readonly CanvasSurface _canvas;
    private readonly TextVisual _status;
    private readonly HandleVisual[] _handles;
    private double _zoom = 1;
    private Point2D _pan = new(38, 25);
    private Point2D _panStart;
    private Point2D _pointStart;
    private Vector2D _grabOffset;
    private int _clicks;
    private int _tunnel;
    private int _bubble;
    private int _pointUpdates;
    private int _panUpdates;
    private int _wheels;
    private int _cancelled;
    private int _completed;
    private int _tabs;
    private string _lastText = "";
    private string _hover = "outside";
    private Point2D _lastPosition;

    internal InteractiveLaboratory(VisualTree tree, InputManager input)
    {
        _input = input;
        var assets = new AssetLaboratory();
        _text = assets.Services.Text;
        _fonts = assets.Fonts;
        _face = assets.LoadFont("NotoSans-Regular.ttf");

        var root = new GridPanel
        {
            Rows = [new(GridUnit.Fixed, 70), new(GridUnit.Star, 1), new(GridUnit.Fixed, 32)],
            Padding = new(20),
            ClipToBounds = true,
            HitTestMode = HitTestMode.ChildrenOnly
        };
        tree.Root = root;
        root.AddChild(new TextVisual(DrawHeader));
        _canvas = new CanvasSurface { ClipToBounds = true, Focusable = true, TabIndex = 10, Cursor = CursorShape.Move };
        GridPanel.SetRow(_canvas, 1);
        root.AddChild(_canvas);

        Point2D[] points = [new(70, 210), new(172, 80), new(310, 235), new(460, 70), new(590, 175)];
        var definition = SplineDefinition.Clamped(points.Length, 4, [1, 1.5, 0.75, 1.5, 1]);
        _plot = new PlotVisual(new(definition, points)) { HitTestMode = HitTestMode.ChildrenOnly };
        _canvas.AddChild(_plot);
        ApplyCamera();

        _handles = new HandleVisual[points.Length];
        for (int index = 0; index < points.Length; index++)
        {
            var handle = new HandleVisual(_input, index)
            {
                Focusable = true, TabIndex = index, Cursor = CursorShape.Hand,
                ClipToBounds = true, HitTestMode = HitTestMode.Geometry, HitGeometry = HandleGeometry
            };
            _handles[index] = handle;
            SetHandleTransform(index, points[index]);
            _plot.AddChild(handle);
            WireHandle(handle);
        }

        _status = new TextVisual((drawing, _) => Label(drawing, Status, 0, 9, 12, Muted));
        GridPanel.SetRow(_status, 2);
        root.AddChild(_status);

        root.AddHandler(InputEvents.PointerMoved, (_, e) =>
        {
            _lastPosition = e.Position;
            Changed?.Invoke();
        });
        root.AddHandler(InputEvents.PointerPressed, (_, _) => _tunnel++, RoutingPhase.Tunnel);
        root.AddHandler(InputEvents.PointerPressed, (_, _) => { _bubble++; Refresh(); },
            RoutingPhase.Bubble, handledEventsToo: true);
        root.AddHandler(InputEvents.KeyPressed, (_, e) =>
        {
            if (e.Input.LogicalKey == Key.Tab && !e.Input.IsRepeat) { _tabs++; Refresh(); }
        });
        root.AddHandler(InputEvents.TextInput, (_, e) => { _lastText = e.Text; Refresh(); });

        WireHover(_canvas, "canvas");
        _canvas.AddHandler(InputEvents.PointerPressed, (_, e) =>
        {
            // The canvas accepts middle anywhere, or primary on empty canvas.
            if (e.ChangedButton == PointerButton.Middle ||
                (ReferenceEquals(e.OriginalSource, _canvas) && e.ChangedButton == PointerButton.Primary))
            {
                _input.TryBeginDrag(e.Sample.Id, _canvas, e.ChangedButton);
            }
        });
        _canvas.AddHandler(InputEvents.PointerWheel, (_, e) =>
        {
            if (_input.GetPointerState(e.Sample.Id)?.DragSource is not null ||
                !e.TryGetPosition(_plot, out Point2D anchor) || !e.TryGetPosition(_canvas, out Point2D local))
            {
                return;
            }

            _zoom = Math.Clamp(_zoom * Math.Pow(1.16, e.WheelDeltaY), 0.35, 4);
            _pan = new(local.X - anchor.X * _zoom + e.WheelDeltaX * 22, local.Y - anchor.Y * _zoom);
            _wheels++;
            ApplyCamera();
            e.Handled = true;
            Refresh();
        });
        _canvas.AddHandler(InputEvents.DragStarted, (_, _) => _panStart = _pan);
        _canvas.AddHandler(InputEvents.DragUpdated, (_, e) =>
        {
            _pan = new(_panStart.X + e.Position.X - e.StartPosition.X,
                _panStart.Y + e.Position.Y - e.StartPosition.Y);
            _panUpdates++;
            ApplyCamera();
            Refresh();
        });
        _canvas.AddHandler(InputEvents.DragCompleted, (_, _) => { _completed++; Refresh(); });
        _canvas.AddHandler(InputEvents.DragCanceled, (_, e) =>
        {
            _pan = _panStart;
            ApplyCamera();
            ReportCancellation(e.CancelReason);
        });

        root.AddHandler(InputEvents.KeyPressed, (_, e) =>
        {
            if (e.Input.LogicalKey != Key.Escape ||
                _input.GetPointerState(new(1)) is not { DragSource: { } source } state) { return; }

            e.Handled = _input.CancelDrag(state.Sample.Id, source);
        });
    }

    internal event Action? Changed;

    internal string Status =>
        $"hover={_hover}  clicks={_clicks}  route={_tunnel}/{_bubble}  tabs={_tabs}  wheel={_wheels}  " +
        $"point={_pointUpdates}  pan={_panUpdates}  done={_completed}  cancel={_cancelled}  text={_lastText}";

    private string WindowStatus => $"{Status}  x={_lastPosition.X:F1} y={_lastPosition.Y:F1}";

    internal SplineCurve2D Curve => _plot.Curve;
    internal Visual FirstHandle => _handles[0];
    internal Visual Canvas => _canvas;

    internal static void Run()
    {
        using IPlatformBackend backend = WindowsPlatform.CreateBackend();
        backend.Initialize();
        using IPlatformWindow window = backend.CreateWindow(new()
        {
            Title = "ProjectPD M4 Input",
            InitialClientSize = new(ViewportSize.Width, ViewportSize.Height)
        });
        using var tree = new VisualTree(backend.Dispatcher);
        using var input = new InputManager(tree);
        var lab = new InteractiveLaboratory(tree, input);
        using IDisposable host = WindowsRetainedRendering.Attach(window, tree,
            SkiaRendering.CreateCpuRenderer(), Background, input);
        window.Closed += (_, _) => backend.Dispatcher.RequestStop();
        lab.Changed += () => window.Title = $"ProjectPD M4 Input | {lab.WindowStatus}";
        window.IsVisible = true;
        backend.Dispatcher.Run();
    }

    private void WireHandle(HandleVisual handle)
    {
        WireHover(handle, $"P{handle.Index + 1}");
        handle.AddHandler(InputEvents.PointerPressed, (_, e) =>
        {
            if (e.ChangedButton == PointerButton.Primary)
            {
                _input.TryBeginDrag(e.Sample.Id, handle, e.ChangedButton);
            }
        });
        handle.AddHandler(InputEvents.FocusGained, (_, _) => handle.InvalidateRender());
        handle.AddHandler(InputEvents.FocusLost, (_, _) => handle.InvalidateRender());
        handle.AddHandler(InputEvents.DragStarted, (_, e) =>
        {
            _pointStart = Curve.ControlPoints[handle.Index];
            if (e.TryGetPosition(_plot, out Point2D local))
            {
                _grabOffset = new(_pointStart.X - local.X, _pointStart.Y - local.Y);
            }
            handle.InvalidateRender();
        });
        handle.AddHandler(InputEvents.DragUpdated, (_, e) =>
        {
            if (!e.TryGetPosition(_plot, out Point2D local)) { return; }

            MovePoint(handle.Index, new(local.X + _grabOffset.X, local.Y + _grabOffset.Y));
            _pointUpdates++;
            Refresh();
        });
        handle.AddHandler(InputEvents.PointerReleased, (_, e) =>
        {
            if (e.ChangedButton == PointerButton.Primary &&
                ReferenceEquals(_input.GetPointerState(e.Sample.Id)?.Over, handle) &&
                ReferenceEquals(_input.GetPressedVisual(e.Sample.Id, PointerButton.Primary), handle))
            {
                _clicks++;
                Refresh();
            }
        });
        handle.AddHandler(InputEvents.DragCompleted, (_, _) => { handle.InvalidateRender(); _completed++; Refresh(); });
        handle.AddHandler(InputEvents.DragCanceled, (_, e) =>
        {
            MovePoint(handle.Index, _pointStart);
            handle.InvalidateRender();
            ReportCancellation(e.CancelReason);
        });
    }

    internal void MovePoint(int index, Point2D value)
    {
        Point2D[] points = Curve.ControlPoints.ToArray();
        if (points[index] == value) { return; }

        points[index] = value;
        _plot.Curve = new(Curve.Definition, points, Curve.IsClosed);
        SetHandleTransform(index, value);
        _plot.InvalidateRender();
    }

    private void SetHandleTransform(int index, Point2D value) =>
        _handles[index].LocalTransform = new(0.75, 0.75, -0.75, 0.75, value.X, value.Y);

    private void ApplyCamera() => _plot.LocalTransform = new(_zoom, 0, 0, _zoom, _pan.X, _pan.Y);

    private void WireHover(Visual visual, string name)
    {
        visual.AddHandler(InputEvents.PointerEntered, (_, _) =>
        {
            _hover = name;
            if (visual is HandleVisual handle) { handle.Hovered = true; handle.InvalidateRender(); }
            Refresh();
        });
        visual.AddHandler(InputEvents.PointerExited, (_, _) =>
        {
            _hover = "outside";
            if (visual is HandleVisual handle) { handle.Hovered = false; handle.InvalidateRender(); }
            _status.InvalidateRender();
        });
    }

    private void ReportCancellation(PointerChangeReason? reason)
    {
        _cancelled++;
        if (reason is PointerChangeReason.WindowDestroyed or PointerChangeReason.TreeDisposed or PointerChangeReason.AttachmentDisposed)
        {
            return;
        }
        Refresh();
    }

    private void Refresh()
    {
        _status.InvalidateRender();
        Changed?.Invoke();
    }

    private void DrawHeader(DrawingContext drawing, Rect2D _)
    {
        Label(drawing, "Weighted spline input diagnostic", 0, 0, 23, Ink);
        Label(drawing, "Drag a diamond to edit. Drag empty space or use middle mouse to pan.", 0, 31, 13, Muted);
        Label(drawing, "Wheel zooms. Tab changes focus. Escape restores the active drag’s starting position.", 0, 49, 13, Muted);
    }

    private void Label(DrawingContext drawing, string text, double x, double y, double size, SolidBrush brush) =>
        drawing.DrawText(_text.Layout(text, _fonts, new(new(_face, size))), new(x, y), brush);

    private sealed class TextVisual(Action<DrawingContext, Rect2D> draw) : LayoutElement
    {
        protected override void OnRender(DrawingContext context, Rect2D localBounds) => draw(context, localBounds);
    }

    private sealed class CanvasSurface : LayoutElement
    {
        protected override void OnRender(DrawingContext context, Rect2D bounds)
        {
            context.FillRectangle(bounds, Paper);
            for (double x = 0; x < bounds.Width; x += 28)
            {
                context.DrawLine(new(new(x, 0), new(x, bounds.Height)), Grid, Thin);
            }
            for (double y = 0; y < bounds.Height; y += 28)
            {
                context.DrawLine(new(new(0, y), new(bounds.Width, y)), Grid, Thin);
            }
        }
    }

    private sealed class PlotVisual(SplineCurve2D curve) : Visual
    {
        internal SplineCurve2D Curve { get; set; } = curve;

        protected override void OnRender(DrawingContext context, Rect2D localBounds)
        {
            IReadOnlyList<Point2D> points = Curve.ControlPoints;
            for (int index = 1; index < points.Count; index++)
            {
                context.DrawLine(new(points[index - 1], points[index]), Muted, Thin);
            }
            var segment = new CurvePathSegment2D(Curve);
            var path = new Path2D([new(segment.Start, [segment])]);
            context.StrokePath(path, Accent, CurveStroke);
        }
    }

    private sealed class HandleVisual(InputManager input, int index) : Visual
    {
        internal int Index { get; } = index;
        internal bool Hovered { get; set; }

        protected override Rect2D GetLocalBounds() => new(-13, -13, 26, 26);

        protected override void OnRender(DrawingContext context, Rect2D localBounds)
        {
            bool focused = ReferenceEquals(input.FocusedVisual, this);
            context.FillPath(HandleGeometry, Hovered || focused ? Highlight : Paper);
            context.StrokePath(HandleGeometry, Ink, focused ? CurveStroke : Thin);
        }
    }
}

