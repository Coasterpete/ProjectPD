# M2 Phase C typography and assets

ProjectPD records positioned text, decoded images, and editable vector assets in its existing drawing command list. Skia CPU rasterizes the commands, and the Windows adapter presents the completed pixel frame. Asset types and layout results use ProjectPD types throughout. Create the implementation services once at the application composition root with `PD.Rendering.Skia.SkiaAssetServices.Create()`.

## Typography

`PD.Rendering.Text` owns horizontal text layout. A `FontDescription` selects a captured face or requests a family, style, and logical size. `FontStyle` describes weight 1–1,000, normal/italic/oblique slant, and the nine OpenType width classes. Application faces are matched by width, slant, weight, and registration order. For system families, the system font manager supplies candidates. The application chooses its primary family and ordered fallback families.

The font loader copies each SFNT source, validates the selected directory and selected face, then obtains and checks the glyph count and units per em from the native providers. Supported inputs include TrueType and OpenType outlines, including CFF and indexed collections. Fonts with color tables are outside the Phase C outline subset. When available, authored OS/2 metadata supplies style. Face identity is the SHA-256 of the complete input and the selected face index. File and stream loads finish eagerly, and caller streams remain open. The default collection policy is application fonts only. System discovery is opt-in. A system candidate must expose a capturable face within the approved format and size limits. The capture belongs to the face and survives changes to system font configuration. System font bytes are never included with the samples or emitted by SVG export.

The managed Unicode analyzer supplies Unicode 18.0 paragraph levels, scripts, extended graphemes, and default line break opportunities. HarfBuzz shapes with script, bidi direction, language, and adjacent context. Fallback tries complete contextual runs first, then groups adjacent shaping clusters when no single face covers the run. Glyph zero in unresolved clusters is kept and marked. Default-ignorable shaping controls can have zero glyphs and remain in logical source ranges. Base direction is resolved per paragraph, with line-level reset and visual reordering. Shaping uses the actual line slice after a wrap and its adjacent run context. Wrap can keep long words intact or emergency-break between graphemes. Hard breaks include CRLF, CR, LF, VT, FF, NEL, and Unicode line and paragraph separators.

Grapheme ranges and shaping-cluster ranges are distinct UTF-16 spans. Scalars, including supplementary scalars, can span multiple code units. A cluster can contain multiple glyphs or several graphemes. Each line publishes runs and glyphs in visual order, with source ranges in logical order. Each glyph publishes its face-specific ID, logical origin, advance, offset, and cluster index. Origins already include offsets. Line baselines are measured from the layout origin. Ascent and descent are nonnegative and selected from participating faces. Line spacing is leading beyond ascent and descent, and height includes leading. Logical bounds describe advance and line height. Ink bounds describe the positioned glyph extents. Measurement returns existing layout results without reshaping. Rendering uses the same positioned IDs and origins.

Initial scope covers horizontal monochrome outline text. Dictionary breaking, discretionary hyphen rendering, tab stops, synthetic styles, variable-axis controls, vertical text, caret and selection interaction, rich text editing, and IME remain future work. System font choice can vary by machine. Reproducible verification uses the pinned fixtures. [Unicode bidi](https://www.unicode.org/reports/tr9/) · [HarfBuzz clusters](https://harfbuzz.github.io/working-with-harfbuzz-clusters.html)

### Public text surface

| Type | Constructors, operations, or results |
| --- | --- |
| `AssetServices` | `Fonts`, `Text`, `Images`, and `CreateFontCollection(ReadOnlySpan<FontFace> applicationFaces = default, bool includeSystemFonts = false)` |
| `FontLoader` | `LoadFile(string path, int faceIndex = 0)`, `Load(Stream source, int faceIndex = 0)`, `Load(ReadOnlySpan<byte> source, int faceIndex = 0)` |
| `FontDescription`, `FontStyle` | `FontDescription(string family, double size, FontStyle? style = null)`, `FontDescription(FontFace face, double size)`, `FontStyle(int weight = 400, FontSlant slant = Normal, FontStretch stretch = Normal)` |
| `FontFace`, `FontFaceId`, `FontCollection` | Face identity, family and style. Collection `Families`, `GetStyles(string family)`, and `MatchFace(string family, FontStyle style)`. |
| `TextFormat` | Font, fallback family list, base direction, alignment, language, line-spacing multiplier, kerning and standard-ligature switches. Defaults are automatic direction, start alignment, 1× line spacing, and both features enabled. |
| `TextLayoutConstraints` | `TextLayoutConstraints(double? maxWidth = null, TextWrap wrap = None)`, with `None`, `Word`, and `WordOrGrapheme` |
| `TextLayoutEngine` | `Layout(string text, FontCollection fonts, TextFormat format, TextLayoutConstraints? constraints = null)` |
| `TextLayout`, `TextLine`, `TextMeasurement` | Original text, grapheme ranges, line and break ranges, visual runs, advance, baseline metrics, logical and ink bounds |
| `GlyphRun`, `PositionedGlyph`, `ShapingCluster`, `TextRange` | Face, size, script, bidi level, logical source, positioned glyphs and cluster map with missing glyphs and UTF-16 ranges |
| `DrawingContext` | `DrawText(TextLayout layout, Point2D origin, DrawingBrush brush)` |

## Raster images

`RasterImageDecoder.LoadFile(string)`, `Decode(Stream)`, and `Decode(ReadOnlySpan<byte>)` consume PNG and JPEG. An application resource uses the stream or memory overload. Format sniffing, header dimensions, checked length arithmetic, PNG chunk integrity and end marker, and JPEG segment and scan termination checks precede pixel acquisition. Skia must report a complete decode with matching dimensions. Animated PNG and unsupported JPEG frame coding produce asset errors. The initial JPEG decoder accepts 8-bit baseline, extended sequential, and progressive coding when supported by Skia.

The decoder returns an immutable `RasterImage` with `PixelWidth`, `PixelHeight`, `Stride`, `Format`, `Sha256`, `CopyPixelsTo(Span<byte>)`, and `FitWithin(Rect2D)`. Identity covers the canonical dimensions and pixels. Canonical pixels are top-down, tightly packed, premultiplied sRGB BGRA8. Skia converts supported embedded profiles to sRGB. Untagged images are treated as sRGB. The decoder applies all eight EXIF transforms, including mirrored cases, before publishing the pixels. The caller retains stream ownership and ProjectPD discards the encoded input after decoding.

`DrawingContext.DrawImage` accepts the image, logical destination bounds, `ImageFilter.Nearest` or `ImageFilter.Linear`, and opacity. The crop overload adds `ImagePixelRect(int x, int y, int width, int height)` in oriented source pixels. Rendering samples a realized subset, so linear filtering clamps at its edge and blends premultiplied channels. The normal transform and clip stack applies to image drawing. [Skia codec API](https://github.com/google/skia/blob/main/include/codec/SkCodec.h)

## Editable vectors and SVG

`VectorAsset(Rect2D viewport, VectorGroup root)` retains its immutable authored tree. `VectorGroup` owns ordered children and `VectorShape` holds one of the `VectorGeometry` cases for rectangles, rounded rectangles, ellipses, lines, and `Path2D`. B-spline and NURBS control points, knots, weights, and curve definitions remain accessible in path segments. `VectorPaint` supplies a ProjectPD brush, brush-to-local transform, paint opacity, and interpolation choice. `VectorClip` supplies a path and clip-to-local transform. Groups and shapes have a separate transform, opacity, and optional clip. Fill and stroke use separate paints and the existing `StrokeStyle`. Shape and group opacity apply once to the isolated composite. `DrawingContext.DrawVectorAsset` maps the viewport into logical destination bounds with `VectorFit.Contain` or `VectorFit.Stretch`, clips to the fitted viewport, and accepts optional opacity.

`EllipticalArcSegment2D(Point2D end, double radiusX, double radiusY, double rotationTurns, bool largeArc, bool sweepPositive)` adds the endpoint-defined path verb to `PD.Geometry`. SVG radius correction and sweep rules yield positive-weight interval-enclosed conics. The endpoints remain authored points. Degenerate SVG radii produce a line, and an arc with coincident endpoints contributes no segment. The normalized native curve parameter traverses four conic spans. The angular midpoint is at 0.5.

`SvgAssetCodec.Import(Stream)` and `Import(ReadOnlySpan<byte>)` read the following subset.

| Feature | Phase C behavior |
| --- | --- |
| Document and viewport | One SVG namespace root. Dimensions in numbers or px, optional viewBox, centered meet or none. The viewport mapping is represented as a transform. |
| Shape and path | Lines, polylines, polygons, rectangles, rounded rectangles, circles, ellipses, and absolute or relative M/L/H/V/C/S/Q/T/A/Z. Both fill rules are supported. |
| Paint and strokes | Inherited presentation attributes, hex RGB/RGBA and comma rgb() colors, named colors, currentColor, no paint, fill and stroke opacity, width, butt/round/square caps, miter/round/bevel joins, and miter limit. |
| Group and clip | Nested groups, ordered affine lists, isolated opacity, and local fragment clip references. A clip contains one geometry, which can be a transformed compound path using either clip rule. |
| Gradients | Local linear and centered radial references, pad spread, gradient transforms, strictly increasing stops, and numeric user-space coordinates. Object-bounding-box gradients work for rectangles, rounded rectangles, and ellipses. SVG uses straight sRGB color interpolation before premultiplication. |
| Diagnostics | Unsupported rendering attributes/elements or invalid references fail with `AssetException`. XML-backed import errors include location when available. Stylesheets, arbitrary focal points, spread modes, gradients on arbitrary object bounds, external references, text elements, filters, patterns, scripts, event attributes, and animation remain outside the subset. |

XML forbids DTDs, processing instructions, and external resolution. The importer reads only the supplied data. Namespace declarations identify names and trigger no network access. For colors with differing alpha and RGB across a stop interval, exporting a native premultiplied gradient would change appearance, so export reports `UnsupportedFeature`. Native gradient composition retains the Phase A interpolation. [SVG paint servers](https://www.w3.org/TR/SVG2/pservers.html#StopColorProperties) · [Compositing and blending](https://www.w3.org/TR/compositing-1/#groupcompositing)

`SvgAssetCodec.Export(VectorAsset asset, double curveTolerance = 0.01)` returns `SvgExportResult.Svg`, `MaximumGeometryDeviation`, and `ApproximatedSegmentCount`. The viewport-unit tolerance includes transformed enclosure error, authored endpoints, and binary64 serialization. It is independent of display scaling. Endpoint arc verbs and provably compatible cardinal center arcs use SVG arcs. Polynomial spans use compatible verbs when the budget permits, and general rational spans use certified chords. The export certificate accounts for transform stretch from the asset root through each node and clip. Required topology checks use shared monotone projections at adjacent joins and separation of source and submitted hulls for nonadjacent pieces. Out-of-budget, ambiguous, or unsupported conversions fail before returning output. Native curve definitions remain in ProjectPD. SVG geometry that used approximation is recovered as its compatible path segments.

## Ownership, limits, and deployment

Recorded assets, layouts, paths, and command lists are immutable and shareable across threads. Borrowed surface pixel spans and drawing recorders retain their original ownership and thread rules. Image realizations belong to one replay. CPU surfaces reuse a bounded set of native typefaces across frames and release those handles when disposed. This keeps stable native face identity for Skia’s glyph strikes. The shaping session releases its own native handles after layout. Gradient effects retain surface lifetime as in Phase A. API inputs that fail before completing a resource leave no published result. Replay failure revokes pixel borrowing, restores canvas state, and allows a later paint to recover.

| Limit | Value |
| --- | --- |
| Individual font | 32 MiB encoded |
| One layout | 128 MiB distinct face data, 65,536 UTF-16 units, 4,096 lines, 262,144 glyphs, 2,097,152 units of cumulative shaping work, and up to 64 distinct system lookup attempts |
| Image | 64 MiB encoded, 8,192 pixels per axis, 64 MiB decoded, and at most 128 MiB of ProjectPD-managed pixel buffers during orientation |
| Vector and SVG | 4 MiB encoded, 4 million XML characters, 8,192 elements/nodes, 32 levels, 64 attributes per XML element, 65,536 authored path operations, 256 stops per gradient |
| SVG export | 4 MiB output, 24 subdivision levels, 16,384 generated segments, 262,144 topology pair checks |
| CPU replay | 128 MiB backing surface, up to an additional 128 MiB of live clipped vector isolation payloads, 64 MiB for replay-scoped image payloads, and 64 faces or 64 MiB of font input represented by cached surface typefaces |

The owned-resource limits describe ProjectPD buffers and the explicit renderer payloads. Separate allocations occur inside the native codec, Skia, and HarfBuzz.

The dependency chain remains `PD.Rendering.Skia → PD.Rendering → PD.Geometry → QuantumDynamix.Mathematics`. `PD.Rendering` now references managed `Meziantou.Framework.Unicode [2.0.18]`, which has no native or package dependencies for .NET 10 and uses the MIT and Unicode V3 terms in its notices. The Skia adapter retains `SkiaSharp [4.158.0]` and adds `HarfBuzzSharp [15.0.0]`. The managed packages resolve matching macOS and Windows native packages. The Win32 pins are explicit, and x64 and x86 restore selects the corresponding native DLLs. Build and publish outputs carry the upstream MIT and third-party notices, including HarfBuzz’s Old MIT terms. Linux will require the matching native packages and Fontconfig for system discovery. The macOS native distributions are universal, with the upstream macOS 12 native minimum. Genuine mixed-DPI operation, ARM64 execution, and non-Windows execution are unverified. [SkiaSharp native package matrix](https://github.com/mono/SkiaSharp/blob/v4.158.0/documentation/dev/packages.md) · [Unicode analyzer](https://framework.meziantou.net/unicode/introduction.html)

### Font fixtures

The rendering and test executables embed the same unmodified fixtures. Keep the two OFL 1.1 notices beside redistributed sample output. No fixture establishes a default font or application styling. Noto files are from the archived hinted TrueType tree at `ffebf8c1ee449e544955a7e813c54f9b73848eac`. Adobe Source Serif 4 uses release `4.005R`. [Noto archive and license](https://github.com/notofonts/noto-fonts/blob/ffebf8c1ee449e544955a7e813c54f9b73848eac/LICENSE) · [Source Serif release](https://github.com/adobe-fonts/source-serif/releases/tag/4.005R)

| Fixture | SHA-256 |
| --- | --- |
| NotoSans-Regular.ttf | B85C38ECEA8A7CFB39C24E395A4007474FA5A4FC864F6EE33309EB4948D232D5 |
| NotoSans-Bold.ttf | C976E4B1B99EDC88775377FCC21692CA4BFA46B6D6CA6522BFDA505B28FF9D6A |
| NotoSans-Italic.ttf | 36CFF144DF01309DAB648BEA71BAFF9BB074026914AFE63AEACC8BC90B67A28B |
| NotoSans-Condensed.ttf | 5C15B8BB0AC1BBD533917B23968C6F0A420F143533E1293CC575F4F9DD543BE8 |
| NotoSansArabic-Regular.ttf | CEEA25B464A656DC3B26849BAB9356740401AF62AEDF1BFA8B7F0D9B75925B1B |
| NotoSansDevanagari-Regular.ttf | 385E78E6359A9D88A0F243D53B1209D7548361BA2194E2B9EC779BCAA7E8949D |
| NotoSansHebrew-Regular.ttf | A7FA16FFFB27BEDB060A0866267C29E9859AEB9C21CC33F5B3AAF6EB062ECA85 |
| SourceSerif4-Regular.otf | EDF160D0D584DEEE8A3BB2C3371B2A7624CA63580FBE02C57C1F4C91E84D8787 |


## Verification

The original checkout was verified on Windows 11 build 26300 with .NET SDK 11.0.100 and .NET 10.0.15 x64 and x86 runtimes. Solution restore, both solution builds, and every sample and test build completed with zero warnings or errors. MSTest discovered 289 cases, including all 256 Phase B cases and 33 Phase C cases.

| Windows run | Passed | Failed | Skipped | Rendering sample offscreen |
| --- | ---: | ---: | ---: | --- |
| Debug x64 | 289 | 0 | 0 | Pass |
| Debug x86 | 289 | 0 | 0 | Pass |
| Release x64 | 289 | 0 | 0 | Pass |
| Release x86 | 289 | 0 | 0 | Pass |

All eight original diagnostic frame hashes matched in every run. The final Release x64 windowing executable opened at 1280 × 720 logical units, updated to 3440 × 1369 on maximize, and closed through its native close command. The final Release x64 rendering executable presented the Phase C laboratory at 800 × 570 and 100% display scale, then closed through the native close button. Native integration tests exercised GDI presentation of the new asset commands on both architectures. The offscreen sample exercised display scales 100%, 125%, 150%, and 200% with independent scene zoom. The sample captures include the native window, the full offscreen sheet, a 145% zoom detail rendered at 150% backing scale, and the standard SVG export.

The glyph references use Noto tables read independently of the layout adapter. Latin `ffi` uses GSUB glyph 1654, and Arabic beh uses isolated glyph 100, final glyph 101, and initial glyph 102. The mixed-direction fixture checks visual ordering with Hebrew and European digits. The image reference checks all selected EXIF permutations by pixel index and a tagged linear-gray PNG against the sRGB transfer curve. Vector probes check analytical arc points, premultiplication and compositing math, editable SVG paths, unsafe and malformed input rejection, and failure recovery. The rational quartic test verifies a certified 0.02-unit export limit under asset scaling, then measures an independent sampled distance to the reopened path. The sample export reports a bound of approximately 0.0099 logical units. Native coverage and the certified geometric bounds describe different properties. [Fidelity evidence](VectorFidelityTestPlan.md#m2-phase-c-asset-verification)

The Release sample outputs contained the SkiaSharp, HarfBuzzSharp, Unicode analyzer, mathematics, and font notices. Both `libSkiaSharp.dll` and `libHarfBuzzSharp.dll` reported PE machine `0x8664` for Windows x64 and `0x014C` for Windows x86. The existing mathematics package still matches its documented package SHA-256. [Mathematics package provenance](QuantumDynamixLibMathematicsReviewProposal.md#integration-and-provenance)

## Performance

Release timings used an Intel Core i7-14700KF, Windows 11 build 26300, .NET 10.0.15, and one logical processor at affinity mask 0x1, with tiered compilation off. The harness warmed up for the smaller of 300 calls or one batch. Each reported value is the median of five batch means. The managed columns use current-thread allocation counters.

The font input was the 569,208-byte Noto Sans regular fixture. The shaping case reused one HarfBuzz face and processed a 36-code-unit Latin fixture with kerning, a ligature, and a combining mark. Layout used a 290-unit text column, multiple scripts, a hard break, and wrapping. The generated 74 × 56 PNG was 1,540 bytes encoded and 16,576 bytes decoded. Image replay used a 55 × 30 crop and a fractional 600.5 × 300 destination. Vector workloads used the sample SVG and weighted quartic. New replay workloads used an 800 × 570 surface at 100% display scale. The Phase B rechecks used their 800 × 420 surface, unchanged weighted quartic controls, and recorded normal and high-zoom maps.

| Workload | Calls per batch | x64 µs/op | x64 B/op | x86 µs/op | x86 B/op |
| --- | ---: | ---: | ---: | ---: | ---: |
| Font loading | 40 | 920.500 | 571,375 | 1,278.795 | 570,930 |
| Typeface realization | 80 | 464.906 | 216 | 653.491 | 116 |
| HarfBuzz shaping with a realized face | 1,500 | 6.579 | 2,680 | 8.593 | 2,596 |
| Multilingual layout and wrapping | 100 | 569.354 | 99,136 | 685.882 | 77,048 |
| Repeated measurement lookup | 200,000 | 0.001 | 0 | 0.001 | 0 |
| PNG decoding | 150 | 35.459 | 17,176 | 37.551 | 16,989 |
| SVG import | 100 | 70.737 | 57,816 | 65.455 | 41,008 |
| Vector asset construction | 2,000 | 1.089 | 2,080 | 1.210 | 1,472 |
| Certified SVG export | 10 | 58,839.550 | 1,474,375 | 25,576.420 | 999,332 |
| Repeated text drawing | 200 | 179.695 | 73,880 | 181.927 | 45,948 |
| Image realization, scaling, and compositing | 200 | 505.436 | 3,272 | 536.173 | 1,968 |
| Imported vector drawing | 100 | 2,278.099 | 527,413 | 2,479.240 | 344,727 |
| Combined asset laboratory replay | 50 | 11,264.970 | 2,934,366 | 10,651.386 | 1,876,757 |
| Phase B spline construction | 20,000 | 0.156 | 904 | 0.140 | 644 |
| Phase B spline position | 40,000 | 0.103 | 0 | 0.136 | 0 |
| Phase B original diagnostic replay | 300 | 130.697 | 28,446 | 134.245 | 17,564 |
| Phase B weighted quartic replay | 40 | 3,917.903 | 404,371 | 3,758.213 | 261,704 |
| Phase B high-zoom quartic replay | 25 | 8,676.228 | 992,193 | 8,095.496 | 638,722 |

The measurement lookup is near the harness timing floor. The Phase B replay rechecks were slower than the earlier recorded runs despite broadly similar managed allocation counts. The x86 high-zoom case measured 8.10 ms against the earlier 6.60 ms. The historical measurements remain preserved for comparison, and the recheck did not use an independently rebuilt Phase B control. The shared quadrature slowdown remains a separate SDK optimization item. [Phase B baseline](VectorFidelityTestPlan.md#projectpd-performance)

The native CPU backing allocation was 1,824,000 bytes for the 800 × 570 target. Before surface-scoped typeface reuse, the x64 text case reached about 275 MiB of maximum sampled process-private growth and averaged 2.70 ms per draw by the same batch-median method. The initial x86 run failed to realize another face during repeated drawing. After reuse the x64 text sample grew about 1.00 MiB and the x86 sample about 1.63 MiB, and both completed. Private bytes are whole-process samples and include managed-heap and allocator effects.

Separate process-scoped Xperf capture of the two diagnostic frame saves reported 47,756 KiB of heap extents on x64 and 56,220 KiB on x86, with 8,072 KiB and 5,776 KiB outstanding extents respectively. The private traces provided extent counters but no usable allocation-event attribution. Per-library heap allocation counts and exact native allocations per replay remain unverified. [Xperf heap capture](https://learn.microsoft.com/en-us/windows-hardware/test/wpt/enabling-heap-data-capture)

## Workspace changes

| Area | Created | Modified |
| --- | --- | --- |
| Portable geometry | `EllipticalArcSegment2D.cs` | `BezierAndPolyline.cs`, `CertifiedSpans.cs`, `GeometryQueries2D.cs`, `PD.Geometry.csproj` |
| Portable rendering | `AssetServices.cs`, `Images/ImageHeader.cs`, `Images/RasterImages.cs`, `Text/Fonts.cs`, `Text/TextLayout.cs`, `Text/TextLayoutEngine.cs`, `Vector/VectorAssets.cs`, `Vector/SvgAssetCodec.cs`, `Vector/SvgGeometryReader.cs`, `Vector/SvgReader.cs`, `Vector/SvgCurveExport.cs`, `Vector/SvgWriter.cs` | `DrawingContext.cs`, `DrawingCommandList.cs`, `PD.Rendering.csproj` |
| Skia adapter | `AssetReplay.cs`, `SkiaAssetServices.cs` | `DrawingConversion.cs`, `DrawingReplay.cs`, `GradientShaders.cs`, `SkiaCpuRenderer.cs`, `PD.Rendering.Skia.csproj` |
| Rendering sample | `AssetLaboratory.cs`, `AssetBenchmarks.cs`, eight font files listed above, and `Noto-OFL.txt` and `SourceSerif-OFL.txt` | `Program.cs`, `PD.Samples.Rendering.csproj`, sample `README.md` |
| Tests | `PhaseCTextTests.cs`, `PhaseCImageTests.cs`, `PhaseCVectorTests.cs` | `PD.Tests.csproj`, `WindowsRenderingTests.cs` |
| Documentation | `PhaseCAssets.md` | Root `README.md`, `ROADMAP.md`, `DrawingApiProposal.md`, `RenderingArchitectureProposal.md`, `RenderingFoundation.md`, `VectorFidelityTestPlan.md` |

Local captures, the exported SVG, the verification logs, and performance evidence are under ignored `artifacts/phase-c`.

## Suggested Phase D scope

Profile certified span generation, topology checks, and replay with matched Release x86 and x64 controls. The sample’s certified SVG export and combined replay dominate the measured workload. Establish native heap attribution and quantify cache residency before adding more persistent caches. Retain the existing numerical gates and diagnostic hashes as acceptance criteria. Keep the shared quadrature regression in a separately approved SDK optimization.
