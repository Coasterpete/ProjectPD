# ProjectPD form format version 3

Version 3 retains the v2 root and adds the required `features` object. Existing v1 and v2 documents use their established readers and canonical writers. Automatic output selects the lowest compatible version. Explicit downgrade of a form that uses Phase B declarations fails before publication.

```json
{
  "sources": [{ "id": "position", "valueTag": "f64", "canWrite": true }],
  "converters": [],
  "bindings": [{
    "targetId": "00000046-0000-0000-0000-000000000000",
    "propertyId": "value",
    "sourceId": "position",
    "mode": "TwoWay",
    "updateTrigger": "EditCommit",
    "converterId": null,
    "fallbackValue": null,
    "nullValue": null,
    "sampleValue": { "type": "f64", "value": 0.3 }
  }],
  "commands": [],
  "shortcuts": [],
  "transitions": [],
  "inspections": [],
  "captionButtons": [],
  "workspaces": [],
  "trees": [],
  "sharedResourceIds": [],
  "startupPlacement": "CenterOwner",
  "iconResourceId": null
}
```

`features` uses the checked-in shape table. Transition durations and tooltip delays are integer .NET ticks. Shortcut modifiers and transition trigger flags use integers. Workspace nodes discriminate `group` and `split`. Ordered children, panes and trees retain author order. The writer sorts declarations by stable identities within their groups. Typed value envelopes distinguish a literal null from an absent fallback, substitution or sample. The reader applies the existing document, structure, and asset budgets. [Value shapes](../src/PD.Serialization/ValueShapes.cs) · [Version 2](PdformV2.md)

Sources, converters, inspection sources and commands are symbolic declarations. Design and Preview read declarative sample values. During application startup, generated code resolves runtime registrations and attaches them through public APIs. A form using shared resource GUIDs opens with its library as context.
