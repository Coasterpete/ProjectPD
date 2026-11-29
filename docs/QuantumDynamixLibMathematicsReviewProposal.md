# Shared mathematics and advanced vector geometry

ProjectPD's authoritative geometry and scalar graph types are in **PD.Geometry**.
The shared kernels are in **QuantumDynamix.Mathematics**, a managed .NET 10
assembly maintained in the QuantumDynamixLib checkout. ProjectPD ships the
mathematics assembly and its MIT notice. QuantumDynamixLib ships the same
assembly beside the engineering SDK. The SDK retains its public types and type
identities. Its engineering code and ProjectPD's renderer and platform remain
outside the mathematics assembly.

## Integration and provenance

- ProjectPD began Phase B at `7624187b1cf455258f9215ca7f27dec760e84c38` with
  a clean worktree. QuantumDynamixLib began at
  `5aa8b86d9f8192a37cfbcf3f266dfc8f63ef5365` with pre-existing vehicle
  sources, tests, project inclusion, and documentation edits. The SDK
  verification used those pending changes throughout.
- `PD.Rendering → PD.Geometry → QuantumDynamix.Mathematics` is the portable
  dependency chain. `PD.Rendering.Skia` still owns adapter conversion and
  `PD.Platform.Windows` still owns native presentation. `QuantumDynamixLib.dll`
  separately references the mathematics assembly. Both consumers use the
  assembly's internal kernel contracts through friend assembly access.
- The sole new ProjectPD package reference pins
  `QuantumDynamix.Mathematics [0.1.0-phaseb.1]`. The assembly version is
  `0.1.0.0`. The original local package SHA-256 is
  `36EF1E8C6F54D83230FE57D96346FA4510AFA5ACA4CD94B9F63BFBAF60D41FCA`.
  The packaged DLL SHA-256 is
  `0000A2106DDA81376B9DBA3A2438BD1840D789383B893D7608D376B114EFC9C1`.
  The package preserves the complete MIT notice, copyright © 2026 Peter D.
  Violas. [Local restore](../README.md#build-and-test)

| Reused SDK source | Shared implementation |
| --- | --- |
| Spline definitions, scalar and spatial spline wrappers | Binary span selection, differentiated local B-spline recurrence, rational basis quotient recurrence. PD uses caller-owned stack buffers for its degree and derivative limits. |
| Gauss–Kronrod and arc-length inversion | Same embedded 7/15 rule, error estimate, and safeguarded Newton iteration. PD provides geometry-specific parameter, distance, plateau, and work contracts. |
| Constrained QR, fitting, and smoothing | Same rank-revealing pivoted QR and dense fixed-basis fitting and fairing systems. Spline weights are fixed during fitting. |
| Scalar functions, easing, segments, timeline and region joins | Same normalized easing families, breakpoint mapping, affine derivative scaling, sided selection, and continuity comparison kernels. |
| Track acceleration enclosure | Shared outward-rounded interval operators and sine enclosure. An extension bounds sine and cosine in turns for native circular and elliptical arc controls. |

New ProjectPD geometry methods include local application of Boehm
interpolations to derive Bernstein spans, Catmull–Rom interpolation,
analytic arcs, homogeneous subdivision, topology proof, and the bounded
queries described below. Authoritative source values remain binary64.
Derived spans may use directed intervals and exact binary arithmetic for
verification. They are constructed for the query or replay and do not
replace the authored definitions.

## Public geometry

| Type | Public construction and operations |
| --- | --- |
| `Curve2D` | `Domain`, `Start`, `End`, `Breakpoints`, `IsClosed`, `IsPeriodic`. `Evaluate(parameter, derivativeOrder = 0, side = Automatic)` returns a `CurveJet2D`. `ContinuityAt(parameter)`, `WrapParameter(parameter)`, `TryGetTangent(parameter, out tangent, side)`, `TryGetSignedCurvature(parameter, out curvature, side)`, `Slice(domain)`, and `Split(parameter)`. `CurveSlice2D.Source` retains the mathematical parent. |
| `SegmentCurve2D`, `PolylineCurve2D` | `SegmentCurve2D(Point2D start, PathSegment2D segment)` for the existing line, quadratic, cubic, and rational quadratic verbs. `PolylineCurve2D(ReadOnlySpan<Point2D> points, bool isClosed = false)`. |
| `SplineDefinition`, `SplineCurve2D` | `SplineDefinition(int degree, ReadOnlySpan<double> knots, ReadOnlySpan<double> weights = default)`. `Clamped(controlPointCount, degree, weights)` and `UniformPeriodic(uniqueControlPointCount, degree, weights)`. `SplineCurve2D(SplineDefinition definition, ReadOnlySpan<Point2D> controlPoints, bool isClosed = false)`. |
| `CatmullRomCurve2D` | `CatmullRomCurve2D(ReadOnlySpan<Point2D> points, CatmullRomParameterization parameterization = Centripetal, CatmullRomBoundary boundary = OpenSecant)`. Uniform, centripetal, and chordal knots. Secant endpoints or cyclic boundary. |
| `CircularArc2D`, `EllipticalArc2D` | `CircularArc2D(Point2D center, double radius, double startTurns, double sweepTurns)`. `EllipticalArc2D(Point2D center, double radiusX, double radiusY, double rotationTurns, double startTurns, double sweepTurns)`. |
| `CurvePathSegment2D` | `CurvePathSegment2D(Curve2D curve)` references the authoritative curve. Existing path fills, strokes, and clips accept the new segment. |

Bezier segments and arcs evaluate on [0,1]. Polyline spans use a unit parameter
step. Catmull–Rom points are interpolation points and their resolved parameters
are exposed. A spline retains its exact input control values, degree, knot
vector, and any supplied rational weights. A spline's active domain begins at
the degree knot and ends at the expanded control-count knot. Periodic splines
use unique authored controls, cyclic addressing, and integer-spaced extended
knots. Geometric closure concerns curve endpoints. Periodicity also defines
a wrap and a seam continuity contract. Contour closure controls the path
closing edge independently.

Arc angles are **in turns**, with a positive sweep from +X toward +Y. Arc
start and rotation range from -1 to 1 turns, and the nonzero sweep is at most
one turn in magnitude. Affine rotation still takes **radians**. The API
allows positive finite radii, positive finite rational weights, degrees 1
through 16, and up to 65,536 authored controls per definition. Adjacent
coincident points are invalid for nonuniform Catmull–Rom parameterizations.
Explicit nonperiodic spline closure requires coincident clamped endpoint
controls. Input that underflows normalized weights or cannot resolve a span
is rejected.

A curve jet evaluates through third derivative where requested and available.
At a repeated interior knot, automatic evaluation returns the right-hand
position and limits derivatives to the guaranteed continuity order. The
one-sided choices expose the respective derivative jets. Endpoints are inward
on nonperiodic domains and can select either side of a periodic seam. A full
multiplicity interior knot can cause a jump. Draw both sides as separate
contours using slices. Stationary points have no tangent or signed curvature.
Curvature uses the signed 2D cross product divided by cubed speed. Ill-resolved
arithmetic and unresolved rendering bounds are reported.

## Length and queries

- `ArcLengthMap2D(curve, options)` offers `TotalLength`,
  `DistanceAt(parameter)`, and `Invert(distance, maximumIterations = 64)`.
  Length, residual, and tolerances use the geometry's coordinate units. Lines,
  polyline segments, and circles have closed-form lengths evaluated in
  binary64. Other curves integrate speed at span boundaries with an embedded
  quadrature estimate. The inverse combines a bracketed Newton step with
  bisection. A provably constant span is a distance plateau and inversion
  selects its earliest parameter. Unresolved progress, jumps and exhausted
  limits report explicit failures. The default budget is 100,000 integrand
  evaluations per operation and depth 20.
- `GeometryQueries2D.GetConservativeBounds`, `ClosestPoint`,
  `ClassifyFill`, `PickControlPoint`, and `FindParametersAtX` provide
  conservative bounds, a witness and distance bracket, fill rule classification,
  selection by radius, and horizontal-parameter intervals. Curves and paths
  accept an optional geometry-to-query transform where applicable. Path closest
  results include contour and segment indices. Query tolerances are in query
  coordinates unless a parameter tolerance is explicitly requested.
- Fill classification applies the fill rule and treats implicit closing edges
  as part of the fill. A boundary band and an indeterminate result are distinct.
  A closest-point query follows the mathematical centerline and its explicit
  closing edges. Horizontal queries expose isolated hits, a vertical overlap
  interval, or unresolved possibilities. A general parametric curve may have
  several parameters at the same X coordinate.

## Graph and timeline mathematics

| Type | Public entry points |
| --- | --- |
| `IScalarFunction`, `ScalarJet` | `Domain`, `Breakpoints`, `Evaluate(coordinate, side = Automatic)`. The jet exposes `Value`, `DerivativeOrder`, and `Derivative(order)` through third order. |
| `CustomScalarFunction`, `EasingFunction`, `RiseHoldFallEnvelope` | Custom delegate with domain and breakpoints. Built-in linear, quadratic, cubic, quartic, quintic, sine, cosine, and plateau families. Normalized in/out/in-out and custom easing. The rise-hold-fall envelope is a separate normalized function. |
| `FunctionSegment`, `PiecewiseScalarFunction`, `ScalarRegion` | Map a normalized function into an interval, create transitions, compose contiguous segments, construct keyframed or cubic Hermite graphs, and compare adjoining region limits. `EvaluateFromOrigin` supports caller-relative coordinates. `DiagnoseContinuity` and `CompareJoin` use explicit absolute tolerances per order. |
| `ScalarSpline`, `SplineFitting`, `SplineSmoothing` | Evaluate a scalar B-spline or rational spline. `FitScalar`, `FitCurve`, `InterpolateScalar`, `SmoothScalar`, and `SmoothCurve` return candidates and diagnostics. |

A scalar graph is a single-valued function of its coordinate. Applications
can attach meaning such as time, station, frequency, force, or percentage.
Linear interpolation is the default. Hermite interpolation uses caller-supplied
slopes. Exact spline interpolation imposes key values as constraints and
verifies the numerical residual. Weighted approximation minimizes residuals.
Smoothing retains knots and weights, supports feature and coefficient locks,
and reports sampled or quadrature-based metrics. PD limits dense fitting to
512 coefficients and 1,048,576 cells per work matrix.

Scalar breakpoints distinguish one-sided values at jumps. Outside behavior is
explicit via Reject, Hold, Zero, or Repeat. Immutable authored wrappers copy
structural inputs. Custom delegates can still refer to changing state, and
the caller controls their evaluation, side limits and thread safety. The
drawing API accepts immutable curve definitions. The laboratory records
analytic polynomial graph spans before recording a frame. It never calls a
user delegate during replay.

## Rendering and editing boundaries

The existing Skia CPU adapter prefers eligible native Bézier and conic verbs.
Curved spans use a maximum positional conversion budget of 0.25 physical
pixel, split into 0.1875 for mathematical approximation and 0.0625 for numerical
conversion. Approximation and topology are independent checks. Mathematical
curves whose contacts or winding cannot be certified within the limits fail
explicitly. [Fidelity methods and evidence](VectorFidelityTestPlan.md)

The advanced laboratory modes demonstrate authored points and polygons, knots,
periodic and closed contours, rational conics, zoom, easing and jumps. The
current source classes provide math for later point selection, snapping and
region editing. Production GraphEditor, TimelineEditor and designer controls,
stroke-coverage hit testing, SVG, typography, images, and code generation
retain their separate design and approval scope. [Roadmap](../ROADMAP.md)
