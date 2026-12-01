# ProjectPD form format version 1

A .pdform file contains one ProjectPD design window. The version 1 writer emits UTF-8 without a BOM, uses LF and two-space indentation, and ends with a newline. Maps use ordinal key order. Child arrays, item arrays, tracks, gradient stops, contours, and curve data retain authored order. GUIDs are hyphenated lowercase strings when written. Stable IDs identify controls, properties, slots, and events.

~~~json
{
  "format": "projectpd.form",
  "version": 1,
  "id": "e4fbfe56-f872-4a25-8144-401e92210001",
  "window": {
    "id": "e4fbfe56-f872-4a25-8144-401e92210002",
    "name": "MainWindow",
    "clientSize": { "width": 740, "height": 550 },
    "properties": {
      "title": { "type": "string", "value": "Form example" }
    },
    "events": {},
    "content": {
      "id": "e4fbfe56-f872-4a25-8144-401e92210003",
      "type": "pd.text-block",
      "name": "statusLabel",
      "properties": {
        "foreground": { "resource": "accent" },
        "is-enabled": { "type": "bool", "value": true },
        "text": { "type": "string", "value": "Ready" },
        "width": { "type": "nullable:f64", "value": null }
      },
      "events": {},
      "metadata": {},
      "children": []
    }
  },
  "resources": {
    "accent": {
      "type": "brush",
      "value": {
        "kind": "solid",
        "color": { "red": 32, "green": 103, "blue": 177, "alpha": 255 }
      }
    }
  },
  "assets": {}
}
~~~

Each object has the fields shown. Element name and window content are nullable. A child entry has a string slot, a typed properties map for edge-local values, and an element. The global child array preserves ordinal order within each slot. Canvas and grid attached values, and the dock side, belong to the child element's properties. A tab header belongs to its tab edge. The window accepts title, chrome, resizable, minimum-client-size, and maximum-client-size. Client dimensions are positive logical units. Event maps hold a stable event ID and the developer's C# handler identifier. Metadata holds authored string keys and values.

Document, window, and element IDs must be distinct. Names must be valid in the document's reserved-name and collision rules. Registry validation checks slot capacity, applicable properties, and event IDs. Detached built-in property assignments and grid relationships are validated before the app prepares a candidate design. The application only uses the built-in registry for opened files.

## Value envelopes

A missing property key has no authored assignment. A value envelope holds both the stored type and the value, including null or an explicit assignment equal to a registered default. A resource envelope holds the ordinal key of a typed literal in resources. Multiple assignments to a key resolve to the same resource object. Resource entries contain literals. The document stores no CLR assembly names, delegates, or dynamically loaded type information.

| Family | Wire representation |
| --- | --- |
| Scalars | string, bool, i8, u8, i16, u16, i32, u32, i64, u64, f64. Integers are JSON integers. Binary64 values use invariant round-trip formatting and retain signed zero and subnormals. |
| Nullable and enums | Prefix the value type with nullable: for a nullable value type. Registered enum IDs start with enum:. Values are the exact registered symbolic members, for example enum:orientation and Horizontal. |
| Layout | window-size, point, vector, size, rect, affine, thickness, rgba, grid-track, grid-tracks, split-definition, and items. Grid tracks contain unit, value, min, and max. Selection items contain text and accessibleName. |
| Brushes and typography | brush holds a kind of solid, linear-gradient, or radial-gradient. Concrete brushes can also be the stored type. Text format stores font, fallbackFamilies, direction, alignment, language, lineSpacingMultiplier, kerning, and standardLigatures. |
| Raster and vector | raster holds a lowercase source SHA-256 key. vector-asset holds viewport and root. Vector groups carry ordered children, affine transform, opacity, and optional clip. Shapes carry geometry, fill, stroke, strokeStyle, transform, opacity, and clip. |
| Paths and curves | path contains ordered contours and fillRule. Each contour contains start, segments, and isClosed. Variants carry a kind, including line-segment, quadratic-bezier, cubic-bezier, rational-quadratic, ellipse-arc-segment, and curve-segment. Curve payloads carry original definitions, including periodic spline degree, knots, weights, control points, closure, Catmull–Rom points and boundary, and circular or elliptical arcs in turns. |

Nested objects have explicit fields from the [value mapping table](../src/PD.Serialization/ValueShapes.cs). Spline periodicity in this version uses the public uniform-periodic definition. Shapes and curves run the existing constructors during load. Serialization and source generation leave rendering approximation to the runtime. The existing 0.25 physical-pixel conversion policy applies equally to authored and generated geometry.

## Binary assets

The assets map is keyed by lowercase SHA-256 of original encoded bytes. Each entry contains kind (png, jpeg, or font), canonical base64 data, and license. A font reference also carries faceIndex. A license entry is null or has notice and redistribute fields. The reader checks the bytes against their hash before handing them to a decoder. It caches raster objects by hash and font faces by hash and index. The authoring decode path preserves PNG and JPEG bytes. Ordinary runtime raster decoding may discard those bytes, in which case an authoring save diagnoses the asset and asks for the original.

Version 1 accepts embedded local bytes. File paths and URLs cannot serve as asset references. An absent, inconsistent, or unreferenced asset table entry is an error. The portable document retains unused named resources. Generated runtime bundles emit only the binary assets they need. An export requires a redistribution grant and a notice for each emitted asset. This is information supplied by the developer and ProjectPD does not independently verify licensing. Retain the relevant notices when distributing a project or its binaries. The scaffold includes the Noto OFL notice and carries the pinned mathematics package license through the runtime project.

## Limits and compatibility

| Budget | Version 1 limit |
| --- | ---: |
| JSON input and canonical output | 32 MiB |
| JSON nesting | 256 levels |
| Authored element depth and count | 64 levels and 10,000 elements |
| Map assignments including events and metadata | 100,000 |
| Named resources and binary asset counts | 1,024 each |
| Ordinary UTF-8 strings | 64 KiB each |
| Total original binary asset bytes | 16 MiB |
| Decoded/retained assets | 64 MiB across raster pixels and retained font-face buffers |
| Typed value objects and collection entries | 100,000, with stricter runtime geometry limits still enforced |

Unknown members, duplicate members, unsupported value types, and unknown versions fail with a diagnostic. A future reader can migrate explicitly supported older versions into the current model. Opening a document leaves the original bytes in place until a save. The format excludes live focus, gestures, runtime user input, platform handles, camera state, and history. Advanced graph series and timeline channels, callback-backed values, and complex tree item payloads are Phase C design work.

Version 2 defines the advanced authoring extension. The automatic writer continues to use this v1 format for v1-representable designs. [Version 2 specification](PdformV2.md)
