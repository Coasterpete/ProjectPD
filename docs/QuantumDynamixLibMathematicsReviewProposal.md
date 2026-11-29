# Proposed M2.4 review of QuantumDynamixLib mathematics

Request separate owner approval to conduct a read-only review of a specified QuantumDynamixLib revision in M2.4. The review would identify reusable numerical concepts, establish evidence of their suitability for ProjectPD's two-dimensional geometry, and recommend where compatible kernels should live. M2.3 makes no inventory or reuse claims about the QuantumDynamixLib implementation. [Geometry library proposal](GeometryArchitectureProposal.md)

## Review areas

| Area | Questions and verification evidence |
| --- | --- |
| Vectors and matrices | Identify scalar precision, dimensional assumptions, axes and handedness, matrix storage versus multiplication order, affine composition, and the treatment of singular or ill-conditioned matrices. Assess whether any 3D routines can be reduced to a dimension-neutral kernel while ProjectPD maintains its 2D API. |
| Bézier mathematics | Inspect evaluation stability, endpoint handling, subdivision, degree elevation, polynomial and rational forms, and exact line and conic references. |
| B-spline evaluation | Review basis or de Boor evaluation, degree, valid knot vectors, repeated knots, active endpoints, clamping, continuity, and periodic spans. Check against independent fixtures. |
| NURBS evaluation | Review homogeneous coordinates, weights and denominator conditioning, knot and domain preservation, periodic seams, and exact conic examples. Record assumptions about weight sign and zero or near-zero denominators. |
| Curve derivatives | Verify first and second derivatives in original parameter units. Check one-sided limits at boundaries and repeated knots, vanishing derivatives, and whether higher derivatives can be obtained without unstable finite differences. |
| Curvature | Examine signed 2D curvature under ProjectPD's axis convention, degenerate tangents and inflections, and the effect of affine maps. Distinguish 3D curvature or torsion conventions from the 2D quantities. |
| Arc length | Review numerical integration with explicit error budgets, span breaks, stationary portions, and handling of high curvature or large magnitudes. Compare against lines and circles with known lengths. |
| Parameter inversion | Examine bracketed inversion for arc length and other monotone mappings. Define behavior for flat intervals, multiple solutions, endpoints, and iteration exhaustion. |
| Adaptive approximation | Review whether stop tests give interval-wide bounds, how transform magnification and denominators affect those bounds, and what happens at a depth or segment limit. Use ProjectPD's proposed device-space fidelity test plan as a comparison. [Fidelity budget](VectorFidelityTestPlan.md#geometry-error-budget) |

## Proposed review outputs

1. Record the approved source revision and inventory candidates by source location, responsibility, dependency tree, license or provenance, numeric assumptions, and existing test coverage. Identify code coupled to coaster-specific physics, heartline reconstruction, train mechanics, wheel contact, and track engineering.
2. Review mathematical and numerical behavior against independent 2D reference cases. Include exact lines and circles, representative polynomial and rational spans, repeated knots and periodic seams, large coordinates, and poorly conditioned inputs. Distinguish observed accuracy from a certified bound. Evidence can include existing tests or separately approved isolated reference exercises.
3. Compare independent `PD.Geometry` kernels with a neutral standalone math library that either repository could reference. Assess numerical suitability, API adaptation cost, unwanted dependencies, ownership, versioning, publishing and licensing, and test maintenance. A separate ProjectPD implementation remains viable if common code or ownership offers little benefit.
4. Present the inventory, test evidence, known gaps, and a recommended ownership boundary for owner decision. Any source extraction, code changes, new library, or dependency between repositories needs separate authorization. The proposed M2.4 review keeps both repositories in their current dependency relationship.
