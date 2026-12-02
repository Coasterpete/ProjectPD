# Author and run a ProjectPD application

## Build the designer

Use a compatible ProjectPD checkout and a .NET 10 SDK. Follow the [repository build instructions](../README.md#build-and-test) to pack the approved QuantumDynamixLib Phase B source into a local feed. ProjectPD's runtime geometry project pins QuantumDynamix.Mathematics to 0.1.0-phaseb.1.

~~~powershell
$env:ProjectPDRoot = (Resolve-Path 'C:/DEV1/ProjectPD').Path
$env:RestoreAdditionalProjectSources = (Resolve-Path 'C:/DEV1/QuantumDynamixLib/artifacts/phase-b/feed').Path
dotnet run --project "$env:ProjectPDRoot/src/PD.Designer.App/PD.Designer.App.csproj" -c Release -r win-x64
~~~

Set those paths to your local checkouts. The generated project uses the ProjectPDRoot property. The application scaffold includes its own .NET 10 SDK selection. The runtime binary can be moved with its output files and run on a compatible machine with the matching .NET 10 runtime.

## Author the form

1. Choose **File → New design**. Drag a Canvas onto the artboard. Drag a TextBlock, TextBox, Button, CheckBox, and Slider from the toolbox onto it. Use the toolbox search to narrow the list.
2. Select controls and set their **Name** properties. For this exercise use statusLabel, messageInput, submitButton, includeOption, and levelSlider. Change the text of the TextBlock to **Ready**. Commit text fields with Enter.
3. Select submitButton. In **Events**, enter OnSubmit in the **Activated** row and press Enter or click **Set**. The Events pane displays the expected runtime argument type.
4. Choose **Save As** and save MainWindow.pdform. Use **Close design** and **Open** to check the saved form. Use **Preview** to interact with a fresh designer realization.
5. Open **File → Generated source** to view and copy the C# for the current form. The viewer uses the selected element to locate its declaration.
6. Choose **Application → Create application project**, select an empty folder, and choose a namespace. Check the option to create initial code-behind and handler stubs if you want a new MainWindow.cs. The new project's MainWindow.pdform becomes the open authored document.

## Add a handler and run

Edit MainWindow.cs and put the logic inside the generated starter stub. Use the namespace you chose at export.

~~~csharp
using PD.Controls;

namespace ProjectPD.Application;

internal partial class MainWindow
{
    private void OnSubmit(object? sender, ActivationEventArgs e)
    {
        statusLabel.Text = string.IsNullOrWhiteSpace(messageInput.Text) ? "Submitted" : messageInput.Text;
        if (includeOption.IsChecked) levelSlider.Value = 70;
    }
}
~~~

The handwritten Program.cs selects the Windows backend and Skia CPU renderer, and composes the clipboard, theme and text services, visual tree, input manager, native presentation, and dispatcher lifecycle.

Select **Application → Build** and confirm the trusted project and target configuration. MSBuild can execute the selected project's build-time code. Review the diagnostics, then choose **Application → Run**. This starts the compiled executable separately from Designer Preview. The SDK workflow provides the same build and execution boundary.

~~~powershell
dotnet build ProjectPD.Application.csproj -c Release -r win-x64
.\bin\Release\net10.0\win-x64\ProjectPD.Application.exe
~~~

For x86, use win-x86 and the matching .NET 10 runtime. Deploy the complete build or publish directory, with its native libraries and third-party notices. The stock exported application uses ProjectPD runtime projects and the pinned mathematics package. It can run from its build output independently of the project checkout or designer.

## Regenerate or add a form to an existing project

Change the interface in the designer and save the .pdform. Choose **File → Export C#** and select the application project folder with the same namespace. Then build again. MainWindow.g.cs and the manifest-owned resource outputs are updated. MainWindow.cs, Program.cs, and the project file are developer-owned. Renaming an authored control or handler may require edits in your code-behind.

An existing compatible SDK-style project can include the .g.cs through its ordinary compile glob. Reference the runtime assemblies and call the generated initialization methods during your own startup. If the export emitted _pd/<document-id>/assets.props, import that file from your project. Use the same logical resource names and keep the generated asset files and notices together. For example, use the document's GUID in the following import.

~~~xml
<Import Project="_pd/0123456789abcdef0123456789abcdef/assets.props"
        Condition="Exists('_pd/0123456789abcdef0123456789abcdef/assets.props')" />
~~~

The exporter stops if generated ownership cannot be established. Inspect the conflicting path and restore the recorded generated content or choose a different project folder. **File → Import image resource** keeps original PNG/JPEG bytes. **File → Asset licenses** records the permissions and notice needed for binary asset export. The editable design remains the source of interface generation.


## Author resources and apply them

Use **Resources → Resource manager** to create artwork, colors, brushes, appearances, styles, themes, graphs, and timelines. A legacy resource can be promoted by choosing **Edit**. Choose **Manage** to rename or duplicate a resource, inspect its uses, select a replacement for safe deletion, or export its library closure. Use the Resources menu to import local SVG, font faces, or a library file. Record permissions and notices under **Asset licenses** before distributing source assets or derived artwork.

- **Vector artwork.** Create a VectorArtwork resource. In the vector workspace, choose **Cubic Bézier** or **NURBS** and drag across the drawing area. Choose **Select** and drag a point handle. Square blue handles mark controls, green circles mark interpolation points, and violet markers show evaluated positions. The path inspector shows closure and parameter data. Edit fill, stroke, opacity, clipping, and the affine map in the inspector. Use the same resource as the source of two VectorView controls.
- **Control appearance.** Add a Button and create an Appearance resource. Add a normal variant and assign vector artwork to its background layer. Add hovered, pressed, and disabled variants in increasing priority order. Change scaling and anchors, then interact with the sample buttons. Apply the resource to the Button and use form Preview to check its usual activation behavior.
- **Theme.** Create Brush and Typography resources and a Style resource. Select the target control, optionally add class or state conditions, and choose typed setters. Add the resources and ordered styles to a Theme. Preview the theme in its workspace, then apply it to the form in one edit. Explicit local properties continue to override the theme.
- **Plots.** Create a Graph or Timeline resource, then add a series or channel. Drag a graph control point, timeline keyframe, or region boundary. Undo and Redo in the plot workspace. Set domain bounds, grid appearance, and the evaluation marker separately from temporary zoom. Select a compatible GraphEditor or TimelineEditor and connect the resource. Save, close, and reopen the form to check the original definitions.

The designer selects v2 automatically for advanced resources. **File → Readable generated source** shows the optional C# style, and the application export dialog lets you choose it. Both styles use the same authored values and preserve developer-owned files during regeneration. [Version 2 format](PdformV2.md)

## Customize the Designer and edit properties

Use the **View** menu to show or hide the Toolbox, Hierarchy, and Inspector, customize toolbar groups, and change the shell between the reference light and dark appearances. Drag splitter edges to allocate space among panes and drag tabs to reorder or dock them. **Reset workspace** restores the pane and toolbar arrangement. Workspace preferences are stored for the current Windows user outside the form and generated project.

The Inspector can group properties by category or sort them alphabetically. Use **Modified only** to find entries authored locally, including an explicit null or a value equal to a default. Hover over the name or source label to inspect value provenance. **Reset** removes a local assignment. Ctrl-select controls on the artboard to edit shared properties. A mixed selection shows **Mixed** and applies a valid change to the selection in one Undo operation.

Use the component fields for sizes, insets, points, and transforms. They preserve the existing value of untouched components. **View → Numeric display** selects the display precision and input culture. Choose a round-trip format to see all stored digits or use a shorter format for inspection. Display changes neither commit nor round the authored data. The grid track editor lets you choose Auto, Fixed, or Star independently and update, reorder, add, or remove tracks before applying the list.

Use **View → Grid options** to set minor spacing and the number of minor divisions between major lines. Show rulers or layout overlays from the same menu. Select a GridPanel or its content to see track boundaries and spacing in logical units. Dragging to a StackPanel, GridPanel, or DockPanel previews the layout placement before committing it.

## Refine artwork and review plots

- Drag in the graphical color picker to set saturation and value, hue, or alpha. The checkered alpha strip shows transparency. Hexadecimal and byte fields remain available for exact channel entry. In the resource editor, link a brush or selected gradient stop to a named palette entry. Adjust gradient stops on the strip or use the geometry handles to change the linear endpoints or the radial center and radius.
- In the appearance editor, select the authored variant and layer before replacing it. Choose an explicit state or **Interactive** and change the sample size. **Show bounds** draws the interactive and content bounds, the selected variant's targets, and the fitted artwork viewports. **Save and apply** updates the appearance and attaches it to the selected control in one edit.
- In the vector workspace, show, hide, or lock a layer while editing. The earlier and later actions change the authored paint order and can be undone. Select one editable point to enter exact coordinates. Control polygons, interpolation points, and evaluation markers retain their separate editing roles.
- In graph and timeline workspaces, use the legend or list to choose a series or channel. Change the axis titles, numerical tick format, or minor grid under **Apply display options**. These options affect the authoring view. The authored units, plot elements, regions, and underlying values keep their existing persistence behavior.

Open the Curve Review sample for a worked example of managed controls, reusable mathematical artwork, and independent C# export. [Curve Review workflow](../samples/PD.Samples.CurveReview/README.md)
