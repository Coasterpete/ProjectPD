# ProjectPD form format version 2

The version 2 root has required `format`, `version`, `id`, `window`, `resources`, `library`, `theme`, and `assets` members. The format string is `projectpd.form`. Resource entries in `library` are ordered by ordinal hyphenated GUID string and carry `id`, `name`, `kind`, `value`, and `originalSvg`. The latter is either null or a SHA-256 asset key. The element object adds a required nullable `plotResource` member. The root's `theme` is nullable. Ordered children, slots, handlers, metadata, legacy resources, and the existing typed value envelopes retain their v1 semantics.

~~~json
{
  "format": "projectpd.form",
  "version": 2,
  "id": "cc9a89c7-1e7b-4b0b-abcc-f1fa79ccdcf1",
  "window": {
    "id": "583ca98f-00b1-416e-8f55-21c98783192d",
    "name": "MainWindow",
    "clientSize": { "width": 740, "height": 505 },
    "properties": {},
    "events": {},
    "content": null
  },
  "resources": {},
  "library": [
    {
      "id": "b6a8c3db-cbe1-4943-affe-3f69663f0831",
      "name": "Accent",
      "kind": "Color",
      "value": { "type": "rgba", "value": { "red": 41, "green": 107, "blue": 158, "alpha": 255 } },
      "originalSvg": null
    }
  ],
  "theme": null,
  "assets": {}
}
~~~

The resource reference envelope is `{"resourceId": "<hyphenated GUID>"}`. The legacy envelope continues to use `resource` with its ordinal key. GUID and legacy names are distinct from binary identities. The resource kind constrains the materialized runtime type and every reference is checked against its consumer. Appearance variants, vector-node and contour trees, gradient stops, style precedence, graph series, timeline channels and regions, and scalar function segments retain their order. State masks are stored as integers and validated against the supported flags.

Advanced type tags and exact object fields are declared in [the checked-in value table](../src/PD.Serialization/ValueShapes.cs). The document contains supported curves, paths, keyframes, and scalar definitions. Periodic spline definitions retain their prescribed uniform periodic knots. Custom callbacks, delegate-backed templates, and unsupported polymorphic values are rejected. Properties distinguish missing keys from explicit typed nulls or defaults. Unknown, duplicate, and missing members are errors. A v1 object with only its version number changed fails the v2 grammar.

The `assets` table adds `svg` for compatible original bytes. The edited artwork is the authoritative vector definition. SHA-256, canonical base64, font face indices, and redistribution notices use the existing asset rules. Library exchange uses a v2 form with empty content and its selected resource closure. Record approval and notice data before distributing an exported library or derived artwork.

The codec uses the [v1 budget ceilings](PdformV1.md#limits-and-compatibility) for JSON, payloads, and typed entries. Library and legacy resources share the named resource ceiling. The resolver validates resource dependencies with a bounded recursion depth and retains immutable shared results. The v2 writer stages output before touching the destination. Automatic output continues to use the canonical v1 writer when all authored values are v1-representable. Explicit version 1 rejects advanced data before writing. Opening either version leaves its original bytes in place until save.

The generator reconstructs the runtime types through public ProjectPD APIs, shares reachable resource objects, and retains the generated-file ownership manifest and code-behind boundary. Fully qualified output remains the default. Readable output uses file-scoped aliases and ordinary setters for verified equivalent properties.
