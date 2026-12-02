using PD.Core;
using PD.Input;
using PD.Platform;
using PD.Rendering;

namespace PD.Platform.Windows;

/// <summary>Attaches a retained visual tree to native Windows painting.</summary>
public static class WindowsRetainedRendering
{
    public static IDisposable Attach(IPlatformWindow window, VisualTree tree,
        CpuRenderer renderer, ColorRgba32 clearColor) =>
        AttachCore(window, tree, renderer, clearColor, null);

    public static IDisposable Attach(IPlatformWindow window, VisualTree tree,
        CpuRenderer renderer, ColorRgba32 clearColor, InputManager input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return AttachCore(window, tree, renderer, clearColor, input);
    }

    public static IDisposable Attach(IPlatformWindow window, VisualTree tree,
        CpuRenderer renderer, ColorRgba32 clearColor, InputManager input, bool enableAccessibility)
    {
        ArgumentNullException.ThrowIfNull(input);
        return AttachCore(window, tree, renderer, clearColor, input, enableAccessibility);
    }

    private static IDisposable AttachCore(IPlatformWindow window, VisualTree tree,
        CpuRenderer renderer, ColorRgba32 clearColor, InputManager? input, bool enableAccessibility = false)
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

        if (input is not null && !ReferenceEquals(input.Tree, tree))
        {
            throw new ArgumentException("The input manager must belong to the attached visual tree.", nameof(input));
        }

        return windowsWindow.AttachRetained(tree, renderer.Implementation, clearColor, input, enableAccessibility);
    }
}

internal sealed class RetainedFrameSource(VisualTree tree, ColorRgba32 clearColor, InputManager? input = null,
    bool enableAccessibility = false) : IDisposable
{
    private readonly Thread _owner = Thread.CurrentThread;
    private VisualTree? _tree = tree;
    private IWindowRenderAttachment? _attachment;
    private PortableFrame? _frame;
    private bool _requestPending;
    internal Win32Window.InputAttachment? Input { get; private set; }
    internal bool HasInput => Input?.IsEnabled == true;

    internal void Attach(Win32Window window, ICpuRenderer renderer)
    {
        VisualTree visualTree = _tree!;
        visualTree.Bind(this, Invalidate);
        try
        {
            if (input is not null) { Input = window.AttachInput(input, enableAccessibility); }
            _attachment = window.AttachRendering(renderer, new(new DrawingCommandList(), clearColor), retained: this);
        }
        catch (Exception failure)
        {
            try { Detach(); }
            catch (Exception cleanup) { Win32CallbackErrors.AddSecondary(failure, cleanup); }
            throw;
        }
    }

    internal void Detach()
    {
        _tree?.Unbind(this);
        _tree = null;
        _attachment = null;
        _frame = null;
        Win32Window.InputAttachment? inputAttachment = Input;
        Input = null;
        inputAttachment?.Close(PointerChangeReason.AttachmentDisposed);
    }

    internal PortableFrame? Prepare(RenderViewport viewport, Func<bool> targetStillCurrent, out VisualSnapshot? snapshot)
    {
        snapshot = _tree?.PrepareForHost(this,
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
