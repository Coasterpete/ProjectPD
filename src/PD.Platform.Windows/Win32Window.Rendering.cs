using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using PD.Core;
using PD.Platform;
using PD.Rendering;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal sealed partial class Win32Window
{
    private RenderAttachment? _rendering;
    private bool _painting;
    private PaintStruct _outerPaint;
    private bool _outerPaintAcquired;
    private int _windowPositionDepth;
    private nuint _nextRestoreTimerId = 0x50440000;

    internal IWindowRenderAttachment AttachRendering(
        ICpuRenderer renderer, PortableFrame frame, Func<nint, int>? invalidate = null,
        RetainedFrameSource? retained = null)
    {
        nint hwnd = Handle;
        if (_rendering is not null)
        {
            throw new InvalidOperationException("The window already has a rendering attachment.");
        }

        var attachment = new RenderAttachment(this, renderer, frame, invalidate, retained);
        _rendering = attachment;
        try
        {
            ObserveRenderingTarget(hwnd);
            return attachment;
        }
        catch (Exception failure)
        {
            try
            {
                attachment.Dispose();
            }
            catch (Exception cleanupFailure)
            {
                Win32CallbackErrors.AddSecondary(failure, cleanupFailure);
            }
            throw;
        }
    }

    private bool IsGeometryStable => !_processingGeometry && _windowPositionDepth == 0;

    private RenderViewport? MeasureRenderViewport(nint hwnd)
    {
        if (!HasLiveAssociation(hwnd) || !IsGeometryStable ||
            NativeMethods.IsWindowVisible(hwnd) == 0 || NativeMethods.IsIconic(hwnd) != 0)
        {
            return null;
        }

        // The window procedure runs in the HWND's DPI context. A call from outside
        // the procedure uses the same scoped measurement as public window geometry.
        PixelSize pixels = GetClientSizeInNativePixels();
        if (pixels.Width == 0 || pixels.Height == 0)
        {
            return null;
        }

        double scale = ScaleFactor;
        WindowSize logical = Win32DisplayScaling.ToLogicalSize(pixels, scale);
        return new RenderViewport(logical.Width, logical.Height, pixels.Width, pixels.Height, scale);
    }

    private void ObserveRenderingTarget(nint hwnd)
    {
        if (_rendering is { } attachment && IsGeometryStable)
        {
            RenderViewport? viewport = MeasureRenderViewport(hwnd);
            if (_input is null)
            {
                Observe();
            }
            else
            {
                InteractionDispatch.Current.Run(Observe);
            }

            void Observe()
            {
                attachment.ObserveViewport(viewport);
                attachment.ObserveRestore(hwnd, viewport is not null);
                attachment.QueuePaint(hwnd);
            }
        }
    }

    private void DetachRenderingForDestruction()
    {
        if (EndOuterPaint(_handle) is { } endFailure)
        {
            Win32CallbackErrors.Capture(endFailure, _backend);
        }

        try
        {
            _rendering?.Dispose();
        }
        catch (Exception failure)
        {
            Win32CallbackErrors.Capture(failure, _backend);
        }
    }

    private void Paint(nint hwnd, RenderAttachment attachment)
    {
        if (NativeMethods.GetUpdateRect(hwnd, 0, 0) == 0)
        {
            attachment.ClearOutstandingInvalidation();
            attachment.QueuePaint(hwnd);
            return;
        }

        bool outer = !_painting;
        if (outer)
        {
            _painting = true;
            attachment.BeginFrame();
        }

        Exception? failure = null;
        try
        {
            InputPaintTarget? fullUpdate = outer ? attachment.EnsureInputUpdate(hwnd) : null;
            nint dc = NativeMethods.BeginPaint(hwnd, out PaintStruct paint);
            if (dc == 0)
            {
                var beginFailure = NativeMethods.Error(nameof(NativeMethods.BeginPaint), Marshal.GetLastPInvokeError());
                if (HasLiveAssociation(hwnd) && NativeMethods.ValidateRect(hwnd, 0) == 0)
                {
                    Win32CallbackErrors.AddSecondary(beginFailure,
                        NativeMethods.Error(nameof(NativeMethods.ValidateRect), Marshal.GetLastPInvokeError()));
                }
                throw beginFailure;
            }

            if (outer)
            {
                _outerPaint = paint;
                _outerPaintAcquired = true;
            }

            try
            {
                if (outer)
                {
                    attachment.DrawAndPresent(hwnd, dc, fullUpdate);
                }
                else
                {
                    attachment.DeferPaint();
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                Exception? endFailure = outer ? EndOuterPaint(hwnd) : EndNativePaint(hwnd, in paint);
                if (endFailure is not null)
                {
                    Win32CallbackErrors.Record(ref failure, endFailure);
                }
            }
        }
        catch (Exception exception)
        {
            Win32CallbackErrors.Record(ref failure, exception);
        }
        finally
        {
            if (outer)
            {
                try { attachment.CompleteInputFrame(hwnd, failure is null); }
                catch (Exception exception) { Win32CallbackErrors.Record(ref failure, exception); }
            }
            if (failure is not null)
            {
                attachment.BlockRetry();
                if (attachment.CancelRestorePaint(hwnd) is { } timerFailure)
                {
                    Win32CallbackErrors.Record(ref failure, timerFailure);
                }
            }

            if (outer)
            {
                try
                {
                    attachment.EndFrame();
                }
                catch (Exception exception)
                {
                    Win32CallbackErrors.Record(ref failure, exception);
                }
                finally
                {
                    _painting = false;
                }

                try
                {
                    ObserveRenderingTarget(hwnd);
                }
                catch (Exception exception)
                {
                    Win32CallbackErrors.Record(ref failure, exception);
                }
            }
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    private Exception? EndOuterPaint(nint hwnd)
    {
        if (!_outerPaintAcquired)
        {
            return null;
        }

        // A reentrant destroy ends the DC lease while the HWND still exists.
        _outerPaintAcquired = false;
        return EndNativePaint(hwnd, in _outerPaint);
    }

    private Exception? EndNativePaint(nint hwnd, in PaintStruct paint)
    {
        if (NativeMethods.EndPaint(hwnd, in paint) != 0)
        {
            return null;
        }

        int error = Marshal.GetLastPInvokeError();
        // Destruction can occur inside BeginPaint before it returns the lease.
        const int invalidWindowHandle = 1400;
        return error == invalidWindowHandle && !ReferenceEquals(FindAssociatedWindow(hwnd), this)
            ? null
            : NativeMethods.Error(nameof(NativeMethods.EndPaint), error);
    }

    private readonly record struct InputPaintTarget(RenderViewport Viewport, ulong Generation);

    private sealed class RenderAttachment(
        Win32Window owner, ICpuRenderer renderer, PortableFrame frame, Func<nint, int>? invalidate,
        RetainedFrameSource? retained)
        : IWindowRenderAttachment
    {
        private PortableFrame _frame = frame;
        private ICpuRenderSurface? _surface;
        private PixelSize _surfaceSize;
        private RenderViewport? _viewport;
        private ulong _requested = 1;
        private ulong _presented;
        private ulong _targetGeneration;
        private bool _invalidationOutstanding;
        private bool _retryBlocked;
        private bool _frameActive;
        private bool _retainedPreparationDeferred;
        private bool _detached;
        private bool _wasMinimized;
        private nuint _restoreTimerId;
        private AcceptedInputFrame? _acceptedInput;
        internal VisualSnapshot? PresentedChromeSnapshot => _acceptedInput?.Snapshot;
        private bool RequiresFullSnapshot => retained?.HasInput == true ||
            (retained is not null && owner._chromeOptions?.Chrome == WindowChromeMode.Custom);
        private AcceptedInputFrame? _candidateInput;
        private bool _inputTransferAttempted;

        private readonly record struct AcceptedInputFrame(VisualSnapshot Snapshot, PortableFrame Frame,
            RenderViewport Viewport, ulong Target, ulong Request);

        public void SetFrame(PortableFrame frame)
        {
            VerifyLive();
            WindowsRendering.ValidateWindowFrame(frame);
            _frame = frame;
            Invalidate();
        }

        public void Invalidate()
        {
            VerifyLive();
            RequestFrame();
            owner.ObserveRenderingTarget(owner._handle);
        }

        public void Dispose()
        {
            owner.VerifyRenderingAccess();
            if (_detached)
            {
                return;
            }

            _detached = true;
            _acceptedInput = null;
            _candidateInput = null;
            if (ReferenceEquals(owner._rendering, this))
            {
                owner._rendering = null;
            }
            Exception? failure = CancelRestorePaint(owner._handle);
            try { retained?.Detach(); }
            catch (Exception exception) { Win32CallbackErrors.Record(ref failure, exception); }
            if (!_frameActive)
            {
                try
                {
                    ReleaseSurface();
                }
                catch (Exception exception)
                {
                    Win32CallbackErrors.Record(ref failure, exception);
                }
            }

            if (failure is not null)
            {
                ExceptionDispatchInfo.Throw(failure);
            }
        }

        internal void ObserveRestore(nint hwnd, bool eligible)
        {
            if (!eligible)
            {
                _wasMinimized |= NativeMethods.IsIconic(hwnd) != 0;
                if (CancelRestorePaint(hwnd) is { } failure)
                {
                    ExceptionDispatchInfo.Throw(failure);
                }
                return;
            }

            if (!_wasMinimized)
            {
                return;
            }

            _wasMinimized = false;
            // DWM can replace the restored client backing after the first valid GDI transfer.
            // Keep one later invalidation for this restore, even if the first paint succeeds.
            const uint restoreFollowUpMilliseconds = 350;
            nuint id = ++owner._nextRestoreTimerId;
            if (NativeMethods.SetTimer(hwnd, id, restoreFollowUpMilliseconds, 0) == 0)
            {
                throw NativeMethods.Error(nameof(NativeMethods.SetTimer), 0);
            }

            _restoreTimerId = id;
        }

        internal bool HandleRestoreTimer(nint hwnd, nuint id)
        {
            if (id == 0 || id != _restoreTimerId)
            {
                return false;
            }

            if (CancelRestorePaint(hwnd) is { } failure)
            {
                ExceptionDispatchInfo.Throw(failure);
            }

            RequestFrame();
            owner.ObserveRenderingTarget(hwnd);
            return true;
        }

        internal Exception? CancelRestorePaint(nint hwnd)
        {
            nuint id = _restoreTimerId;
            if (id == 0)
            {
                return null;
            }

            _restoreTimerId = 0;
            if (NativeMethods.KillTimer(hwnd, id) == 0)
            {
                return NativeMethods.Error(nameof(NativeMethods.KillTimer), 0);
            }

            return null;
        }

        internal void ObserveViewport(RenderViewport? viewport)
        {
            if (_viewport == viewport)
            {
                return;
            }

            _viewport = viewport;
            _targetGeneration++;
            _acceptedInput = null;
            RequestFrame();
            retained?.Input?.ObserveViewport(viewport);
            if (viewport is null)
            {
                _invalidationOutstanding = false;
            }
        }

        internal void QueuePaint(nint hwnd)
        {
            if (_detached || owner._painting || !owner.IsGeometryStable || _viewport is null ||
                _invalidationOutstanding || _retryBlocked || _retainedPreparationDeferred || _requested == _presented)
            {
                return;
            }

            int result = invalidate is null ? NativeMethods.InvalidateRect(hwnd, 0, 0) : invalidate(hwnd);
            if (result == 0)
            {
                retained?.AcknowledgeRequest();
                _retryBlocked = true;
                throw NativeMethods.Error(nameof(NativeMethods.InvalidateRect), Marshal.GetLastPInvokeError());
            }

            _invalidationOutstanding = true;
        }

        internal void ClearOutstandingInvalidation() => _invalidationOutstanding = false;

        internal void BeginFrame()
        {
            retained?.AcknowledgeRequest();
            _invalidationOutstanding = false;
            _frameActive = true;
        }

        internal void DeferPaint()
        {
            _invalidationOutstanding = false;
            RequestFrame();
        }

        internal void BlockRetry()
        {
            retained?.AcknowledgeRequest();
            if (_requested == _presented)
            {
                _requested++;
            }
            _retryBlocked = true;
        }

        internal void EndFrame()
        {
            _frameActive = false;
            if (_detached)
            {
                ReleaseSurface();
            }
        }

        internal InputPaintTarget? EnsureInputUpdate(nint hwnd)
        {
            if (!RequiresFullSnapshot || (_acceptedInput is not null && _requested == _presented) ||
                owner.MeasureRenderViewport(hwnd) is not { } viewport)
            {
                return null;
            }

            // An exposure can be the first retry after a failure. Promote the update region
            // before obtaining the paint DC, whose clip otherwise only covers that exposure.
            if (NativeMethods.InvalidateRect(hwnd, 0, 0) == 0)
            {
                throw NativeMethods.Error(nameof(NativeMethods.InvalidateRect), Marshal.GetLastPInvokeError());
            }
            var client = new PixelSize(viewport.PixelWidth, viewport.PixelHeight);
            if (Win32Presentation.UpdateCoversClient(hwnd, client)) { return new(viewport, _targetGeneration); }

            BlockRetry();
            return null;
        }

        internal void CompleteInputFrame(nint hwnd, bool paintSucceeded)
        {
            AcceptedInputFrame? candidate = _candidateInput;
            bool attempted = _inputTransferAttempted;
            _candidateInput = null;
            _inputTransferAttempted = false;
            if (!attempted || _detached) { return; }
            var input = retained?.Input;

            if (paintSucceeded && candidate is { } frame && _targetGeneration == frame.Target &&
                owner.MeasureRenderViewport(hwnd) == frame.Viewport)
            {
                _acceptedInput = frame;
                _presented = frame.Request;
                _retryBlocked = false;
                if (input?.IsEnabled == true) { input.Presented(frame.Snapshot); }
            }
            else
            {
                _acceptedInput = null;
                if (input?.IsEnabled == true) { input.PresentationFailed(); }
                BlockRetry();
            }
        }

        internal void DrawAndPresent(nint hwnd, nint dc, InputPaintTarget? fullUpdateTarget)
        {
            if (_detached)
            {
                return;
            }

            if (!owner.IsGeometryStable)
            {
                DeferPaint();
                return;
            }

            ObserveViewport(owner.MeasureRenderViewport(hwnd));
            if (_viewport is not { } viewport)
            {
                return;
            }

            int visibleScanLines = Win32Presentation.VisibleClipHeight(dc);
            if (visibleScanLines == 0)
            {
                BlockRetry();
                return;
            }

            if (retained is not null && (VisualTree.IsPreparingOnThread || Visual.IsDeliveringLifecycle))
            {
                DeferRetainedPreparation();
                return;
            }

            _retainedPreparationDeferred = false;
            ulong requested = _requested;
            ulong target = _targetGeneration;
            PortableFrame? frame = _frame;
            VisualSnapshot? inputSnapshot = null;
            bool inputEnabled = RequiresFullSnapshot;
            bool fullUpdate = fullUpdateTarget == new InputPaintTarget(viewport, target);
            if (inputEnabled && !fullUpdate)
            {
                if (_acceptedInput is not { } accepted || accepted.Target != target) { return; }
                frame = accepted.Frame;
            }
            else if (retained is not null)
            {
                frame = retained.Prepare(viewport, () => IsCurrent(hwnd, viewport, requested, target), out inputSnapshot);
                if (frame is null || !IsCurrent(hwnd, viewport, requested, target)) { return; }
            }
            var size = new PixelSize(viewport.PixelWidth, viewport.PixelHeight);
            if (_surface is null || _surfaceSize != size)
            {
                ICpuRenderSurface replacement = renderer.CreateSurface(size.Width, size.Height);
                ICpuRenderSurface? previous = _surface;
                _surface = replacement;
                _surfaceSize = size;
                previous?.Dispose();
            }

            if (!IsCurrent(hwnd, viewport, requested, target))
            {
                return;
            }

            _surface.Draw(frame, viewport);
            if (!IsCurrent(hwnd, viewport, requested, target))
            {
                return;
            }

            int stride = _surface.Stride;
            ReadOnlySpan<byte> pixels = _surface.GetPixels();
            if (!IsCurrent(hwnd, viewport, requested, target))
            {
                return;
            }

            if (inputEnabled && fullUpdate) { _inputTransferAttempted = true; }
            int requiredScanLines = inputEnabled && fullUpdate ? Math.Min(size.Height, visibleScanLines) : 1;
            if (Win32Presentation.Transfer(dc, size.Width, size.Height, stride, pixels, requiredScanLines))
            {
                if (!inputEnabled)
                {
                    _presented = requested;
                    _retryBlocked = false;
                }
                else if (fullUpdate && inputSnapshot is not null)
                {
                    _candidateInput = new(inputSnapshot, frame, viewport, target, requested);
                }
            }
            else { BlockRetry(); }
        }

        private void DeferRetainedPreparation()
        {
            DeferPaint();
            if (_retainedPreparationDeferred) { return; }

            _retainedPreparationDeferred = true;
            try
            {
                // Retained application callbacks are active on this UI thread. Resume when
                // control returns to the normal dispatcher. Do not pump the FIFO here.
                retained!.PostResume(ResumeRetainedPreparation);
            }
            catch
            {
                _retainedPreparationDeferred = false;
                throw;
            }
        }

        private void ResumeRetainedPreparation()
        {
            if (_detached || !_retainedPreparationDeferred) { return; }

            _retainedPreparationDeferred = false;
            owner.ObserveRenderingTarget(owner._handle);
        }

        private bool IsCurrent(nint hwnd, RenderViewport viewport, ulong requested, ulong target) =>
            !_detached && _requested == requested && _targetGeneration == target &&
            owner.MeasureRenderViewport(hwnd) == viewport;

        private void VerifyLive()
        {
            owner.VerifyRenderingAccess();
            ObjectDisposedException.ThrowIf(_detached, this);
        }

        private void RequestFrame()
        {
            _requested++;
            _retryBlocked = false;
        }

        private void ReleaseSurface()
        {
            ICpuRenderSurface? surface = _surface;
            _surface = null;
            surface?.Dispose();
        }
    }
}
