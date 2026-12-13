# ProjectPD project format version 1

This remains the write format for compatible projects. See [application structure](AvaloniaArchitecture.md#application-structure) for the version 2 extension, upgrade behavior and cross-document checks.

A `.pdproject` manifest names the `.pdform` documents that belong to an application. The form document ID is its membership ID. The form's window name is its generated C# type name. The manifest's display name labels the form in Designer.

```json
{
  "format": "projectpd.project",
  "version": 1,
  "id": "00000064-0000-0000-0000-000000000000",
  "name": "Application Review",
  "namespace": "Review",
  "startupFormId": "00000001-0000-0000-0000-000000000000",
  "forms": [
    {
      "formId": "00000001-0000-0000-0000-000000000000",
      "displayName": "Welcome",
      "relativePath": "Forms/Welcome.pdform",
      "windowKind": "Independent",
      "ownerFormId": null
    }
  ],
  "sharedLibraryPath": "Resources.pdform",
  "generation": {
    "outputDirectory": "Generated",
    "sourceStyle": "Readable",
    "runtimeTarget": "Windows",
    "existingProjectPath": null
  }
}
```

The manifest is limited to 1 MiB and 256 forms. Startup must identify an independent member. An `Owned` or `Modal` entry requires an owner ID and the ownership graph must be acyclic. A caller passes the actual owner window instance to an authored factory. Manifest paths use normalized relative components. Designer checks reparse points at load and publication. Paths, IDs, display names and generated types must be unambiguous on Windows. Missing, unknown and duplicate manifest members are errors.

Shared libraries use resource-only `.pdform` v2, v4, v5, v6 or v7 documents with stable resource IDs and select the lowest compatible version. Generated views resolve project resources by stable ID. Each design builds its own runtime values. Designer stages each changed form and publishes the manifest last. A journal records the old and intended hashes before publication and lets an interrupted save resume after preflighting the recorded paths. Atomic replacement applies to each file. An external edit that conflicts with the journal requires resolution before recovery. [Form version 5](PdformV5.md) · [Implementation](../src/PD.Designer.App/ApplicationProjectFiles.cs)
