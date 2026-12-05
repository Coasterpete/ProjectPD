# ProjectPD form format version 6

Version 6 keeps the version 5 root. It adds a width mode to graph, timeline, and shared-region strokes.

- **When v6 is written.** The writer selects the lowest compatible version. Only a document with at least one Fixed stroke is written as v6. A document whose strokes all use graph coordinates keeps its earlier version, and its bytes are unchanged.
- **Older Designer builds.** A request to write Fixed strokes in v5 or earlier fails before publication. A build that reads only through v5 stops at a v6 document with its existing *Expected projectpd.form version 1 through 5* message, so it never reads the document partially.
- **Projects.** `.pdproject` v1 can reference a resource-only v6 library through the existing path and identity rules.

[Version 5](PdformV5.md) · [Project format](PdprojectV1.md)

| Declaration | Persisted value |
| --- | --- |
| `v6-plot-stroke` | `brush`, `stroke`, and `widthMode`. `GraphCoordinates` measures the width in graph units, as in earlier versions. `Fixed` measures it in the control's display-independent units. In a v6 document every plot stroke uses this shape. |

Generated C# sets `PlotAppearance.WidthMode = PlotStrokeWidthMode.Fixed` only for Fixed strokes. The default mode keeps the earlier expression, so existing generated files are unchanged. Curve definitions, scalar functions, and binary64 widths are stored exactly as before. [Typed value shapes](../src/PD.Serialization/ValueShapes.cs) · [Generation](../src/PD.Serialization/AdvancedFormGeneration.cs) · [Fixed-width strokes](M7PhaseA.md#fixed-width-plot-strokes)
