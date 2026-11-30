using PD.Core;
using PD.Platform;
using PD.Rendering;

namespace PD.Platform.Windows;

/// <summary>Attaches a retained visual tree to native Windows painting.</summary>
public static class WindowsRetainedRendering
{
    public static IDisposable Attach(IPlatformWindow window, VisualTree tree,
        CpuRenderer renderer, ColorRgba32 clearColor)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(renderer);
        if (window is not Win32PlatformWindow windowsWindow)
        {
            throw new ArgumentException("The window must belong to ProjectPD's Windows backend.", nameof(window));
        }
        if (clearColor.Alpha != byte.MaxValue)
        {
            throw new ArgumentException("Window frames require an opaque clear color.", nameof(clearColor));
        }

        return windowsWindow.AttachRetained(tree, renderer.Implementation, clearColor);
    }
}

internal sealed class RetainedFrameSource(VisualTree tree, ColorRgba32 clearColor) : IDisposable
{
    private readonly Thread _owner = Thread.CurrentThread;
    private VisualTree? _tree = tree;
    private IWindowRenderAttachment? _attachment;
    private PortableFrame? _frame;
    private bool _requestPending;

    internal void Attach(Win32Window window, ICpuRenderer renderer)
    {
        VisualTree visualTree = _tree!;
        visualTree.Bind(this, Invalidate);
        try
        {
            _attachment = window.AttachRendering(renderer, new(new DrawingCommandList(), clearColor), retained: this);
        }
        catch
        {
            Detach();
            throw;
        }
    }

    internal void Detach()
    {
        _tree?.Unbind(this);
        _tree = null;
        _attachment = null;
        _frame = null;
    }

    internal PortableFrame? Prepare(RenderViewport viewport, Func<bool> targetStillCurrent)
    {
        VisualSnapshot? snapshot = _tree?.PrepareForHost(this,
            new(viewport.LogicalWidth, viewport.LogicalHeight), targetStillCurrent);
        if (snapshot is null) { return null; }

        if (_frame is null || !ReferenceEquals(_frame.Commands, snapshot.Commands))
        {
            _frame = new(snapshot.Commands, clearColor);
        }
        return _frame;
    }

    internal void AcknowledgeRequest() => _requestPending = false;

    internal void PostResume(Action resume) => _tree?.Dispatcher.Post(resume);

    public void Dispose()
    {
        if (Thread.CurrentThread != _owner)
        {
            throw new InvalidOperationException("The attachment belongs to another thread.");
        }
        _attachment?.Dispose();
    }

    private void Invalidate()
    {
        if (_attachment is not { } attachment || _requestPending) { return; }

        _requestPending = true;
        try { attachment.Invalidate(); }
        catch
        {
            _requestPending = false;
            throw;
        }
    }
}
