# Component libraries

1. Open a project, choose **Structure**, enter a unique C# name and choose **+ Component**. Add unbound controls to the definition. Under **Instance properties**, keep the fields you want, optionally name each field and apply. Existing eligible controls start exposed. Remove active overrides before making a field private.
2. Place an empty Border in a consumer, open Structure, select the host and definition, and set optional overrides. Each placement creates an independent instance. Revisit a consumer after editing the definition. Unset overrides inherit the new defaults.
3. Choose **File → Export component library…**. Supply a numeric version such as 1.0.0 and a new `.pdcomponents` path. Export includes all project component definitions, nested links, compatible actions and transitive shared resources localized into each form. Disconnect project-specific page destinations first. Supply asset redistribution grants and notices.
4. In a second project use **File → Import component library…**. Inspect the imported definitions, place them, then save. The library version and source project ID are recorded on the imported root. Import is an additive member creation outside Undo. Close without saving to discard it along with any other unsaved changes.

| Unbound target | Instance property | Generated setter |
| --- | --- | --- |
| TextBlock, TextBox | string | Text |
| CheckBox, ToggleButton | Boolean | IsChecked |
| Slider, ProgressBar | finite double in the literal range | Value |

The element ID identifies a field. `studio.componentField` metadata supplies its alias or a private marker. This is a fixed set of typed control properties. Arbitrary developer code and arbitrary CLR property declarations are excluded. Empty text, false and zero count as explicit assignments. Native M9 v2 project files still read. The writer omits absent numeric fields. M9 readers reject the new numeric override key and do not understand new target types. Keep a separate project copy for earlier Studio builds.

The schema 1 JSON envelope identifies ProjectPD.Components and carries a source project GUID, version string, base64 v7 forms, component instances and actions. The file is capped at 64 MiB. The destination project still has its own 256-member and 1 MiB manifest limits. Studio validates references, names, cycles, expansion and generation before adding definitions. Conflicts reject the import. It never overwrites a same-ID definition. Imported copies evolve locally. Updates propagate inside a project, with no automatic synchronization across projects. Handwritten event implementations do not travel with the library.
