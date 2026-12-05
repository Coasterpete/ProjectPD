using System.Runtime.InteropServices;
using PD.Geometry;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using static PD.Rendering.DrawingCommand;

namespace PD.Rendering;

public sealed class DrawingContext
{
    private readonly Thread _owner = Thread.CurrentThread;
    private readonly List<DrawingCommand> _commands = [];
    private readonly Stack<(Affine2D Transform, bool Recorded)> _transforms = new();
    private Affine2D _localToScene = Affine2D.Identity;
    private bool _finished;

    public DrawingContext() { }

    public void FillRectangle(Rect2D bounds, DrawingBrush brush) =>
        Record(new Rectangle(bounds, brush, null));

    public void StrokeRectangle(Rect2D bounds, DrawingBrush brush, StrokeStyle style) =>
        Record(new Rectangle(bounds, brush, style), requiresStroke: true);

    public void FillRoundedRectangle(RoundedRect2D shape, DrawingBrush brush) =>
        Record(new RoundedRectangle(shape, brush, null));

    public void StrokeRoundedRectangle(RoundedRect2D shape, DrawingBrush brush, StrokeStyle style) =>
        Record(new RoundedRectangle(shape, brush, style), requiresStroke: true);

    public void FillEllipse(Ellipse2D shape, DrawingBrush brush) =>
        Record(new Ellipse(shape, brush, null));

    public void StrokeEllipse(Ellipse2D shape, DrawingBrush brush, StrokeStyle style) =>
        Record(new Ellipse(shape, brush, style), requiresStroke: true);

    public void DrawLine(LineSegment2D line, DrawingBrush brush, StrokeStyle style) =>
        Record(new Line(line, brush, style), requiresStroke: true);

    public void FillPath(Path2D path, DrawingBrush brush) =>
        Record(new PathDraw(path, brush, null));

    public void StrokePath(Path2D path, DrawingBrush brush, StrokeStyle style) =>
        Record(new PathDraw(path, brush, style), requiresStroke: true);

    public void DrawScalarFunction(IScalarFunction function, ParameterInterval domain,
        DrawingBrush brush, StrokeStyle stroke, ScalarPlotErrorBound? errorBound = null)
    {
        VerifyOpen();
        ArgumentNullException.ThrowIfNull(function);
        domain.RequirePositive(nameof(domain));
        function.Domain.RequireArgument(domain.Minimum, nameof(domain));
        function.Domain.RequireArgument(domain.Maximum, nameof(domain));
        Record(new ScalarPlot(function, domain, errorBound, brush, stroke), requiresStroke: true);
    }

    public void DrawText(TextLayout layout, Point2D origin, DrawingBrush brush)
    {
        VerifyOpen();
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(brush);
        _commands.Add(new TextDraw(layout, origin, brush));
    }

    public void DrawImage(RasterImage image, Rect2D destination,
        ImageFilter filter = ImageFilter.Linear, double opacity = 1)
    {
        VerifyOpen();
        ArgumentNullException.ThrowIfNull(image);
        DrawImage(image, new(0, 0, image.PixelWidth, image.PixelHeight), destination, filter, opacity);
    }

    public void DrawImage(RasterImage image, ImagePixelRect source, Rect2D destination,
        ImageFilter filter = ImageFilter.Linear, double opacity = 1)
    {
        VerifyOpen();
        ArgumentNullException.ThrowIfNull(image);
        if (!Enum.IsDefined(filter)) { throw new ArgumentOutOfRangeException(nameof(filter)); }
        if (source.Width <= 0 || source.Height <= 0 ||
            source.Width > image.PixelWidth - source.X || source.Height > image.PixelHeight - source.Y)
        {
            throw new ArgumentOutOfRangeException(nameof(source), "The source must be inside the image.");
        }
        _commands.Add(new ImageDraw(image, source, destination, filter, AssetInput.Opacity(opacity, nameof(opacity))));
    }

    public void DrawVectorAsset(VectorAsset asset, Rect2D destination, VectorFit fit = VectorFit.Contain,
        double opacity = 1)
    {
        VerifyOpen();
        ArgumentNullException.ThrowIfNull(asset);
        if (!Enum.IsDefined(fit)) { throw new ArgumentOutOfRangeException(nameof(fit)); }
        _commands.Add(new VectorDraw(asset, destination, fit, AssetInput.Opacity(opacity, nameof(opacity))));
    }

    /// <summary>Records a grid whose display density is resolved at the frame's physical scale.</summary>
    public void DrawGrid(Rect2D viewport, GridAppearance appearance)
    {
        VerifyOpen();
        ArgumentNullException.ThrowIfNull(appearance);
        if (!appearance.IsValid) { throw new ArgumentOutOfRangeException(nameof(appearance)); }
        if (viewport.Width > 0 && viewport.Height > 0 && appearance.Pattern != GridPattern.None && appearance.Opacity > 0)
        {
            _commands.Add(new GridDraw(viewport, appearance));
        }
    }

    public void PushTransform(Affine2D localToParent)
    {
        VerifyOpen();
        Affine2D composition = localToParent.Then(_localToScene);
        Push(new Transform(localToParent), composition);
    }

    /// <summary>
    /// Maps subsequent geometry, fills, and clips through <paramref name="geometryToLocal"/>. Stroke widths, caps,
    /// joins, and miter limits stay in the current local space. Pop the scope with <see cref="Pop"/>.
    /// </summary>
    internal void PushGeometryTransform(Affine2D geometryToLocal)
    {
        VerifyOpen();
        Affine2D composition = geometryToLocal.Then(_localToScene);
        Push(new GeometryTransform(geometryToLocal), composition);
    }

    public void PushClip(Rect2D bounds)
    {
        VerifyOpen();
        Push(new ClipRectangle(bounds), _localToScene);
    }

    public void PushClip(Path2D path)
    {
        VerifyOpen();
        ArgumentNullException.ThrowIfNull(path);
        Push(new ClipPath(path), _localToScene);
    }

    public void PushOpacity(double opacity)
    {
        VerifyOpen();
        opacity = AssetInput.Opacity(opacity, nameof(opacity));
        if (opacity == 1) { _transforms.Push((_localToScene, false)); }
        else { Push(new OpacityGroup(opacity), _localToScene); }
    }

    public void Pop()
    {
        VerifyOpen();
        if (_transforms.Count == 0)
        {
            throw new InvalidOperationException("The drawing state stack is empty.");
        }

        var previous = _transforms.Pop();
        if (previous.Recorded) { _commands.Add(Restore.Instance); }
        _localToScene = previous.Transform;
    }

    /// <summary>Records a complete command list under the current drawing transform and clip.</summary>
    public void DrawCommands(DrawingCommandList commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        Append(commands);
    }

    public DrawingCommandList Finish()
    {
        VerifyOpen();
        if (_transforms.Count != 0)
        {
            throw new InvalidOperationException("Pop all drawing states before finishing the recording.");
        }

        DrawingCommandList list = _commands.Count == 0
            ? new DrawingCommandList()
            : new DrawingCommandList(CollectionsMarshal.AsSpan(_commands));
        _finished = true;
        _commands.Clear();
        return list;
    }

    // The snapshot builder already validated the same accumulated logical transform.
    internal void PushRetainedTransform(Affine2D localToParent, Affine2D localToScene)
    {
        VerifyOpen();
        Push(new Transform(localToParent), localToScene);
    }

    // Local retained recordings are complete, balanced lists. Reuse their immutable commands.
    internal void Append(DrawingCommandList commands)
    {
        VerifyOpen();
        _commands.AddRange(commands.Commands);
    }

    private void Record(Draw command, bool requiresStroke = false)
    {
        VerifyOpen();
        ArgumentNullException.ThrowIfNull(command.Brush, "brush");
        if (command is PathDraw path)
        {
            ArgumentNullException.ThrowIfNull(path.Shape, nameof(path));
        }

        if (requiresStroke)
        {
            ArgumentNullException.ThrowIfNull(command.Style, "style");
        }

        _commands.Add(command);
    }

    private void Push(DrawingCommand command, Affine2D next)
    {
        // Reserve both slots before changing either collection.
        _commands.EnsureCapacity(checked(_commands.Count + 1));
        _transforms.EnsureCapacity(checked(_transforms.Count + 1));
        _commands.Add(command);
        _transforms.Push((_localToScene, true));
        _localToScene = next;
    }

    private void VerifyOpen()
    {
        if (Thread.CurrentThread != _owner)
        {
            throw new InvalidOperationException("Drawing contexts are confined to their creating thread.");
        }

        if (_finished)
        {
            throw new InvalidOperationException("The drawing context has already finished.");
        }
    }
}
