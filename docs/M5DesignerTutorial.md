# PD Designer tutorial

This tutorial applies to the Avalonia build of PD Designer. The original native tutorial remains in the repository at `pd-native-final`.

## Build a form

1. Launch the Windows x64 Release Designer. A new form opens with a freeform Canvas.
2. Drag **Button** and **TextBox** from the Toolbox to different positions. Drag the controls to move them and drag a selected control's handles to resize it.
3. Select a control in **Hierarchy** to inspect it. A Button can contain an authored TextBlock. Select that child to change its caption. Enter commits a text or numerical draft, and Escape restores the draft.
4. Use **Edit** to align, duplicate, or reorder controls. Drag on empty artboard space for a marquee selection. Ctrl-click adds or removes an item. Undo and Redo apply to document edits.
5. Select **Preview** to use the controls interactively. **Return to Design** restores the editing surface. See **Output** for diagnostics.

## Add mathematical content

1. Place a **Graph editor**, **Timeline editor**, or **Vector view**.
2. Create a resource in **Resources** or import a local SVG, image, or font. The inspector offers a graph or timeline resource picker for plot controls. For vector and image controls, set the corresponding source resource key.
3. Open a graph or timeline resource to drag curve points, keyframes, or shared boundaries. An offset grab keeps the same relationship between the pointer and the point throughout the drag. **Apply** commits a resource edit. **Edit definition** provides the portable data for detailed mathematical settings.
4. Open a vector resource. In **Select**, drag the handles on a line or curve to move its existing points. To add a shape, select a shape tool and drag within the viewport. Use the definition editor for exact coordinates, knots, or weights.
5. Edit a solid brush to preview its RGB or RGBA draft in the swatch. Add a redistribution notice through the resource's **Asset license** action when an imported asset may be distributed with the exported application.

## Generate and run an application

1. Add a handler name such as `OnSubmit` to the Button's **Activated** row. The Designer shows its Avalonia signature.
2. Observe **Generated C#**. Choose **Readable style** or **Fully qualified style** in **Code**.
3. Choose **Create runnable application** and select an empty folder. The Designer creates a project file, startup files, generated form files and a handwritten partial class with starter handlers. Write your behavior in the handwritten file.
4. Use **Export generated C#** to regenerate after design changes. Add the new members shown in generated diagnostics when you change declarations after scaffolding. The Designer protects existing handwritten files and checks generated-file ownership before replacing files.
5. Choose **Build Windows x64**. Review **Output**, then choose **Run last build**. The same project also builds from the .NET SDK without the Designer.

For more than one window, create a `.pdproject`, add forms, and use the form selector. **Create runnable application** exports the startup form and its related windows as one project. The generated `ProjectForms` class exposes creation and owner/modal helpers for relationships declared in the project file.

## Open an older design

Open the original `.pdform` to inspect or preview it. Review compatibility messages in **Output**. Saving a changed standalone v1–v6 form prompts for a new file. Saving edited legacy members of a project requires confirmation and preserves their original bytes in separate backup files. Native generated applications stay buildable against the legacy tag. Export an Avalonia copy to a separate folder and adapt handwritten native event signatures there.
