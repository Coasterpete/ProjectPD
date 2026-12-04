# ProjectPD form format version 4

Version 4 retains the version 3 root and adds fields to the existing typed value shapes. Readers select a shape table by the root version. Existing v1–v3 values keep their field names, meanings, and canonical writer order. The writer chooses the lowest compatible version. An explicit downgrade rejects incompatible values before publication. `.pdproject` v1 points to a resource-only `.pdform` v2 or v4 using the same path and identity rules. [Version 3](PdformV3.md) · [Project format](PdprojectV1.md)

| Typed value | Version 4 fields |
| --- | --- |
| Font description and named font | `variations` contains ordered tag/value coordinates. A runtime font description uses canonical tag order. Imported font bytes and face index keep their existing asset identity. |
| Text format and typography | `tracking` stores the binary64 advance adjustment in logical units. Zero preserves the previous layout behavior. |
| Vector group and shape | `isVisible`, `isLocked`, and `transformOrigin` belong to the stable node. Artwork realization uses visibility. The editor uses locking and the origin. Rotation about an origin publishes the resulting affine transform. |
| Graph and timeline | `sharedRegions` contains one ordered `boundaries` array of IDs and coordinates and one ordered `channels` array. Each channel stores an ID, name, paint, function array, and join constraints. Functions occupy the intervals between consecutive boundaries. |
| Plot view | `sharedRegionDisplay` stores horizontal and vertical unit labels and visibility of grid and axis labels. |
| Scalar functions | `v4-scalar-restriction` retains the source and subinterval. `v4-scalar-remap` retains the source, selected source interval, and target interval. Both preserve the local function definition. |

Each join refers to an interior boundary ID. The flags and tolerances designate exact linked endpoint values, optional absolute value tolerance, and optional absolute first-derivative tolerance. Absent tolerances are null. Derivative tolerances are expressed in the shared horizontal domain's units. A new partition or edit validates all channel definitions and constraints together. Generated files construct the same mathematical model with the public runtime APIs. [Value shapes](../src/PD.Serialization/ValueShapes.cs) · [Region semantics](M6PhaseC.md#shared-region-model)
