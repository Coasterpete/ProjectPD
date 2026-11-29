# Vector geometry requirements

ProjectPD is a vector-first GUI framework. Layout and vector authoring use resolution-independent logical coordinates. The framework preserves the mathematical definitions of icons, borders, shapes, clipping paths, and custom controls so they can be edited and rendered again at different resolutions. Raster images are supported as assets, and display output is rasterized to the effective backing-surface size.

## Mathematical representations

| Area | Future support |
| --- | --- |
| Fundamental geometry | Two-dimensional vectors, points and directions, rectangles and bounding boxes, affine transformation matrices, line segments, polylines, circles and ellipses, and circular and elliptical arcs. |
| Mathematical curves | Quadratic and cubic Bézier curves, rational quadratics, B-splines, non-uniform rational B-splines (NURBS), and Catmull–Rom splines. Support open, closed, and periodic curves where applicable. |
| Authoritative data | Preserve the curve family, control points, weights, knot vectors, degree, parameter domain, and closure or periodicity where applicable. Preserve path segment and contour order, transforms, and fill rules when editing or serializing. |

## Geometry operations

- Evaluate curves, analytical derivatives where available, tangents, normals, and curvature. Support arc-length calculation, arc-length parameterization and inversion, subdivision, curve fitting, adaptive flattening, geometry bounds, closest-point evaluation, and geometric hit testing.
- Support open and closed paths, compound paths with multiple contours and holes, and even-odd and nonzero winding fill rules. Strokes support widths, joins, caps, and dash patterns.
- Plan for stroke-to-path conversion, path tessellation, Boolean union, intersection, difference, and exclusive-or, and geometry-based clipping. Specify tolerances, treatment of degenerate inputs, and fill-rule behavior when the relevant operations enter an approved implementation milestone.

## Rendering conversion, DPI, and zoom

Drawing commands refer to geometry in logical coordinates. A render pass composes object and scene transforms, the preview's zoom and pan when present, and the backing-surface scale to map geometry to physical pixels. Designer zoom changes the view of a document. Operating-system scale changes the conversion from logical units to backing pixels. Editing, selection, and hit testing need a consistent mapping back to document coordinates.

Curve conversion should adapt to an error bound in screen space. A tolerance in physical pixels can guide subdivision in transformed space or be mapped conservatively into the curve's local space. Zoom, fractional DPI, and non-uniform affine transforms can change the required approximation density. Approximate more finely where curvature or magnification warrants it. Cache derived paths or tessellation only for compatible geometry revisions and approximation conditions. Apply antialiasing and selective pixel snapping during drawing so the source geometry retains its coordinates. M2.3 proposes double-precision source geometry and a certified 0.25 physical pixel target at the adapter handoff, with separate verification of raster coverage. [Geometry proposal](GeometryArchitectureProposal.md) · [Fidelity test plan](VectorFidelityTestPlan.md)

## Potential shared mathematics

A proposed owner-approved M2.4 review would assess vector and matrix mathematics, Bézier, B-spline, and NURBS evaluation, derivatives, curvature, arc length, parameter inversion, and adaptive approximation in QuantumDynamixLib. Examine dimensional assumptions, numerical accuracy, tolerances, and API suitability for two-dimensional GUI geometry. [M2.4 review proposal](QuantumDynamixLibMathematicsReviewProposal.md)

Two candidates are a dedicated `PD.Geometry` library and a neutral mathematics and geometry library independently reusable by ProjectPD and QuantumDynamixLib. Any shared library would have a standalone dependency boundary that excludes coaster-specific physics, heartline reconstruction, train mechanics, wheel contact, and track engineering. Library selection, extraction, implementation reuse, and dependencies require a future decision.

## Vector assets and interoperability

Plan for SVG import and export, editable vector icons, custom vector control shapes, reusable geometry resources, and management of raster and vector assets. Native interface documents need to serialize editable mathematical definitions and resource references. Standard SVG path commands cover lines, Bézier curves, and elliptical arcs. An arbitrary NURBS can require export as a bounded approximation in supported SVG path commands, with the original degree, knots, weights, control points, domain, and closure retained in ProjectPD's native document. The export tolerance and fidelity policy are deferred. [SVG 2 path commands](https://www.w3.org/TR/SVG2/paths.html)

## Future raster-to-vector conversion

Rendering existing vector geometry interprets shapes and drawing commands. Rasterization evaluates coverage and color to produce pixels. Raster-to-vector tracing estimates editable shapes from input pixels. The raster samples can support multiple plausible outlines, so tracing produces an approximation governed by the input and tolerance.

Future ProjectPD and PD.Designer work can cover raster contour detection, monochrome and multicolor tracing, contour simplification, polygon approximation, Bézier fitting, and B-spline or NURBS fitting where appropriate. Provide adjustable tolerances, corner preservation, compound paths and holes, editable control points, and SVG-compatible path export. Initial M2 rendering acceptance uses authored vector geometry and existing raster assets. Tracing has its own later milestone.

## Designer and code generation

The native designer should provide drag-and-drop placement, editable properties, live previews, zoom and panning, alignment guides and snapping, and Undo and Redo. Vector editing covers shapes, custom icons and controls, clipping paths, Bézier control points, B-spline and NURBS control points, and applicable knot and weight editing. Future tracing should return editable geometry to the same tooling.

Editable, versioned interface documents should preserve portable geometry and asset definitions. Code generation should deterministically emit readable, compilable C# that rebuilds interfaces and their mathematical geometry using the same public APIs available to programmers. Keep generated files separate from handwritten application logic, preserve handwritten code during regeneration, and allow generated applications to run independently of `PD.Designer`.

## Proposed boundaries and deferred decisions

- Keep authoritative geometry independent of the operating system, renderer, and serialized representation. Preserve it in editable documents and generated C#.
- Let a logical drawing or scene layer reference that geometry. Renderer adapters own derived paths, tessellation, caches, and CPU or GPU resources. Platform adapters own native window lifetime and supply presentation targets through an owner-approved attachment.
- Review the M2.3 geometry and drawing signatures, numeric representation, tolerances, and geometry library placement before implementation. Shared mathematics, the native interface document format, new renderer selection, spline algorithms, interchange, tracing, and designer tooling require separate milestones. [Geometry proposal](GeometryArchitectureProposal.md) · [Drawing proposal](DrawingApiProposal.md)
