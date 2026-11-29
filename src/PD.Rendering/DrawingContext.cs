using System.Runtime.InteropServices;
using PD.Geometry;
using static PD.Rendering.DrawingCommand;

namespace PD.Rendering;

public sealed class DrawingContext
{
    private readonly Thread _owner = Thread.CurrentThread;
    private readonly List<DrawingCommand> _commands = [];
    private readonly Stack<Affine2D> _transforms = new();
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

    public void PushTransform(Affine2D localToParent)
    {
        VerifyOpen();
        Affine2D composition = localToParent.Then(_localToScene);
        Push(new Transform(localToParent), composition);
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

    public void Pop()
    {
        VerifyOpen();
        if (_transforms.Count == 0)
        {
            throw new InvalidOperationException("The drawing state stack is empty.");
        }

        _commands.Add(Restore.Instance);
        _localToScene = _transforms.Pop();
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
        _transforms.Push(_localToScene);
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
