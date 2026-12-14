# PDV Studio tutorial

This tutorial applies to the Avalonia build of PDV Studio. The original native tutorial remains in the repository at `pd-native-final`.

## Build a form

1. Launch the Windows x64 Release Designer. A new form opens with a freeform Canvas.
2. Drag **Button** and **TextBox** from the Toolbox to different positions. Drag the controls to move them and drag a selected control's handles to resize it.
3. Select a control in **Hierarchy** to inspect it. A Button can contain an authored TextBlock. Select that child to change its caption. Enter commits a text or numerical draft, and Escape restores the draft.
4. Use **Edit** to duplicate or delete controls and **Arrange** to align, distribute, resize, or reorder them. Drag on empty artboard space for a marquee selection. Ctrl-click adds or removes an item. Undo and Redo apply to document edits.
5. Select **Preview** to use the controls interactively. **Return to Design** restores the editing surface. See **Output** for diagnostics.

## Try the authoring tools

Set **Window W** and **H** on the toolbar and click **Fit**. Compare the authored client size with the zoom percentage and the interface and DPI readouts. Right-click a Toolbox **Context menu**, choose **Insert into…**, and select the Button's attachment slot. Repeat with a **Menu item** inside that menu. Inspect the resulting hierarchy.

Search the Inspector for **Margin** and change one side. In Generated C#, locate the control variable and the new property assignment. Reset the row and compare the generated code again. A local value can equal the default while still producing an assignment. Reset removes that local value.

Open **Preferences > All preferences** and search for **density**. Preview a font size, then change pages without applying. Check that the form and generated code stayed unchanged. In **Preferences > Appearance**, choose **Low Contrast Dark**, change the Graph Editor background and try **Reset** beside that color. Choose **Cancel** to return to your saved theme. See the [user guide](DesignerUserGuide.md) for resource workflows and owner checks.

## Edit values and shared resources

Use a decimal point and optional exponent in the Inspector and brush geometry fields. Group separators are rejected. Interface preferences use the current culture and runtime numerical controls use their configured culture. For an existing transition, enter milliseconds and choose **Apply** without reopening the function picker. The minimum interval is one tick (0.0001 ms).

In a project, select a local function in Resource Manager and choose **Copy function to project library**. Choose **Use project resource** in each dependent form, then assign the shared function. **Undo** and **Redo** follow project edits in chronological order across open forms. Save All persists the library. Undoing its creation removes the manifest link and leaves any already saved library file intact.

In a docked editor, **Apply** commits the draft and **Cancel** discards it. A modified draft blocks shutdown and form switching until resolved. Editing the underlying definition asks before discarding changes. Keep the editor open to continue working.

## Customize Designer controls and shortcuts

Open **Preferences > Keyboard shortcuts**. Search by command name, category, ID, or shortcut. Select a command and scope, focus the capture field, and press the desired keys. Use **Assign shortcut** to add it or **Reassign from other command** when the same scope already uses it. Select an existing assignment to remove it. You can restore one command or the entire keymap and import or export a keymap JSON file. Menus display the primary shortcut and tooltips list additional assignments.

Focus determines which context receives the key. Delete removes authored controls on the artboard and removable interpolation points or keyframes in the graph and timeline editors. Fixed-degree Bézier points and spline definitions with authored knots retain their required point counts. Graph, timeline and vector editors offer Undo and Redo for individual draft gestures. **Apply** commits the resource draft as one document Undo operation. Standard text editing and Tab navigation remain available. The default F5 shortcut switches between Design and Preview.

For [grid and snapping preferences](DesignerUserGuide.md#grids-and-precise-editing), open **Preferences** and choose a workspace. Toggle **Grid** and **Snap** separately. In a graph or timeline, use Ctrl+wheel for horizontal zoom and Ctrl+Shift+wheel for vertical zoom. Select a point or keyframe and use **Edit coordinates…** to bypass display formatting and snapping.

Use **Preferences > Interface** to set interface scale and font size, choose Compact, Standard, or Comfortable density, and adjust the toolbar size, resize and plot handle hit areas, and splitter width. Click **Apply** to see the result. Graph, timeline, shared-region and vector handles share the plot selection radius. Artboard and mathematical zoom have their own controls.

## Add mathematical content

1. Place a **Graph editor**, **Timeline editor**, or **Vector view**.
2. Create a resource in **Resources** or import a local SVG, image, or font. The inspector offers a graph or timeline resource picker for plot controls. For vector and image controls, set the corresponding source resource key.
3. Open a graph or timeline resource to drag curve points, keyframes, or shared boundaries. An offset grab keeps the same relationship between the pointer and the point throughout the drag. **Apply** commits a resource edit. **Edit definition** provides the portable data for detailed mathematical settings.
4. Open a vector resource. In **Select**, drag the handles on a line or curve to move its existing points. To add a shape, select a shape tool and drag within the viewport. Select a marker and use **Edit coordinates…** for its exact local position. Use the definition editor for knots or weights.
5. Open a brush to choose solid, linear gradient, or radial gradient. Edit colors and exact offsets in the swatch editor. Add a redistribution notice through the resource's **Asset license** action when an imported asset may be distributed with the exported application.

## Author mathematical functions

1. Open **Resources > Function Library** and choose a function. Enter the domain and parameters, then apply them to inspect the preview. Use the derivative checkboxes and **Continuity and range** to see what the shared evaluator can report.
2. Save a named preset, then open a graph or timeline. Select a scalar series, outgoing keyframe segment, local region, or shared channel region and open **Function Library**. Choose **Assign resource** for a live link or **Use local definition** for an independent copy. Apply the plot draft.
3. In a project, use **Resource Manager > Copy function to project library** to make a project-wide preset. Select it and choose **Use project resource** on each form that needs it. Save the project to persist the library and form links.
4. Place **Function Picker** from Toolbox. Choose its category and default definition in the Inspector. Add a **Function changed** handler name and implement the generated signature in handwritten C#. [Developer reference](AvaloniaDeveloperReference.md)
5. Right-click workspace tabs to move them to another panel. Splitter widths and panel visibility persist in the Designer profile.

## Generate and run an application

1. Add a handler name such as `OnSubmit` to the Button's **Activated** row. The Designer shows its Avalonia signature.
2. Observe **Generated C#**. Choose **Readable style** or **Fully qualified style** in **Code**.
3. Choose **Create runnable application** and select an empty folder. The Designer creates a project file, startup files, generated form files and a handwritten partial class with starter handlers. Write your behavior in the handwritten file.
4. Use **Export generated C#** to regenerate after design changes. Add the new members shown in generated diagnostics when you change declarations after scaffolding. The Designer protects existing handwritten files and checks generated-file ownership before replacing files.
5. Choose **Build Windows x64**. Review **Output**, then choose **Run last build**. The same project also builds from the .NET SDK without the Designer.

For more than one window, create a `.pdproject`, add forms, and press **Ctrl+Shift+A** for the docked App pane. Right-click a second independent window and choose **Set as startup window**. Notice how the startup indicator changes. Undo, then compare `ProjectForms.CreateStartup()` in each generated version. **Create runnable application** exports the startup form and its related windows as one project. The generated `ProjectForms` class exposes creation and owner/modal helpers for relationships declared in the project file.

To define application shortcuts, select the form and use **Edit application declarations**. Supported declarations generate Avalonia `KeyBinding` entries that call application commands. Designer shortcut preferences belong to the editor session and profile.

## Try a reusable control

Create a component containing a Slider, then place the definition in two empty Borders. Override the value on one instance. Read the generated setter and locate the two constructor calls. Each call creates a different object. The assigned double belongs to one instance. See [component libraries](ComponentLibraries.md) to move the definition into a second project and [the SDK guide](SDK.md) to build a mathematical export away from the checkout.

## Open an older design

Open the original `.pdform` to inspect or preview it. Review compatibility messages in **Output**. Saving a changed standalone v1–v6 form prompts for a new file. Saving edited legacy members of a project requires confirmation and preserves their original bytes in separate backup files. Native generated applications stay buildable against the legacy tag. Export an Avalonia copy to a separate folder and adapt handwritten native event signatures there.
