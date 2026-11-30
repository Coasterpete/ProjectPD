using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Skia;
using PD.Rendering.Text;

namespace PD.Samples.Rendering;

internal sealed class RetainedLaboratory
{
    private static readonly SolidBrush Ink = new(new(30, 40, 49));
    private static readonly SolidBrush Rule = new(new(168, 179, 184));
    private static readonly SolidBrush Paper = new(new(255, 255, 255));
    private static readonly SolidBrush Cell = new(new(232, 238, 241));
    private static readonly SolidBrush Guide = new(new(215, 224, 230));
    private static readonly SolidBrush Accent = new(new(54, 100, 123));
    private static readonly StrokeStyle Hairline = new(1);
    private static readonly Point2D Probe = new(71, 77);
    internal static readonly ColorRgba32 Background = new(243, 246, 247);

    private readonly TextLayoutEngine _text;
    private readonly FontCollection _fonts;
    private readonly FontFace _face;
    private readonly Canvas _canvas;
    private readonly Content _shape;
    private readonly Border _badge;
    private readonly Content _status;

    internal RetainedLaboratory()
    {
        var assets = new AssetLaboratory();
        _text = assets.Services.Text;
        _fonts = assets.Fonts;
        _face = assets.LoadFont("NotoSans-Regular.ttf");

        Root = new GridPanel
        {
            Rows = [new(GridUnit.Auto, 0), new(GridUnit.Star, 1), new(GridUnit.Auto, 0)],
            Padding = new(22),
            ClipToBounds = true,
            HitTestMode = HitTestMode.ChildrenOnly
        };
        var header = new StackPanel { Spacing = 5, Margin = new(0, 0, 0, 14), HitTestMode = HitTestMode.ChildrenOnly };
        header.AddChild(Label("Retained layout", 27));
        var badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HitTestMode = HitTestMode.ChildrenOnly };
        badges.AddChild(Badge("Grid + stacks"));
        _badge = Badge("Visible child");
        badges.AddChild(_badge);
        badges.AddChild(Badge("Logical units"));
        header.AddChild(badges);
        Root.AddChild(header);

        var middle = new GridPanel
        {
            Columns = [new(GridUnit.Star, 2, min: 180), new(GridUnit.Star, 1, min: 188)],
            Margin = new(0, 0, 0, 12),
            HitTestMode = HitTestMode.ChildrenOnly
        };
        GridPanel.SetRow(middle, 1);
        Root.AddChild(middle);

        var diagram = new GridPanel
        {
            Rows = [new(GridUnit.Auto, 0), new(GridUnit.Star, 1)],
            HitTestMode = HitTestMode.ChildrenOnly
        };
        diagram.AddChild(Label("Canvas and geometric hit probe", 17, new(0, 0, 0, 9)));
        var layers = new OverlayPanel { ClipToBounds = true, HitTestMode = HitTestMode.ChildrenOnly };
        GridPanel.SetRow(layers, 1);
        diagram.AddChild(layers);
        layers.AddChild(new Content(new(160, 120), DrawGuides) { HitTestMode = HitTestMode.None });
        _canvas = new Canvas { ClipToBounds = true, HitTestMode = HitTestMode.ChildrenOnly };
        layers.AddChild(_canvas);
        var polygon = new Path2D([new(new(4, 12),
            [new LinePathSegment2D(new(110, 12)), new LinePathSegment2D(new(110, 42)),
                new LinePathSegment2D(new(76, 42)), new LinePathSegment2D(new(76, 84)),
                new LinePathSegment2D(new(4, 84))], isClosed: true)]);
        _shape = new Content(new(120, 92), (draw, _) =>
        {
            draw.FillPath(polygon, Accent);
            draw.StrokePath(polygon, Ink, Hairline);
        })
        {
            HitTestMode = HitTestMode.Geometry,
            HitGeometry = polygon,
            ClipToBounds = true,
            LocalTransform = new(1, 0.08, -0.05, 1, 5, 1)
        };
        AddAt(_canvas, _shape, 24, 42);
        var curve = new Content(new(172, 105), (draw, bounds) => draw.DrawVectorAsset(assets.Native, bounds))
        {
            ClipToBounds = true,
            HitTestMode = HitTestMode.None
        };
        AddAt(_canvas, curve, 166, 29);
        AddAt(_canvas, new Content(new(14, 14), (draw, _) =>
        {
            var cross = new StrokeStyle(2);
            draw.DrawLine(new(new(0, 7), new(14, 7)), Paper, cross);
            draw.DrawLine(new(new(7, 0), new(7, 14)), Paper, cross);
            draw.StrokeEllipse(new(new(3, 3, 8, 8)), Ink, Hairline);
        }) { ZIndex = 5, HitTestMode = HitTestMode.None }, Probe.X - 7, Probe.Y - 7);
        AddAt(_canvas, Label("Transformed polygon", 12), 19, 145);
        AddAt(_canvas, Label("Certified rational spline", 12), 169, 145);

        middle.AddChild(Card(diagram, new(0, 0, 7, 0)));
        var column = new StackPanel { Spacing = 8, HitTestMode = HitTestMode.ChildrenOnly };
        column.AddChild(Label("Text and raster", 17));
        column.AddChild(Label("office AV   العربية   नमस्ते", 13));
        column.AddChild(new Content(new(138, 102), (draw, bounds) =>
            draw.DrawImage(assets.Image, assets.Image.FitWithin(bounds), ImageFilter.Nearest))
        {
            HorizontalAlignment = LayoutAlignment.Center,
            HitTestMode = HitTestMode.None
        });
        column.AddChild(Label("Image centered in a stack", 12));
        var assetsCard = Card(column, new(7, 0, 0, 0));
        GridPanel.SetColumn(assetsCard, 1);
        middle.AddChild(assetsCard);

        _status = Label("The fixed probe intersects the polygon. Resize the window to redistribute the grid.", 13);
        _status.ClipToBounds = true;
        GridPanel.SetRow(_status, 2);
        Root.AddChild(_status);
    }

    internal GridPanel Root { get; }

    internal string Hit(VisualSnapshot? snapshot) =>
        snapshot is not null && snapshot.TryConvertPoint(_canvas, null, Probe, out Point2D viewport) &&
        ReferenceEquals(snapshot.HitTest(viewport)?.Visual, _shape) ? "polygon" : "empty";

    internal static void Run(bool check)
    {
        using IPlatformBackend backend = WindowsPlatform.CreateBackend();
        backend.Initialize();
        IPlatformDispatcher dispatcher = backend.Dispatcher;
        using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions
        {
            Title = "ProjectPD — Retained layout",
            InitialClientSize = new(790, 485)
        });
        var scene = new RetainedLaboratory();
        using var tree = new VisualTree(dispatcher) { Root = scene.Root };
        using IDisposable attachment = WindowsRetainedRendering.Attach(window, tree,
            SkiaRendering.CreateCpuRenderer(), Background);

        window.Closed += (_, _) => dispatcher.RequestStop();
        window.SizeChanged += (_, _) => dispatcher.Post(UpdateTitle);
        window.ScaleChanged += (_, _) => dispatcher.Post(UpdateTitle);
        window.IsVisible = true;

        dispatcher.Post(() =>
        {
            PaintNow(window);
            UpdateTitle();
            if (check)
            {
                scene.Verify(tree, window);
                window.Close();
            }
        });
        using Timer? hide = check ? null : Schedule(2100, () =>
        {
            scene._badge.Visibility = Visibility.Hidden;
            scene.SetStatus("Hidden child keeps its slot. The fixed probe still intersects the polygon.");
        });
        using Timer? collapse = check ? null : Schedule(4100, () =>
        {
            scene.ChangeScene();
        });
        dispatcher.Run();

        void UpdateTitle()
        {
            if (!window.IsVisible) { return; }

            WindowSize size = window.ClientSize;
            window.Title = FormattableString.Invariant(
                $"ProjectPD — Retained layout | {size.Width:0.#} × {size.Height:0.#} logical | snapshot {tree.Snapshot?.Version ?? 0} | probe: {scene.Hit(tree.Snapshot)}");
        }

        Timer Schedule(int delay, Action update) => new(_ =>
        {
            try
            {
                dispatcher.Post(() =>
                {
                    update();
                    PaintNow(window);
                    UpdateTitle();
                });
            }
            catch (InvalidOperationException)
            {
                // Closing the window stops dispatcher admission.
            }
        }, null, delay, Timeout.Infinite);
    }

    internal static void PaintNow(Win32PlatformWindow window)
    {
        using var scope = new Win32CallbackErrors.Scope();
        if (NativeMethods.UpdateWindow(window.Handle) == 0)
        {
            throw new InvalidOperationException("The retained sample could not complete its native paint.");
        }
        Win32Window.ThrowPendingCallbackFailure();
    }

    private void Verify(VisualTree tree, Win32PlatformWindow window)
    {
        VisualSnapshot initial = tree.Snapshot ?? throw new InvalidOperationException("The initial paint did not prepare a snapshot.");
        if (Hit(initial) != "polygon")
        {
            initial.TryGetPlacement(_canvas, out VisualPlacement canvas);
            initial.TryGetPlacement(_shape, out VisualPlacement shape);
            initial.TryConvertPoint(_canvas, null, Probe, out Point2D viewport);
            initial.TryConvertPoint(_canvas, _shape, Probe, out Point2D local);
            FillClassification fill = GeometryQueries2D.ClassifyFill(_shape.HitGeometry!, local, new(1e-6));
            throw new InvalidOperationException(
                $"The initial hit probe missed at {viewport} ({local}, {fill}). Canvas {canvas}. Shape {shape}. " +
                $"Hit {initial.HitTest(viewport)?.Visual.GetType().Name ?? "none"}.");
        }

        int recordings = _shape.Recordings;
        ChangeScene();
        PaintNow(window);
        VisualSnapshot changed = tree.Snapshot!;
        if (Hit(changed) != "empty" || Hit(initial) != "polygon" ||
            changed.Version != initial.Version + 1 || _shape.Recordings != recordings ||
            changed.TryGetPlacement(_badge, out _))
        {
            throw new InvalidOperationException("The retained edit did not coalesce or preserve immutable drawing content.");
        }

        if (NativeMethods.SetWindowPos(window.Handle, 0, 0, 0, 925, 560,
            NativeConstants.SwpNoMove | NativeConstants.SwpNoZOrder | NativeConstants.SwpNoActivate) == 0)
        {
            throw new InvalidOperationException("The retained sample could not resize its native window.");
        }
        PaintNow(window);
        if (tree.Snapshot is not { } resized ||
            resized.ViewportSize != new Size2D(window.ClientSize.Width, window.ClientSize.Height) ||
            resized.ViewportSize.Width <= initial.ViewportSize.Width ||
            NativeMethods.GetUpdateRect(window.Handle, 0, 0) != 0)
        {
            throw new InvalidOperationException("The retained sample did not present a settled, resized frame.");
        }
    }

    private void ChangeScene()
    {
        for (int step = 0; step < 20; step++) { Canvas.SetLeft(_shape, 75 + step * 2); }
        _badge.Visibility = Visibility.Collapsed;
        SetStatus("Collapsed child releases its slot. A burst of canvas edits moved the polygon off the fixed probe.");
    }

    private void SetStatus(string text)
    {
        TextLayout layout = Shape(text, 13);
        _status.Update(new(layout.Measurement.AdvanceWidth, layout.Measurement.LogicalBounds.Height),
            (draw, _) => draw.DrawText(layout, default, Ink));
    }

    private Content Label(string text, double size, Thickness margin = default)
    {
        TextLayout layout = Shape(text, size);
        return new(new(layout.Measurement.AdvanceWidth, layout.Measurement.LogicalBounds.Height),
            (draw, _) => draw.DrawText(layout, default, Ink))
        {
            Margin = margin,
            HitTestMode = HitTestMode.None
        };
    }

    private TextLayout Shape(string text, double size) => _text.Layout(text, _fonts, new(new(_face, size),
        ["Noto Sans Arabic", "Noto Sans Devanagari"]));

    private Border Badge(string label) => new()
    {
        Padding = new(8, 4, 8, 4),
        Background = Cell,
        Child = Label(label, 12),
        HitTestMode = HitTestMode.ChildrenOnly
    };

    private static Border Card(LayoutElement content, Thickness margin) => new()
    {
        Background = Paper,
        BorderBrush = Rule,
        BorderThickness = 1,
        Margin = margin,
        Padding = new(14),
        Child = content,
        ClipToBounds = true,
        HitTestMode = HitTestMode.ChildrenOnly
    };

    private static void AddAt(Canvas canvas, LayoutElement item, double left, double top)
    {
        Canvas.SetLeft(item, left);
        Canvas.SetTop(item, top);
        canvas.AddChild(item);
    }

    private static void DrawGuides(DrawingContext draw, Rect2D bounds)
    {
        draw.FillRectangle(bounds, Cell);
        for (int x = 0; x < bounds.Width; x += 18)
        {
            draw.DrawLine(new(new(x + 0.5, 0), new(x + 0.5, bounds.Height)), Guide, Hairline);
        }
        for (int y = 0; y < bounds.Height; y += 18)
        {
            draw.DrawLine(new(new(0, y + 0.5), new(bounds.Width, y + 0.5)), Guide, Hairline);
        }
    }

    private sealed class Content(Size2D size, Action<DrawingContext, Rect2D> draw) : LayoutElement
    {
        internal int Recordings { get; private set; }

        internal void Update(Size2D extent, Action<DrawingContext, Rect2D> render)
        {
            size = extent;
            draw = render;
            InvalidateMeasure();
            InvalidateRender();
        }

        protected override Size2D MeasureOverride(LayoutConstraint available) => size;
        protected override void OnRender(DrawingContext context, Rect2D localBounds)
        {
            Recordings++;
            draw(context, localBounds);
        }
    }
}
