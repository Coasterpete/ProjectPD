# Author and run a ProjectPD application

## Build the designer

Use a compatible ProjectPD checkout and a .NET 10 SDK. Follow the [repository build instructions](../README.md#build-and-test) to pack the approved QuantumDynamixLib Phase B source into a local feed. ProjectPD's runtime geometry project pins QuantumDynamix.Mathematics to 0.1.0-phaseb.1.

If the checkout already has a Release build, launch PD Designer directly using the matching x64 or x86 .NET 10 runtime. [Current Designer and review application paths](M6Efficiency.md#launch-the-current-builds)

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

The quickest way to give a control its data is to double-click it. Double-click a GraphEditor, TimelineEditor, VectorView, or ImageView, or click its *Assign …* badge. The Designer opens the connected resource, creates and connects a new one, or offers a menu to assign an existing resource. Graph, timeline, and vector editors open below the artboard. Drag their tab to dock them elsewhere, or choose **Open in window**. The **Resources** tab beside Hierarchy lists every resource with search and category filters and shows where each one is used. Select a control and a resource, then choose **Assign**. In the Inspector, a resource key row such as *Background key* has **New** and **Edit** buttons. Right-click a control and open **Resources** for the same commands. Each create-and-connect action is one Undo step. [Resource authoring](M7PhaseA.md#resource-authoring-and-discovery)

To change a brush, click its swatch, for example **Background** in the Inspector or **Stroke** in the graph editor. Drag the pickers to see the change live. Each completed drag is one Undo step. Click a shared brush swatch to link the brush, or choose **Save as shared brush** to create one. A linked brush says so. Choose **Edit shared brush** to change every use, or **Unlink** to change only this item. [Brush editing](M7PhaseA.md#brush-editing)

Each graph series and timeline channel has a **Width mode**. **Fixed** keeps the curve the same thickness while you zoom or pan, and it is the default for new series. **Graph coordinates** makes the thickness follow the axes, as in earlier forms. [Fixed-width strokes](M7PhaseA.md#fixed-width-plot-strokes)

Use **Resources → New**, **Resources → Edit**, or **Resources → Resource manager** to create and edit artwork, colors, brushes, appearances, styles, themes, graphs, and timelines. A legacy resource can be promoted by choosing **Edit**. Choose **Manage** to rename or duplicate a resource, inspect its uses, select a replacement for safe deletion, or export its library closure. Use the Resources menu to import local SVG, font faces, or a library file. Record permissions and notices under **Asset licenses** before distributing source assets or derived artwork.

- **Vector artwork.** Create a VectorArtwork resource. In the vector workspace, choose **Cubic Bézier** or **NURBS** and drag across the drawing area. Choose **Select** and drag a point handle. Square blue handles mark controls, green circles mark interpolation points, and violet markers show evaluated positions. The path inspector shows closure and parameter data. Edit fill, stroke, opacity, clipping, and the affine map in the inspector. Use the same resource as the source of two VectorView controls.
- **Control appearance.** Add a Button and create an Appearance resource. Add a normal variant and assign vector artwork to its background layer. Add hovered, pressed, and disabled variants in increasing priority order. Change scaling and anchors, then interact with the sample buttons. Apply the resource to the Button and use form Preview to check its usual activation behavior.
- **Theme.** Create Brush and Typography resources and a Style resource. Select the target control, optionally add class or state conditions, and choose typed setters. Add the resources and ordered styles to a Theme. Preview the theme in its workspace, then apply it to the form in one edit. Explicit local properties continue to override the theme.
- **Plots.** Create a Graph or Timeline resource, then add a series or channel. Drag a graph control point, timeline keyframe, or region boundary. Undo and Redo in the plot workspace. Set domain bounds, grid appearance, and the evaluation marker separately from temporary zoom. Select a compatible GraphEditor or TimelineEditor and connect the resource. Save, close, and reopen the form to check the original definitions.

The designer selects v2 automatically for advanced resources. **View → Generated Source** opens the Readable C# view. Toggle **Fully qualified** in that panel or choose the style in the application export dialog. Both styles use the same authored values and preserve developer-owned files during regeneration. [Version 2 format](PdformV2.md)

## Customize the Designer and edit properties

Open **Edit → Preferences** (**Ctrl+,**) and search by setting name or choose a category. Preview appearance, fonts, scale, grid, and rulers while the dialog is open. **Apply** commits the current draft and **Cancel** discards changes since the last Apply. New profiles start with the dark reference appearance. Choose **System** to follow Windows or select Light, Dark, or High contrast. Use **Appearance** to edit theme tokens, import or export a `.pdtheme`, or import a legacy resource-only style overlay. Import a local shell font from **Fonts and Scaling**.

**Fonts and Scaling** lets you set the Interface, Heading, and Code fonts independently. Leave a font field blank to use its default. PD Designer bundles Overpass Mono and uses Noto Sans as a glyph fallback. A form's typography is controlled by its own properties, resources, and theme. [Designer font assets and license](M7PhaseA.md#designer-typography)

Use **View → Panes** to show the Toolbox, Hierarchy, Inspector, Output, or Generated Source. Drag splitter edges to resize panes and drag tabs to reorder or dock them. Use **View → Workspaces → Save current as** to name the arrangement, and choose **Reset** to restore the saved arrangement. Order and hide toolbar groups on the **Workspace** preference page. Search commands with **Ctrl+Shift+P** or edit their bindings on the **Keyboard** preference page. Recent forms and projects are listed under **File → Open Recent**.

The Inspector can group properties by category or sort them alphabetically. Use **Modified only** to find entries authored locally, including an explicit null or a value equal to a default. Hover over the name or source label to inspect value provenance. **Reset** removes a local assignment. Ctrl-select controls on the artboard to edit shared properties. A mixed selection shows **Mixed** and applies a valid change to the selection in one Undo operation.

Use the component fields for sizes, insets, points, and transforms. They preserve the existing value of untouched components. **Preferences → Numeric Display** selects the display precision and input culture. Choose a round-trip format to see all stored digits or use a shorter format for inspection. The grid track editor lets you choose Auto, Fixed, or Star independently and update, reorder, add, or remove tracks before applying the list.

Use **View → Grid options** to choose the artboard pattern, origin, spacing, subdivisions, and colors. Snapping uses independent horizontal and vertical spacing by default. Select **Match visible grid** to follow the grid's finest authored divisions, and hold Shift to bypass snapping during a drag. Arrow keys nudge Canvas controls. Use Shift+arrow for the large step. **Ctrl+0** fits the form, **Ctrl+1** shows 100%, and **Ctrl+2** frames the selection. Select a GridPanel or its content to see track boundaries and spacing in logical units. Dragging to a StackPanel, GridPanel, or DockPanel previews the layout placement before committing it.

Copy or cut selection roots with **Ctrl+C** or **Ctrl+X**. Use **Ctrl+V** to paste with a Canvas offset or **Ctrl+Shift+V** to keep Canvas coordinates. Right-click the artboard and choose **Paste** to place the copied group at the pointer. Check Output for omitted event handlers or slot properties when pasting into another form. One Undo reverses the paste and its resource additions.

Place **Grid overlay** from the **Display** category to put a grid in the generated application. Edit **Grid Appearance** in the inspector. To share an appearance among several overlays or plots, create a **GridAppearance** in the resource library and apply it to the selected controls. Use **Plot Appearance** to configure the horizontal and vertical number formats, legend, headers, and shading separately from the grid. In a shared-region plot, click the legend to select a channel and Ctrl+click to toggle visibility. With the plot focused, use Ctrl+Left or Ctrl+Right to select a channel and Ctrl+Space to toggle it. [Appearance persistence](PdformV5.md)

Set a Theme resource’s **Base appearance** to **Light reference**, **Dark reference**, or **Custom theme**, then apply it to the form. The application's theme is used in Preview. For standalone development, the generated `FormAppearance.cs` is application-owned and selects the initial theme through `ReferenceControlThemes`.

## Refine artwork and review plots

- Drag in the graphical color picker to set saturation and value, hue, or alpha. The checkered alpha strip shows transparency. Hexadecimal and byte fields remain available for exact channel entry. In the resource editor, link a brush or selected gradient stop to a named palette entry. Adjust gradient stops on the strip or use the geometry handles to change the linear endpoints or the radial center and radius.
- In the appearance editor, select the authored variant and layer before replacing it. Choose an explicit state or **Interactive** and change the sample size. **Show bounds** draws the interactive and content bounds, the selected variant's targets, and the fitted artwork viewports. **Save and apply** updates the appearance and attaches it to the selected control in one edit.
- In the vector workspace, show, hide, or lock a layer while editing. The earlier and later actions change the authored paint order and can be undone. Select one editable point to enter exact coordinates. Control polygons, interpolation points, and evaluation markers retain their separate editing roles.
- In graph and timeline workspaces, use the legend or list to choose a series or channel. Change the axis titles, numerical tick format, or minor grid under **Apply display options**. These options affect the authoring view. The authored units, plot elements, regions, and underlying values keep their existing persistence behavior.
- On a focused Designer plot, wheel zooms at the cursor. Ctrl+wheel zooms horizontally, Ctrl+Shift+wheel zooms vertically, and Shift+wheel or the horizontal wheel pans horizontally. Middle-drag pans both axes. Use **Home** to frame all and **F** to frame the selection. Configure the wheel step, frame padding, or graph-point snap intervals in **Preferences → Graph and Timeline Editors**.

Open the Curve Review sample for a worked example of managed controls, reusable mathematical artwork, and independent C# export. [Curve Review workflow](../samples/PD.Samples.CurveReview/README.md)
## Author a multi-window project

Choose **File → Project → New authored project** to create a `.pdproject` and its startup form. Use **File → Project → Forms** to add, rename, duplicate, remove, and select the startup form. Use the document tabs to switch between open forms. **Save project** writes membership and settings. **Save All** also saves edited forms. Closing a tab leaves its form in the project. [Project format](PdprojectV1.md)

Place application controls from the toolbox in a runtime layout. Use the menu-tree editor to add, reorder and nest menu items. Select a `WorkspaceHost` and open **Application → Declarations → Workspace layout** to arrange authored panes. For a binding, select a control and open **Binding**, then choose a property, declare a typed source ID, and select the mode and update trigger. JSON sample values appear in Designer. The exported application resolves source and converter IDs from its `FormConnections`. Command declarations resolve IDs from the application's `CommandRegistry`. [Form format](PdformV3.md)

Choose **Export authored project** to generate the forms and `ProjectForms.g.cs` in the project's output folder. For an existing SDK-style project, import the generated `ProjectAssets.props` and reference the runtime projects or assemblies. Startup code constructs its `ApplicationHost`, registers connections and commands, and calls the generated factories. **Build** and **Run** are explicit actions. Use the .NET 10 SDK. New source-backed projects under the checkout locate it from their project file. Designer can also use the checkout it was launched from for external project folders. Standalone CLI builds from outside both can set `-p:ProjectPDRoot="C:\DEV1\ProjectPD"`. [Three-window fixture](../samples/PD.Samples.ApplicationReview/README.md)

## Edit typography and shared regions

1. Use **File → Import → Font face** for a TrueType or OpenType face. Open the font or a Typography resource to change the specimen text, choose an installed family and style, or select an embedded face. Imported variable faces show the axes that both native providers can realize. A blank coordinate uses the font's default. Typography resources apply tracking, line spacing, ligature and kerning switches, and an ordered fallback list.
2. Assign the Typography resource to a control's text format. Use **Asset licenses** to record permission and notices for exported font data. **Create outlined artwork** copies positioned glyph paths from the specimen into a vector resource. For that command, every used font needs a recorded permission. [Typography architecture](M6PhaseC.md#typography-and-vector-operations)
3. Create an empty Graph or Timeline resource and use **Shared regions** to install the five-channel distance example. Close and reopen the resource. Connect it to a selected GraphEditor or TimelineEditor. Drag an interior boundary to stretch the neighboring regions in every channel. An invalid move reports the channel and boundary when continuity prevents the change.
4. Select a channel to edit its legend label, choose a named stroke brush, or change its stroke width. Select a region start to edit eased values or set Hermite values and local slopes. At an interior boundary, select **Left** or **Right** to inspect and edit that side's value. **Split region** retains each local function on the two subintervals. **Merge across boundary** retains both pieces inside one region. **Insert eased region** splits and replaces the selected channel's right-hand piece in one edit. Use **Inspect continuity** to see the two one-sided jets. The viewport and axis labels can describe distance, time, or any finite ordered mathematical domain.
5. In the vector workspace, choose an open path to edit its points, split a mathematical segment, insert a spline knot, or elevate a supported Bézier span. Join compatible paths by selecting them in endpoint order. For Boolean operations, use two sibling rectangles or closed axis-aligned paths. The result is new editable artwork in the layer list. [Geometry scope and guarantees](M6PhaseC.md#typography-and-vector-operations)

## Read the generated C# after an edit

Select a control and choose **View → Generated Source**. **Declaration** goes to the generated field or local construction line. Find the constructor, the property assignments, and the method that attaches the child to its owner. Change a property in the Inspector, reopen the source view, and use **Compare last edit** to see the changed assignments. **API reference** shows registered property types, handler signatures, and bindings or command IDs for the selection.

An event declaration connects a delegate to a named method in your handwritten partial class. That method can call your application services or update your model. A binding connects a property to a registered typed source, and a command resolves through `ApplicationHost.Commands`. Use **Application → Build results** to inspect SDK diagnostics by file and line, then return to the matching generated declaration or handwritten source. [Phase B generated application example](M6PhaseBQualification.md#read-the-generated-c)
