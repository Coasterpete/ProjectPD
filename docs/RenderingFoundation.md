# Rendering foundation

ProjectPD draws an immutable portable frame into a CPU surface and presents the completed pixels to a native window. The same frame runs offscreen. SkiaSharp converts ProjectPD commands to raster operations. ProjectPD retains the logical coordinates and curve parameters used to describe the scene. Future editable documents and generated C# use ProjectPD geometry and drawing contracts. [Vector geometry requirements](VectorGeometryRequirements.md)

## Projects and internal contracts

| Project | Role and dependencies |
| --- | --- |
| `PD.Platform` | Renderer-independent windowing, dispatcher, and geometry reporting. |
| `PD.Rendering` | Renderer-independent scene, viewport, and CPU pixel exchange. |
| `PD.Rendering.Skia` | CPU adapter referencing `PD.Rendering`, `SkiaSharp [4.158.0]`, and `SkiaSharp.NativeAssets.Win32 [4.158.0]`. |
| `PD.Platform.Windows` | Win32 windowing and GDI presentation. References `PD.Platform` and `PD.Rendering`. |
| `PD.Samples.Rendering` | Chooses Skia at startup and references the Windows adapter, shared exchange, and Skia adapter. |
| `PD.Tests` | References both platform projects, the shared exchange, and the Skia adapter. |

`PD.Rendering` grants internal access to the Windows adapter, Skia adapter, rendering sample, and tests. `PD.Platform.Windows` and `PD.Rendering.Skia` grant it to the rendering sample and tests. The existing windowing sample receives `PD.Rendering` through its Windows backend reference. The prototype adds zero exported types or public platform API members.

```text
PortableFrame(DrawingCommandList commands, ColorRgba32 clearColor,
              Affine2D? sceneToViewport = null)
RenderViewport(double LogicalWidth, double LogicalHeight,
               int PixelWidth, int PixelHeight, double ScaleFactor)
ICpuRenderer.CreateSurface(int pixelWidth, int pixelHeight) -> ICpuRenderSurface
ICpuRenderSurface.Draw(PortableFrame frame, RenderViewport viewport)
ICpuRenderSurface.GetPixels() -> ReadOnlySpan<byte>
ICpuRenderSurface.Stride -> int
ICpuRenderSurface.Dispose()
SkiaCpuRenderer()

WindowsRendering.Attach(IPlatformWindow window, ICpuRenderer renderer,
                        PortableFrame frame) -> IWindowRenderAttachment
IWindowRenderAttachment.SetFrame(PortableFrame frame)
IWindowRenderAttachment.Invalidate()
IWindowRenderAttachment.Dispose()
```

The frame defaults to an identity view. Its transform maps scene geometry to viewport logical units before the target's effective display scale is applied. The viewport and CPU surface supply target dimensions separately. The attachment stores the last frame and borrows the surface's pixels after each successful draw.

M3 composes retained local recordings into the existing command list and frame. The public retained attachment takes an opaque `CpuRenderer` selected by the application. Pixel exchange, replay conversion, and the original fixture continue through the internal contracts above. [Retained drawing and attachment](M3RetainedVisuals.md#drawing-hit-testing-and-native-paint)

### Original M2.2 fixture

```text
PrototypeColor(byte Red, byte Green, byte Blue, byte Alpha = 255)
PrototypePoint(float X, float Y)
PrototypeRect(float X, float Y, float Width, float Height)
PrototypeScene(PrototypeColor clearColor, ReadOnlySpan<PrototypeCommand> commands)
PrototypeScene.ClearColor -> PrototypeColor
PrototypeScene.Commands -> ReadOnlySpan<PrototypeCommand>
PrototypeDiagnosticScene.Create(bool alternate = false) -> PrototypeScene

PrototypeCommand variants
FillRectangle(PrototypeRect Bounds, PrototypeColor Color)
FillRoundedRectangle(PrototypeRect Bounds, float Radius, PrototypeColor Color)
FillEllipse(PrototypeRect Bounds, PrototypeColor Color)
StrokeLine(PrototypePoint Start, PrototypePoint End, float Width, PrototypeColor Color)
StrokeQuadratic(PrototypePoint Start, PrototypePoint Control, PrototypePoint End,
                float Width, PrototypeColor Color)
StrokeCubic(PrototypePoint Start, PrototypePoint Control1, PrototypePoint Control2,
            PrototypePoint End, float Width, PrototypeColor Color)
StrokeConic(PrototypePoint Start, PrototypePoint Control, PrototypePoint End,
            float Weight, float Width, PrototypeColor Color)
```

The scene copies commands and preserves their order. Coordinates, bounds, stroke widths, radii, and weights must be finite. A zero-area fill covers zero pixels. The corner radius lies between zero and half the shorter side. Zero radius gives square corners. Strokes use positive widths and butt caps. A segment with all points coincident covers zero area. Curves with coincident endpoints and distinct control points can still draw. Conics use positive middle weights and endpoint weights of one. The fixture includes a quarter circle of radius 78 logical units with a middle weight of `sqrt(1/2)`. The command names and floating-point representation are specific to the prototype.

## Pixel exchange and ownership

| Item | Contract |
| --- | --- |
| Orientation and channels | Top-down, upper-left origin. Byte order is blue, green, red, alpha. |
| Color and alpha | sRGB with premultiplied BGRA8 and source-over drawing. Offscreen clears may be transparent. Window frames composite onto an opaque clear before GDI transfer. |
| Stride | Exactly `checked(width × 4)` bytes. The presenter validates the stride and byte length before native access. |
| Allocation | Strictly positive physical dimensions, checked row and allocation sizes, at most 128 MiB per backing buffer. These checks precede allocation. |
| Ownership | The Skia adapter allocates native memory and creates a CPU Skia surface over it. The caller owns the disposable surface. Operations use the creating thread. Disposal releases the Skia surface before backing memory. Partial acquisition frees acquired storage. |
| Borrowing | `GetPixels()` returns a read-only span after a completed draw. Consume it synchronously before another draw, replacement, or disposal. A failed draw invalidates the previous borrow. Calls after disposal throw. |
| Resize | A new physical size acquires a replacement before releasing the old surface. Both buffers can be live during replacement, up to 256 MiB of backing storage per attachment. Scale-only changes rerender at the same physical size. |

Drawing validates finite nonnegative logical extents, finite positive scale representable by the raster adapter, and exact agreement between the viewport and surface in pixels. Each draw clears in pixel space and rasterizes logical vector commands at the current scale.

Each CPU surface owns bounded caches for certified paths, gradient shaders, text blobs, typefaces, and decoded image realizations. Native replay resources use the surface's thread affinity and are disposed on replacement or detach. Path and text reuse requires the exact device-space inputs used for numerical acceptance. Windows presentation continues to borrow a completed frame synchronously. [Cache ownership, limits, and measurements](PhaseDRendering.md)

## Native deployment and redistribution

The Skia adapter pins both stable packages to `[4.158.0]`. NuGet also resolves the managed package’s matching macOS native assets transitively. Windows RID output selects the matching Windows binary. The published archive contains a neutral .NET 10 managed DLL and Win32 x64, x86, and ARM64 DLLs.

Keep the upstream MIT text and native third-party notices with redistributed sample output. Both build and publish copy them to `ThirdParty/SkiaSharp/`. The native notices cover the Skia BSD license and other included material. The managed and Win32 package MIT files are byte-identical. ProjectPD’s own licensing is separate. The root `LICENSE` remains pending owner approval. [SkiaSharp release](https://github.com/mono/SkiaSharp/tree/v4.158.0) · [Win32 native package](https://www.nuget.org/packages/SkiaSharp.NativeAssets.Win32/4.158.0)

Phase C adds the managed Unicode analyzer to `PD.Rendering` and the pinned HarfBuzz bindings and native assets to `PD.Rendering.Skia`. The assembly graph, runtime asset selection, and notice requirements are documented with the portable resource APIs. [Phase C deployment](PhaseCAssets.md#ownership-limits-and-deployment)

See the [Windows presentation guide](WindowsPresentation.md) and [rendering sample guide](../samples/PD.Samples.Rendering/README.md).
