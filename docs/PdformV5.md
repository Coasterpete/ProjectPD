# ProjectPD form format version 5

Version 5 retains the version 4 root and introduces optional authored appearance values. The writer selects the lowest compatible version. A request to write newer appearance data in an older version fails before publication. `.pdproject` v1 can reference a resource-only v5 library through the existing relative path and identity rules. [Version 4](PdformV4.md) · [Project format](PdprojectV1.md)

| Declaration | Persisted value |
| --- | --- |
| `pd.grid-layer` and `grid-appearance` | Direct grid configuration or a reference to a `GridAppearance` library entry. GraphEditor and TimelineEditor also accept this appearance. |
| `v5-grid-appearance` | Pattern, binary64 horizontal and vertical spacing, origin and offset, independent intervals and subdivisions, visibility, colors, opacity, mark dimensions, emphasis, minimum physical spacing, and clipping. |
| `v5-numeric-presentation` | Notation, precision, and display-only unit suffix. |
| `v5-plot-presentation` | Separate axis number formats and titles, adaptive grid colors, legend and region visibility, region shading, and evaluation readouts. |
| Theme `referenceDark` | `null` selects a complete custom theme, `false` selects the light reference, and `true` selects the dark reference. Authored styles overlay the chosen reference. |
| Other appearance declarations | Explicit corner radius, shadow depth and toolbar item spacing, and focus, selection and expanded-state transition triggers. |

The visual grid uses authored coordinates and the current render transform. Designer's artboard grid and snap spacing live in its workspace preferences. Shareable runtime grids use existing resource IDs, reference validation, edit transactions, Preview, and public API assignments in both C# source styles. [Typed value shapes](../src/PD.Serialization/ValueShapes.cs) · [Grid rendering](../src/PD.Rendering.Skia/GridReplay.cs)
