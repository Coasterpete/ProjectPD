# PDV Studio user guide

This guide covers [Application Structure](#application-structure), component exchange and Studio workspace preferences. **Desktop acceptance is pending.** The procedures below describe what to try and what to check. Use disposable copies of designs and a separate empty application folder. Keep a copy of your keymap and note your interface settings before testing.

[Start and navigate](#start-and-navigate) · [Application structure](#application-structure) · [Files and projects](#files-and-projects) · [Design and arrange](#design-and-arrange) · [Preferences](#preferences) · [Inspector](#inspector) · [Resources](#resources) · [Functions](#functions) · [Docked editors](#docked-editors) · [Code and applications](#code-and-applications) · [Acceptance checklist](#acceptance-checklist)

## Start and navigate

These local builds are ignored by Git. For a fresh checkout, follow the [build instructions](../README.md#build-and-test) and use the resulting output path. From `C:\DEV1\ProjectPD`, launch one of the self-contained M10 builds. See [Windows setup](WindowsDistribution.md) for other editions. Run the other separately. Omit `--check-startup`, which closes the window.

```powershell
.\artifacts\M10\release\win-x64\portable\PDV.Studio.exe
.\artifacts\M10\release\win-x86\portable\PDV.Studio.exe
```

The title shows the window name, an asterisk for unsaved changes, and **PDV Studio**. On a blank launch, check the welcome logo and choose **Dismiss**. Open **Help > About PDV Studio** to see the logo and version. Start on the central 740 × 550 **MainWindow** Canvas. Read the bottom status message after each operation. Open **View > Workspace > Show Output** for compatibility notes, exceptions and build output. A later operation can replace the message.

The top-level menu access letters marked in the source are F (File), E (Edit), A (Arrange), V (View), C (Code), R (Resources) and P (Preferences). Try Alt plus the letter with the main window focused. These are Avalonia access keys outside the Designer keymap.

**How to use the reference.** Each menu heading gives the path from the top bar. Prepare the selection in the row, open that menu, choose the exact label and follow the remaining steps. Slash-separated alternatives in tables are separate commands unless the slash is inside a bold label. A dash or omitted key means no Designer default. Dialogs using the standard button pair accept with the indicated affirmative button or Enter and dismiss with **Cancel** or Escape when the focused control allows it. Multiline editors can consume Enter. Windows file pickers and Avalonia text controls provide their own standard interactions.

**Availability.** Use Design mode for all document changes, including new/open, form switching, arrangement, style and namespace changes, resource editing and declarations. Finish any modal operation or docked resource draft first. The shell checks eligibility when invoked. An item can still look enabled when blocked. A local command needs its own row, editor or dialog. In Preview the Inspector and Resources pane are disabled. Click **Return to Design** if a shortcut goes to the preview control.

### Toolbar and View

Set **Window W** and **H** in device-independent pixels. Enter or focus loss applies a valid size. Escape restores the document value. **Fit** shows the window, **Frame** targets the selection and **Zoom** displays the current percentage and resets to 100% when clicked. **Grid** and **Snap** show a check for on and a dash for off. **Rulers** and **Guides** toggle overlays. The status bar separates interface scaling from Windows DPI. **C#** reveals generated source. **Export**, **Build** and **Run** remain separate actions. Build reveals Output. Check the destination in status after export.

Directly below the menus, **Open**, **Save**, **Undo**, **Redo**, **Preview** (changes to **Return to Design**) and **Fit** invoke the corresponding File, Edit and View actions below with the same keys. The active form selector appears only in a project. Choose a display name to switch. References to “form tabs” in qualification notes mean this selector.

| View command | Default | Steps and effect |
|---|---|---|
| Command palette… | Ctrl+K or Ctrl+Shift+P | From the shell, type a name, category or ID in **Find a command**, select an available action and choose **Run**. The list depends on focus and eligibility. |
| Design / Preview | F5 | Enter interactive Preview, try the realized controls, then toggle back. Preview cannot verify your handwritten callbacks or the generated process. |
| Fit artboard | Ctrl+0 | Reframe the current form after panning or zooming. |
| Frame selection | — | Select an element in Design and center the view on the selection. |
| Zoom artboard in / Zoom artboard out | Ctrl+plus (OEM plus key) / Ctrl+minus | Change centered magnification by ×1.25 or ×0.8 within 12.5–800%. |
| Zoom artboard to 100% | Ctrl+1 | Recenter at unit zoom. Interface and Windows scales still apply. |
| Toggle grid / Toggle snapping | — | Toggle the visible grid or snapping independently. Turning off Snap also disables edge and center attraction. |
| Toggle rulers / Toggle layout guides | — | Show or hide rulers or layout guides on the surface. These are design aids. |

In Design, roll the wheel over the artboard to zoom about the pointer. Middle-drag to pan. **Pan left**, **Pan right**, **Pan up**, **Pan down** move the view by 32 per invocation via the palette or an assigned Artboard key. These commands have no factory keys.

### View > Workspace

Select a tab or choose its **Show** command to reveal and focus it. The following are the default locations before layout customization.

| Command | Location and use |
|---|---|
| Focus artboard | Return keyboard focus to the central surface. |
| Show Toolbox | Left, **Toolbox**. Type in **Find controls** and drag a result. |
| Show Hierarchy | Left, **Hierarchy**. Expand the window tree and select a row to reach nested, covered or hard-to-hit elements. |
| Show Inspector | Right, **Inspector**. Select a window or element and scroll through its Inspector. |
| Show Resources | Right, **Resources**. Work with definitions and references. Also under **Resources > Show Resources**. |
| Show Generated C# | Bottom, **Generated C#**. Inspect the active form's generated source. |
| Show Output | Bottom, **Output**. Read diagnostics and build logs. |
| Toggle left panel / Toggle right panel / Toggle bottom panel | Collapse the named region or restore its prior size. |

Right-click a pane tab and choose **Move pane to left**, **Move pane to right** or **Move pane to bottom**. The tab joins that host. Choosing its current region does nothing. Drag the splitter beside or above a region, then release. Reopen Designer to check active panes, positions, hidden regions and sizes. Persisted sizes restore in the 50–1000 range. There is no floating-pane or arbitrary docking command here.

## Application structure

Press **Ctrl+Shift+A** or choose **View → Workspace → Show Application Structure**. The **App** tab can move between panels from its tab menu. Select a window, dialog, page or component to edit it. Bold marks the active design. The star marks startup. Follow owner or definition links, or choose **Shared resources…**. Right-click an independent window and choose **Set as startup window**. The File menu command applies to the active design. Change startup before assigning its old window an owner.

Use **File → Export component library…** and **Import component library…** to [exchange components](ComponentLibraries.md). Under **Resources**, **Toggle automatic graph and timeline creation** switches future placements between blank and preassigned. Studio reports the new state and remembers it. A single Undo removes both the new editor and its automatically created resource. A placed editor can also use **Create and assign…** in Inspector. Double-click an assigned plot to edit it. Welcome dismisses on a design change or opening or creating a document.

Create or open an application project under **File**. Choose **Structure** on the toolbar or **File → Application structure…**. The left side groups windows, pages and the component library. Click any name, owner, destination, component count or resource consumer to switch designs. **Design this…** returns to the active artboard. Studio retains each open design's selection and camera. Apply each change before switching. **Done** closes the workspace. Use Ctrl+S to write the project.

- **Windows**. Type a unique C# class name and choose **+ Window**. Select Independent, Owned (modeless) or Modal. Choose its owner for the latter two. Only an independent window can be startup. Check **Make startup window** on the desired one. Set the shutdown mode and choose **Apply window and application**. Explicit shutdown requires a Shutdown action or handwritten lifetime call.
- **Title bar**. Select the window in Hierarchy. In Inspector set Title, Resizable, client size, minimum and maximum and Chrome. Choose **Startup position** and **Apply position** in Structure. Choose Custom and add a WindowTitleBar. Add buttons to your design, choose each trigger in Structure and assign Minimize, ToggleMaximize or Close. Standard decorations remain the simplest way to use Windows controls. Connect Opened, Closing or Closed in Inspector. Closing receives cancellable event data.
- **Opening**. On the owner, add a Button or an actionable MenuItem. In Structure choose the trigger, OpenWindow and its destination, then **Connect or replace action**. Assign CloseWindow on the child or use its close decoration. Ownership alone does not display the child.
- **Pages**. Choose **+ Page**, design its controls and set the page lifetime. Add an empty Border on the source design and a button for each destination. In Structure choose the trigger, Navigate, destination and page host. Choose None, Fade or Slide and enter milliseconds. Connect Back and Forward triggers to the same host. In Preview try both directions. A persistent page retains its controls within the host. A transient content page is recreated on return. Check **Share source DataContext** for inherited state. A separate page can supply its own model in handwritten code.
- **Tabs**. Use an empty TabControl as the page host. Navigation creates a tab or selects the existing destination. Back and Forward select neighboring tabs. Reopening a transient destination replaces its content. Tab selection uses Avalonia's tab presentation. Content transitions apply to Border hosts.
- **Components**. Create a definition with **+ Component** or enter a name and choose **Copy design as component** to start from the active control tree. The original remains independent. Window properties, window callbacks and open/close actions belong to windows. On the consumer, add an empty Border per instance. In Structure pick the Border and definition. Check **Override** beside each unbound TextBox, TextBlock, CheckBox, ToggleButton, Slider or ProgressBar you want to change. Enter text, choose the checked state or enter an in-range value, then **Place or replace component**. Clear an override and apply again to follow the definition. Size, placement and inherited appearance come from each host and its parent layout. Edit the definition once and revisit its consumers. **Detach** frees a host. Remove links before deleting triggers, hosts or override targets.
- **Commands and events**. Select ApplicationCommand, enter a C# name and connect. Reuse the name on other windows or pages. For page navigation, buttons and menu items with the same optional command name and matching settings on one view share a command. Application startup and exit names identify optional methods on the generated ProjectForms partial class. See the [C# example](AvaloniaDeveloperReference.md#application-structure-in-c).
- **Resources**. Choose **Shared resources…** for the Resource Manager. Copying a local entry includes its local dependencies with fresh identities. Use the project copy in each consuming design, then assign it. Structure shows direct consumers. Editing a shared entry validates the participating documents. A broken link blocks publication.

Project structure changes participate in Undo and Redo alongside form and library edits. Adding a project member remains a create operation outside history. A v1 manifest stays v1 while compatible. On first save of settings requiring v2, confirm the backup and upgrade or cancel. Opening leaves the original files untouched. Use the project to reopen connected designs.

### Nested editing and responsive layout

Open **Hierarchy**. Expand a branch or search for a type, name or layer. Click a breadcrumb to select its ancestor. Right-click a row to name a layer or group, select a layer, hide it in Design or lock selection throughout a branch. Use the same menu to show or unlock. These annotations travel with the form and are ignored by Preview and generated controls. Use Inspector **Visibility** for runtime changes. Ctrl-click siblings for multi-selection. **Arrange** changes sibling order. Use **Z index** for explicit stacking precedence.

Drag a row onto a compatible parent or use **Move to parent or slot…**. When both visuals are arranged, moves into a Canvas convert positions to its local coordinates. To pin a Canvas control to the far edge, set **Anchor from right** or **Anchor from bottom**. Setting one edge replaces the opposite edge. For stretching, put the control in a Grid, clear fixed dimensions, choose Stretch and adjust margins. Edit rows and columns as Auto, Fixed or Star, then assign each child's cell and spans. Use Dock side and child order in DockPanel, spacing and orientation in StackPanel and **Definition** to configure SplitView panes. **View → Preview at size and scale…** applies temporary client dimensions and a scale transform. Native DPI and font rasterization still depend on the actual display.

## Files and projects

| File command | Default | Steps, conditions and result |
|---|---|---|
| New form | Ctrl+N | Leave the current design, confirm **Discard** only if intended, then place controls on the fresh standalone Canvas. |
| Open… | Ctrl+O | In **Open a design**, choose a local `.pdform` or `.pdproject`. Resolve unsaved changes. Inspect **Output** before editing older files. |
| Save | Ctrl+S | Choose a path on first save. Later saves update changed content. A project saves its manifest, library and changed forms together. Investigate external-change errors before retrying. |
| Save As… | Ctrl+Shift+S | For a standalone form choose a distinct `.pdform` in **Save form**. With a project this only reports guidance on creating an application. It cannot clone the project. |
| New application project… | — | Choose an unused `.pdproject` name in **Create an application project**. This writes the manifest and initial MainWindow under `Forms`. The first selector label uses the project filename stem. |
| Add project form… | — | With a project open, enter a unique **C# window class name** in **Add a project form**, choose **Apply**, then Save. The suggested name is DetailsWindow. |
| Previous project form / Next project form | — | With at least two forms, cycle backward or forward with wraparound. Apply or cancel an editor draft first. |
| Exit | — | Close Designer. At **Unsaved changes**, **Cancel** keeps the session, **Discard** abandons unsaved work. To keep it, cancel, Save, then exit. |

Designer writes v7. Opening an older file alone should leave it intact. **Save** on an edited standalone legacy form asks for **Save an Avalonia copy of the legacy form**. Use a new file. For edited legacy project members inspect **Upgrade project files** and choose **Upgrade and save** only on the test copy. Check each original alongside its `.legacy-<guid>.bak` backup. An unchanged legacy standalone Save can simply report that nothing changed.

## Design and arrange

1. In **Toolbox**, find **Button** or **TextBox**, press and drag its row to a free area inside the form and release. Repeat elsewhere. For keyboard insertion focus a result row and press **Enter**, or right-click that row and choose **Insert focused Toolbox control**. Insertion tries the center of a single visible selection or a point near the upper left of the form. A compatible placement site is required.
2. Click to select. Ctrl-click elements to add or remove them. Drag across blank root Canvas space for a marquee. Drag an already selected member to move compatible Canvas siblings together. For a single selection drag a visible edge or corner handle. Press **Escape** during an artboard gesture for **Cancel artboard gesture**.
3. Hold Shift during placement/movement or resizing to bypass snapping where supported. Alt-drag a Canvas child toward a compatible parent to request reparenting. Check **Hierarchy** after dropping. In a StackPanel expect ordering, in a GridPanel expect cell placement, and in single-content slots check capacity. A rejected drop is not free positioning. Use the status message.
4. For small moves focus the artboard. **Nudge left**, **Nudge right**, **Nudge up**, **Nudge down** use the corresponding arrows, one unit. Add Shift for the same names ending **by large step** (10 units). Hold to repeat. These require Canvas siblings and no active gesture.

**Toolbox index.** Search by the displayed names. The group labels describe authored controls. For example, **Menu bar** creates application content.

| Group | Rows |
|---|---|
| Input | Button, ToggleButton, CheckBox, RadioButton, TextBox, NumericUpDown, Slider, ScrollBar |
| Display | TextBlock, ProgressBar, ImageView, VectorView, Separator, Grid overlay |
| Layout | Border, Canvas, StackPanel, GridPanel, OverlayPanel, DockPanel, SplitView, ScrollViewer, Grid splitter |
| Collections | ListBox, ComboBox, TabControl, TreeView |
| Editors | GraphEditor, TimelineEditor, Function Picker |
| Application | Menu bar, Menu item, Context menu, Tool bar, Status bar, Window title bar, Property grid, Workspace host |

### Authored menus, toolbars and workspaces

These are Toolbox items under **Application**. Drop them in Design, check containment in **Hierarchy** and inspect their runtime behavior in Preview or a generated application. They have no Designer shortcuts of their own.

* Place **Menu bar** and drop **Menu item** on a compatible menu. Select the item, set **Header**, **Kind**, **Is checked**, **Access key** or **Icon key** as appropriate and enter an **Activated** handler. A nested item needs an available menu parent. **Context menu** requires a compatible owner's attachment slot. It cannot be placed as a free Canvas child. Right-click a Toolbox entry and choose **Insert into…** for a list of compatible slots including attached menus and workspace panes. The selected parent appears first when compatible. The short ID distinguishes unnamed siblings. Right-click a Hierarchy child and choose **Move to parent or slot…** to reparent it. Layout properties that do not apply to the new container are removed. Undo restores the original placement.
* Drop **Tool bar** or **Status bar**, then drop ordinary controls into the strip in order. Adjust **Orientation** and, on Tool bar, **Item spacing**. A **Window title bar** accepts single content. These are authored elements, with legacy chrome limitations.
* Drop **Workspace host**, then add compatible pane children. Select a child to inspect **Tab header**, **Header appearance**, **Closable** and **Dock role** where applicable. Review detailed workspace data in **Edit application declarations…**. Designer pane relocation does not edit these definitions.
* For **Grid splitter** place it in a GridPanel and inspect **Axis** and **Keyboard step**. Avalonia uses adjacent tracks. The preserved **Track index** has no equivalent effect. **Property grid** is an authored control, separate from Designer's Inspector.

In Preview a focused editable **NumericUpDown** accepts Enter to commit and Escape to cancel. Up/Down step, Page Up/Page Down use the large step, and Shift uses a configured fine step when available. Wheel adjustment requires focus and wheel adjustment enabled. These belong to the control, outside the Designer keymap.

### Edit

Right-click the Design artboard or a **Hierarchy** row for **Cut controls**, **Copy controls**, **Paste controls**, **Duplicate**, **Delete controls**, **Rename selected control…**, **Select parent**, in that order. Check the target selection after right-clicking. The artboard menu is suppressed in Preview.

| Command | Default | How to use it |
|---|---|---|
| Undo / Redo | Ctrl+Z / Ctrl+Y or Ctrl+Shift+Z | After a recorded edit, reverse or restore it. In projects follow the last 100 recorded form/library operations across forms. Adding forms, project metadata and saved files are outside that history. |
| Cut controls / Copy controls | Ctrl+X / Ctrl+C | Select transferable children, then put their fragment on the clipboard. Cut deletes after successful copying if the design is still current. |
| Paste controls / Paste in place | Ctrl+V / Ctrl+Shift+V | Select a compatible destination and paste a Designer fragment. Normal Canvas paste offsets both axes by 16. In-place omits the offset. Check status for dropped layout properties or handlers and verify resource links after transfer. |
| Duplicate | Ctrl+D | Select children with room in the destination slot. Inspect the copies, offset by 16 on Canvas. |
| Delete controls | Delete | Select removable controls and focus Artboard or Hierarchy. Verify the selection before deletion. |
| Rename selected control… | F2 | Select one element or window, focus Artboard or Hierarchy, edit **Name** in **Rename selection**, then **Apply**. Use a valid unique C# identifier. |
| Select sibling controls | Ctrl+A | In Artboard or Hierarchy select a child first to select its slot peers. Otherwise selects root children or the empty root. |
| Select parent / Clear selection | — | Select an element and step up one level, or clear the current selection. |

### Arrange

All entries have no default shortcut. Use Design mode.

* Ctrl-click at least two siblings on the same Canvas, selecting the reference last. Choose **Align left**, **Align horizontal centers**, **Align right**, **Align top**, **Align vertical centers** or **Align bottom** to match the named edge or center to the reference.
* Select at least three Canvas siblings. **Distribute horizontally** or **Distribute vertically** keeps the outer items and evens the intervening gaps. Overlap is possible.
* Select one resizable control. **Increase width**, **Decrease width**, **Increase height** or **Decrease height** requests one unit on the corresponding axis. The matching right or bottom handle and a valid resulting size are required.
* Select one child and choose **Bring to front** or **Send to back** to move to the last or first position in its parent's slot. In ordered layouts this can change layout order.

## Preferences

Open **Preferences > All preferences…**. Search by topic, for example **frames**, **splitter** or **color**. Select a category to edit it. Apply changes before switching pages. Leaving a preview page discards unapplied changes. Shortcut edits take effect immediately.

* **General** controls Welcome at startup. **Restore default panel layout** immediately returns panels to their usual edges and opens Output. Use a tab context menu to move an individual pane.
* **Appearance** opens a live Studio palette. You can also open it directly from **Preferences > Appearance…**. See [Studio colors](#studio-colors).
* **Interface** pairs sliders with numeric fields. Each grid page has a preview, a style and snapping column and an axis column. Edit runtime grid appearance separately in the Inspector.

### Studio colors

1. Start with **Dark**, **Light** or **Low Contrast Dark**. The last uses muted slate surfaces, softer text and a subdued blue accent. Choosing a preset replaces all displayed color overrides in the draft. **Restore defaults** starts again with Dark.
2. Select a swatch and adjust red, green, blue and opacity. Watch the live preview, then choose **Use color** to keep it in the draft. Dismiss the picker to undo that adjustment. You can also enter `#RRGGBB` or `#RRGGBBAA` with alpha last.
3. Choose **Reset** beside any color to inherit that preset’s value. The swatch shows the effective color when the field is empty. **Apply** saves a per-user copy of custom colors. **Cancel**, closing the window or leaving the category discards unapplied changes. Existing theme files stay intact.

Set backgrounds separately for the artboard, Graph Editor, Timeline Editor, Vector Editor, Function Library plots, dialogs and Generated C# editor. Primary text, secondary text, control backgrounds and borders are separate. **Axis labels** and **Tick marks** each apply to both Graph and Timeline. The examples show ticks even if you have hidden them in your workspace.

These colors affect Studio. An authored background can cover the artboard. Preview uses the application’s own colors, and changing the code editor background leaves the generated text unchanged. Studio dialogs follow the palette. Windows controls native file pickers and system title bars.

### Grids and precise editing

Open **Preferences > Artboard and Grid…**, **Graph Editor…**, **Timeline Editor…** or **Vector Editor…**. In an open resource use **Grid settings…**. Changes preview immediately. **Apply** saves this workspace. **Cancel** restores the saved choices. **Restore defaults** resets only this draft until you apply it.

* **Show grid** controls visibility. Choose Lines, Dots or Crosses. Enter a color like `#527BA6` or leave it blank for the theme default. **Use shared artboard appearance** follows the artboard pattern, color, opacity, diameter and stroke. Clear it to use your local style again. Spacing, origin, density, axes and snapping remain independent.
* Set the origin, base spacing, major interval and subdivisions separately for X and Y. A base of 10, major every 5 and 2 subdivisions gives major lines every 50 and minor divisions every 5. The renderer thins dense marks at the minimum physical pixel spacing. For plots clear **Automatic interval** on the axis you want to specify manually. Tick labels use significant digits. Units are labels and do not rescale values.
* Toggle **Grid** and **Snap** separately on the toolbar. Choose X and Y snap steps in authored units and an attraction radius in physical pixels. Hold Shift during a drag through release to bypass snapping. Horizontal or vertical drag direction keeps the other coordinate fixed. Choose Free to release the constraint. Enable landmarks to include editable handles, keyframes, region boundaries or zero where applicable. The artboard offers edge and center alignment.
* For a timeline in seconds, try horizontal base spacing 1, major every 1, subdivisions 24 and frames per time unit 24. Turn on snapping. Frame spacing replaces the X snap step and uses the X origin. Enter 0 to return to the independent X step. The visible grid can thin without changing frame spacing.
* Wheel-zoom at the cursor and middle-drag to pan. On graphs and timelines, Ctrl+wheel zooms X, Ctrl+Shift+wheel zooms Y and Shift+wheel pans horizontally. In all three resource editors use **Frame all** (Home) or **Frame selection** (F). Vector framing uses the artwork viewport or the selected shape’s editable handles. Assign commands under **Preferences > Keyboard shortcuts…**.
* Select a point, keyframe, shared boundary or vector marker. Open **Edit coordinates…**, enter decimal-point values, then **Set coordinates**. Vector fields use local shape coordinates. A scalar coefficient has a fixed X and a shared boundary edits only X. The fields show round-trip values independent of tick precision. This edits the resource draft. Use draft Undo or **Apply** to commit the resource.

For acceptance, hide the grid with Snap on, drag with and without Shift and repeat after moving to another DPI. Try a constrained drag, then pan and zoom around a known point. Reopen Designer to check persistence. Verify that changing these preferences alone leaves Preview, the saved form and Generated C# unchanged. Runtime grid properties are authored separately.

### Preferences > Interface… (Ctrl+comma)

In **Designer Preferences**, edit these fields using the current locale's decimal separator without thousands grouping. Select **Apply**, check for **Preferences applied.**, then **Close**. **Restore defaults** fills the controls, so use **Apply** to commit. **Keyboard shortcuts…** switches to the shortcuts page. Closing without applying loses pending changes.

| Exact label | Default | Range or choices and test |
|---|---|---|
| Interface scale | 1 | 0.75–2. Enter 1.25 for 125%. Compare shell size against artboard zoom. |
| Interface font size | 14 | 10–26. Check text and clipping. |
| Toolbar button size | 32 | 22–60. Changes minimum button dimensions. |
| Resize-handle selection radius | 9 | 4–24. Try starting a drag beside a resize marker. |
| Graph, timeline and vector selection radius | 12 | 4–28. Test near a mathematical handle. |
| Panel splitter hit width | 10 | 4–24. Try dragging slightly beside the visible divider. |
| Control density | Standard | Compact, Standard, Comfortable. Compare row height and padding. |

### Preferences > Keyboard shortcuts…

1. In **Designer Preferences — Keyboard shortcuts**, choose **Export…** to keep a JSON backup. In **Search by name, category, command ID or shortcut** enter `edit.undo` or `unassigned`. Select a command and inspect its assigned shortcuts and allowed scope list.
2. Choose a scope, focus **Focus here and press a shortcut** and press a combination. Choose **Assign shortcut** for a free binding. If another command owns it in that scope, inspect the feedback, then choose **Reassign from other command** to transfer it. Use **Remove selected shortcut** on an existing entry to remove only that binding.
3. Changes take effect immediately. **Restore command defaults** requires a customized command and may ask **Restore and remove conflicts**. **Restore all defaults** requires **Restore all**. **Import…** selects a JSON keymap and **Import** replaces the current map. **Close** returns to work. Menus show a preferred gesture, tooltips can show multiple bindings.
4. Check persistence after restart. The shell uses `%LOCALAPPDATA%\ProjectPD\Designer\avalonia-settings.json` and `avalonia-keymap.json`. Read-only settings or validation errors can prevent persistence.

**Names in the shortcut list.** The Interface buttons appear as **Apply interface preferences**, **Restore interface defaults** and **Open shortcut preferences**. The keyboard dialog uses **Assign captured shortcut**, **Reassign conflicting shortcut**, **Remove selected shortcut**, **Restore command defaults**, **Restore all shortcut defaults**, **Import keymap…** and **Export keymap…**. Assignments for these actions require the corresponding open dialog. The pane move entries have menu callbacks only. Use the tab context menu even if you assign a key.

**Routing.** Global Designer shortcuts normally follow the focused scope. Text editing and Preview have their own routing without the usual Global fallback. F5 has a separate Preview binding. If a key fails, focus the surface or click the menu/button. **Generated source**, **Resource editor**, **Graph editor**, **Timeline editor**, **Vector editor**, **Inspector**, **Toolbox**, **Hierarchy**, **Artboard** and **Dialog** bindings need a matching target. Command categories in the list do not imply top-level menus.

Typing, Ctrl+Alt combinations, navigation, Delete/Backspace, Ctrl+A/C/V/X/Y/Z and related text gestures are reserved in text contexts. Use normal text selection, cut, copy, paste, undo and redo there. **Cut text**, **Copy selected text**, **Paste text**, **Select all text**, **Undo text edit**, **Redo text edit** have no separate Designer defaults. Read-only boxes only allow reading/selection/copying. Tab navigates instead of being captured. Modifier-only, lock and IME processing keys are unavailable. Preview assignments require a command modifier or function key. Most Designer actions suppress held-key repeats except nudging. **Apply or accept active dialog** and **Cancel active dialog** are local command names for standard dialog buttons.

### Other Preferences menu entries

* **Light / dark** switches the shell's base setting and clears the custom theme selection. Inspect Designer independently of the authored application.
* **Open Designer theme…** → **Open a PDV Studio theme** → choose a valid `.pdtheme`. Check status and restart to check the remembered path.
* **Edit Designer theme…** → **Designer theme** → edit the text definition → **Apply** → **Save a new copy of the Designer theme**. Use a new name. Canceling the save can leave the applied appearance in memory. The shell reads selected values including Window, Panel, Text, MutedText, Divider, Accent, Heading family, Workspace, Artboard and selection/guide paints. This is a definition editor with limited mappings.

## Inspector

Open **View > Workspace > Show Inspector** in Design. Select exactly one item. Zero or multiple selections show “Select one control to inspect its properties.” Available rows depend on the selected type and parent slot. Search by caption, ID or category. Collapse Identity, Layout, Behavior, Appearance, Typography, Resources, Accessibility or Events as needed. Auto indicates an implicit dimension. Inherited / theme indicates that the control has no local text format or foreground setting. Unset means no value is defined here. Assigned and Explicit null identify local values.

1. Select the window in **Hierarchy** for **Window name**, **Client size**, window properties, **Events** and **Edit application declarations…**. Select a child for **Name**, applicable placement and property rows. Hover labels for notes. Read-only rows cannot be edited.
2. Click a checkbox or its label (try **Is enabled**) or choose an enum value to commit immediately. For text, integers, doubles or hex colors, replace the field and press Enter or move focus. Escape restores the last accepted text while editing. For doubles use a decimal point or exponent, finite values only, no grouping. Blank is allowed for nullable numeric fields. Invalid drafts can remain visible. Read status and reselect to check the committed value.
3. Click the value for **Margin**, **Padding**, **Client size**, GridPanel **Rows** or **Columns**, **Text format**, **Grid appearance** or a brush. Tracks accept Auto, Fixed or Star with bounds. Use the swatch for channel sliders and the gradient editor for stops. Embedded typefaces retain their face and variation settings. Choose **Apply**. Right-click a complex property button for **Advanced · Edit JSON…**. Values without dedicated editors still open a definition via **Set…** or **Edit…**. Correct errors before closing. **Reset** (**Reset focused property**) clears a writable local value where offered, except **Client size**. Clearing differs from explicitly setting a default or null.
4. For a compatible resource find the property name followed by **key**, for example **Source key** on **VectorView**. Choose the resource name, or enter a key if the row is a text box. **Use local value** takes the resolved value into the property when linked. Check **Generated C#**. A key dropdown only appears with compatible choices.
5. For a Button scroll to **Events > Activated**, enter `OnSubmit` and press Enter. Hover **Activated** for the signature (`void Handler(object? sender, RoutedEventArgs e)`). Inspect the generated Click connection. Clear and commit to remove it. A tooltip saying “Preserved legacy declaration.” indicates no mapped event. Handwritten behavior belongs in the application's partial class.

### Control transitions

On a control with supported animatable Avalonia member properties, click **Control transitions…** below the rows. In **Control transitions** select a property from the dropdown (eligible double, thickness, corner radius or brush members), then enter **Duration in milliseconds**. A new choice starts at 200 ms.

* To create one, choose **Choose or disconnect function…**, pick a normalized function and confirm **Use local definition** or **Assign resource**. Check **Function ·** or **Linked ·**, then **Apply** in the parent dialog. New entries default to Hover. Duration alone does not create one.
* For an existing transition edit just the duration, switch properties if needed, then **Apply**. Each entry needs a positive whole number of 0.0001 ms ticks in TimeSpan range. **Remove transition** removes the selected existing entry from the draft. **Cancel** abandons the dialog. Detailed trigger editing has no dedicated selector here.

## Resources

### Resources menu and right-hand Resources pane

| Menu command | Procedure |
|---|---|
| Resource Manager… | Open the searchable **Resource Manager** dialog described below. |
| Function Library… | Open **Function Library** in preset creation mode. |
| New resource | First use **Show Resources**, choose a kind in the top dropdown, then use this command or **New**. The current dropdown value determines what gets created. |
| Import resource… | Choose **Import…** in the pane or use this menu. In **Import resource** choose PNG, JPG/JPEG, SVG, TTF, OTF or TTC. Check the new filename-based entry. Raster and SVG source bytes have a 16 MiB limit. Fonts and SVG must be supported by the importer. |
| Import resource library… | In **Import resource library** choose a resource `.pdform`. Definitions, legacy entries and applicable notices go into the active form. An existing identity/name or conflicting license can reject the batch. |
| Export resource library… | In **Export resource library** choose a fresh `.pdform` path. Exports the active form's resources including resolved project participation, with an empty ResourceLibrary window and cleared form features. This does not export the whole project. |
| Show Resources | Reveal the pane. Clear **Search resources** and choose **All resources** to recover hidden entries. |

The **New** dropdown uses **Color**, **Brush**, **Typography**, **VectorArtwork**, **Icon**, **Appearance**, **Style**, **Theme**, **Graph**, **Timeline**, **GridAppearance**, **Function**. The list spells out **Vector artwork**, **Grid appearance** and imported **Image**. Except for Function, New installs a default entry before opening its editor. Canceling the editor can leave that entry in place. Use document Undo to undo creation.

The pane and manager share **All resources**, **Paint**, **Typography**, **Artwork**, **Styling**, **Plots**, **Functions**, **Unused**, **Used by selection** and **Legacy keys**. Select a control before filtering by use. Rows show kind, name and use count where available. Treat counts as a search aid, especially with multiple forms.

**Local row menu.** Click the row to edit, or open its **⋯** button to access the following actions.

| Action | Steps and restrictions |
|---|---|
| Edit focused resource… | Open the type-specific editor. For Color use the swatch or enter **RGBA** and **Apply**. Use `#RRGGBB` or `#RRGGBBAA`. Other types without a specialized editor open a resource-named JSON value envelope. Preserve its type and references. |
| Rename… | In **Rename resource**, change **Name** to a unique name and **Apply**. |
| Asset license… | For an imported image, font or SVG with original data, enter the notice in **Asset redistribution notice**, choose **Apply**, then **Allow redistribution** only if licensed. Cancel otherwise. |
| Duplicate resource | Create a new identity and unique name. Inspect the new row before editing. Existing consumers retain the old identity. |
| Delete resource | In **Remove resource** choose **Remove**. Resolve dependent uses first if validation rejects removal. |

A **Legacy ·** key opens its JSON value directly in the pane. **Shared project resources** rows there are informational. Use the manager for project actions. Creating an asset does not place a control. Add an **ImageView** or **VectorView**, then choose **Source key**.

### Resource Manager

1. Choose **Resources > Resource Manager…**. Type in **Search names, types and categories**, choose a filter and select a row. Review its description and the preview for functions.
2. **Edit** (**Edit selected resource**) or double-clicking the row opens the selected definition. Local functions return to the list. Other local resources close the manager and open their editor. Legacy keys require the pane. **New function…** opens preset creation. **Import asset…**, **Import library…** and **Export library…** close the manager and invoke the corresponding Resources menu workflows. Use the window close button when done. There is no general Apply step for this list.
3. With a project open, select a local resource such as a **Function** and choose **Copy to project library**. This creates an independent identity with ** (project)** appended and can create the first project library. A duplicate project name is rejected. Find the **Project ·** row, select it and click **Use project resource** (**Use project resource in this form**). This adds the shared ID once to the current form. Close the manager. Assign that project entry separately to a consumer.
4. Switch forms and repeat **Use project resource** and assignment for each. To change the shared function, select its **Project ·** row → **Edit** → change parameters → **Apply parameters** → **Apply to project library**. Check every consumer and Save. Validation covers the project, so a change invalid for another form can fail. You can also copy other resource kinds, including dependent entries, and edit project values with the applicable editor. Existing local links keep their original identities until reassigned.

### Brush and gradient editor

1. **Resources > Show Resources** → select **Brush** → **New**, or click an existing local brush. The dialog title is the resource name. Choose **Solid**, **Linear gradient** or **Radial gradient**. The swatch previews the draft. Solid uses the first color.
2. For linear enter **Start X and Y** and **End X and Y**, for example 0, 0 and 160, 0 in the four boxes. For radial enter **Center X and Y** and a positive **Radius**. Use absolute coordinates and finite decimal-point numbers.
3. In each gradient row enter offset then RGB/RGBA hex. Try 0 and 1 with different colors. **Add stop** (**Add gradient stop**) appends a white stop at 0.5. Give stops distinct offsets in [0,1]. **Remove** (**Remove gradient stop**) works above two stops. Maximum 256. Stops are sorted by offset. Watch feedback and swatch while changing an endpoint or color.
4. **Apply** commits the valid change. **Cancel** abandons this draft. Assign the brush through a compatible key row and compare Preview and generated output. The conversion bridge supports absolute untransformed pad gradients with increasing stops, straight linear or centered circular radial geometry. Relative, transformed, elliptical, off-center or other unsupported gradients can fall back to the first color. See [M8 findings M2–M3](M8Qualification.md).

## Functions

### Function Library and Function Picker

**Resources > Function Library…** creates a named preset. **Resources > Resource Manager… > New function…** and **Resources pane > Function > New** lead to the same operation. The central picker is also available as **Toolbox > Editors > Function Picker**. The authored control exposes **Function**, **Function category** and **Events > Function changed** in the Inspector. The library's resource and history controls surround the picker in Designer.

1. Filter with **Search functions** and the category dropdown. Choose a thumbnail. Changing kind loads that kind's defaults. **Function category** can further restrict an authored picker.
2. Select **Direction** (In, Out, InOut) when offered. Set **Domain minimum**, **Domain maximum**, applicable **Start value** and **End value**, **Amplitude scale**, **Value offset**, **Reverse argument** and the fields below. Use a decimal point. Press **Apply parameters** before accepting the dialog. Fix validation messages or the last accepted definition can remain in effect.
3. Toggle **Value**, **First derivative**, **Second derivative**, **Third derivative**, **Breakpoints** and **Sided limits**. Use **X−**, **X+**, **Y−**, **Y+** to zoom individual axes. Move over the plot for a sample. Enter an in-domain **Argument** and click **Inspect** for value and successive derivatives including available sides. **Continuity and range** reports interior joins and a conservative enclosure when available. “unavailable” is not a zero.
4. **Toggle favorite** adds/removes the current kind. **Favorites** and **Recently used** recall kinds, not your edited parameters. Recent history holds up to 12 distinct kinds. **Resource presets** loads a stored definition. For a new resource click **Create preset**. Find the kind-based name in Resources and rename if desired.
5. To edit a local preset click its resource row, change it, **Apply parameters**, then **Use local definition** to replace the preset's stored definition. In a consumer's chooser, **Assign resource** (keymap name **Assign function resource**) links the selected **Resource presets** entry by identity. It uses the stored preset even if you have edited the picker fields. **Use local definition** copies the current accepted definition into that consumer and disconnects it. The link button appears only when linking is allowed.

| Filter | Choices and additional controls |
|---|---|
| All | All choices allowed by the picker category. |
| Transitions | Linear, Quadratic, Cubic, Quartic, Quintic, Sine, Cosine, Plateau, Exponential, Circular, Back, Elastic, Bounce, Cubic Smoothstep, Quintic Smootherstep, Smooth Shoulder. Direction is absent for Linear and the last three. Plateau uses **Hold start (0–1)**, **Hold end (0–1)**, **Hold value (0–1)**. Exponential uses **Rate [0, 64]**, Back **Overshoot [0, 64]**, Elastic **Damping [1/64, 64]** and **Period [1/64, 64]**. |
| Envelopes | Rise–Hold–Fall uses **Rise end (0–1)** and **Fall start (0–1)**. |
| Scalar | Constant uses **Value**. Step uses **Jump argument**, **Start value**, **End value**. Cubic Hermite and Quintic Hermite use endpoint values, **Start slope**, **End slope**. Quintic adds **Start second derivative**, **End second derivative**. For Polynomial type whitespace-separated **Coefficients, ascending powers**. |
| Compound | For Piecewise check **Allow discontinuities** if appropriate, **Append piece** or **Remove last piece** (more than one). Expand **Piece 1** etc. For Composition expand **Outer function** or **Inner function** and fill **Composition contacts** one per line following the placeholder **Argument  Outer breakpoint  Left approach  Right approach** and the displayed approach names. Edit the nested picker, **Apply parameters**, then **Apply child**. Nested editing is depth limited. Recheck domain and continuity. |

For the M8 link test use **Back** with the default unit domain and endpoints. Change only overshoot. For a **Function Picker** select it in Design → **Inspector > Function > Function Library…** → **Resource presets** → choose the name → **Assign resource**. In the keymap this chooser is **Choose function…**. Graph and timeline paths follow below. Timeline key segments and control transitions validate normalized functions. Preserve custom callback implementations in handwritten C#.

## Docked editors

### Open a graph or timeline

1. Drag **Toolbox > Editors > GraphEditor** or **TimelineEditor** onto the form. Select it or click the resource badge. At the top of **Inspector**, open **Assign existing**. The same workflow supports **VectorView**. Choose a matching resource or **(No resource)** to detach it. **Create and assign…** (**Create and assign resource…**) installs a local definition, links it and opens the editor.
2. With a local assignment, click **Open editor…**, double-click the control in Design, or use **Open assigned resource editor…** from the command palette with one assigned plot selected. This edit path looks in the local library. Alternatively use **Resources > Show Resources**, select **Graph** or **Timeline**, click **New**, then assign the saved result later. Click a local resource row to reopen.
3. The named editor replaces the center artboard. Scroll if needed. Click the drawing area to focus it after using dropdowns. The toolbar above it and right-click menu act on the draft. Check the status line for rejection.

### Shared draft toolbar and history

| Button | Default while drawing area focused | Steps and behavior |
|---|---|---|
| Undo draft edit / Redo draft edit | Ctrl+Z / Ctrl+Y or Ctrl+Shift+Z | Finish two different drags, undo twice, then redo. Also in each editor's context menu. Up to 100 edits, new edits clear redo. A gesture in progress can be canceled first. |
| Command palette… | See below | Use this button for **Editor command palette…**. Filter commands for this editor and choose **Run**. |
| Edit definition… | — | Opens **Edit resource definition…** as a resource-named JSON dialog. With modifications, **Resource draft > Discard** abandons the draft first. Cancel the prompt to stay. Apply the graphical edit first and reopen if you want to inspect its new definition. |
| Apply | — | **Apply resource draft** publishes valid changes and returns to Design. Now use **Edit > Undo** to reverse the resource change as a document operation. |
| Cancel | — | **Close resource draft** abandons changes and returns to Design. It does not reverse the preceding creation or assignment. |

**Shortcut caveat.** The editor palette has Ctrl+K registered in **Dialog**, but its local binding is on the docked panel inside the main window. Graph, Timeline and Vector focus fall back to Global Designer, where the ordinary palette is blocked during a draft. Use the button or assign a key in the matching editor scope. **Edit resource definition…** likewise has Dialog scope but a docked target. A registered shortcut alone does not make a local action reachable everywhere.

### Graph and timeline tools

For independent resources use the series or channel list to select a target. **Add curve** and **Add channel** start with example geometry, which can overlap existing data. Edit the new coordinates to separate them. **Add keyframe…** accepts a unique time and value for the selected channel. **Remove series** and **Remove channel** affect the selected entry. Use draft Undo before Apply or document Undo afterward.

* **Graph** starts with a cubic curve. Left-drag an editable point and release. A grab slightly off center should retain its offset. To add a function, choose **Add scalar series** above the plot → **Function Library…** → **Resource presets** → choose a preset → **Assign resource** → **Apply**. To change an existing scalar select its series ID first. Recheck the target after undo or adding series. The default parametric curve is separate from the scalar list. Replacing a spline with a library function changes its definition.
* **Timeline** starts with **Channel** and keys start, mid and end. Left-drag the middle key within its neighbors. On existing regions drag the body or an endpoint. In the target dropdown select **Channel · after start** or **Channel · after mid**, then **Function Library…** → choose and assign a normalized preset → **Apply**. The final key has no outgoing segment. Existing named regions appear as *channel · region*. Choose **Use local definition** in the chooser to break just the selected link, then **Apply**.
* **Shared regions** require an existing shared definition. Select *channel · left boundary ID – right boundary ID* to edit the interval function. Drag a movable boundary horizontally, then check adjacent intervals and other channels. Click a legend entry to select the channel or Ctrl-click to toggle visibility. Use **Edit definition…** for shared topology, regions and advanced mathematical definitions. There is no separate partition workspace here.
* Middle-drag to pan and wheel over the plot to zoom. Use the plot menu below for framing. View navigation and channel visibility are inspection aids. Check the saved definition before assuming a viewport or visibility change was authored.

**Right-click the graph or timeline drawing.** In addition to draft Undo/Redo, both offer the following commands except where specified.

| Command | Default | Required target and effect |
|---|---|---|
| Frame all / Frame selection | Home / F | Fit plotted content or select an editable target first and frame it. |
| Zoom plot in / Zoom plot out | — | Change the view by ×1.25 or ×0.8. |
| Cancel plot gesture | Escape | Use during a drag to abandon that gesture. The draft remains open. |
| Delete interpolation point | Delete, graph | Select a Catmull–Rom point. At least two open or three closed points must remain. This cannot remove a default cubic handle. |
| Delete keyframe | Delete, timeline | Select a key in a channel with more than two. Regions must still fit the remaining key domain. |
| Select previous shared channel / Select next shared channel | Ctrl+Left / Ctrl+Right | Cycle through channels in shared-region data. |
| Toggle selected shared channel visibility | Ctrl+Space | Show/hide the selected shared channel. |
| Nudge selection left / Nudge selection right / Nudge selection up / Nudge selection down | Corresponding arrow | Select a movable point, key or region, release the mouse and nudge by a view-dependent step. Shared boundaries use horizontal moves. |
| Nudge selection left by large step / Nudge selection right by large step / Nudge selection up by large step / Nudge selection down by large step | Shift+corresponding arrow | Use ten times the ordinary view step. Both nudge sets repeat and respect geometry constraints. |

### Vector editor

1. Choose **Resources > Show Resources** → **VectorArtwork** or **Icon** → **New**. Alternatively open a local vector row, including supported imported SVG. The selector defaults to **Select**. This editor uses the same draft toolbar above.
2. Choose a tool from the dropdown, or right-click and choose **Vector tool —** followed by the exact name below. No tool has a default key. Press inside the artwork and drag diagonally to another point inside it, then release. Each creation drag adds one shape using the drag extent.
3. Return to **Select** and drag a marker on an editable path. Selection uses the nearest available marker, not a general filled-area hit test. Release before deleting. Check **Undo draft edit**, **Redo draft edit**, then **Apply**. Place **Toolbox > Display > VectorView** and set **Source key** to the artwork.

| Tool names | Effect |
|---|---|
| Select | Select through an eligible marker or move that point independently. |
| Line, Polyline, Polygon | Straight segment, three-point open path or closed five-sided path. |
| Rectangle, RoundedRectangle, Circle, Ellipse | Create a filled primitive within the extent. Circle uses the smaller dimension. |
| CircularArc, EllipticalArc | Create an arc from the bounding extent. |
| Quadratic, Cubic, RationalQuadratic | Create Bézier paths. The rational tool starts with weight 0.75. |
| BSpline, Nurbs, CatmullRom | Start with four points. The first two use clamped cubic splines. Nurbs starts with weights 1, 0.65, 1.4, 1. |

Right-click for **Delete selected vector shape** (Delete, selected shape with no drag active) or **Clear vector selection** (Escape, also releases an active grab), the tool entries and draft Undo/Redo. Only the first 4,096 eligible markers are considered. Hidden, locked, fully transparent and evaluated-only points are excluded. Lines and supported paths expose markers. Rectangles, ellipses and the arc tools lack these editable handles. Use Undo or **Edit definition…** where marker selection is unavailable. Inspect exact weights, knots and transforms through the definition. Use **Tangents** to choose Independent, Aligned or Mirrored for adjacent cubic handles. Weight changes still require the definition editor.

## Code and applications

Use the top **Code** menu. **View > Workspace > Show Generated C#** reveals a read-only view of the active form's first generated `.g.cs` file. Hidden source can refresh on demand. A generation error can appear in place of code. **Output** can contain additional notes. This pane is not the full project.

| Code command | Default | Steps and result |
|---|---|---|
| Readable style / Fully qualified style | — | In Design select one and inspect the refreshed source. A project records the choice in generation settings. |
| Namespace… | — | In **Generated C# namespace** enter a valid **Namespace** and **Apply**. Set this before scaffolding. Update any handwritten namespace references yourself if changed later. |
| Refresh generated C# | — | Recompute the current listing. Open its pane to inspect. |
| Copy all generated C# | — | Refresh and copy the entire displayed listing to the clipboard. For excerpts, select text and Ctrl+C instead. |
| Export generated C#… | — | Regenerate owned files from the current design. Confirm destination as explained below. This does not compile or start anything. |
| Edit application declarations… | — | Also on the window Inspector. In **Application declarations** edit the active form's JSON features such as bindings, commands, shortcuts and transitions. Preserve unrelated IDs and values, **Apply**, inspect diagnostics and generated connections. Application shortcuts are independent of Designer preferences. |
| Create runnable application… | — | Choose an **empty** folder in **Choose an empty folder for the C# application**. Creates a C# project, startup code, generated files and create-new handwritten scaffolding. Keep the reported path. |
| Build Windows x64… | Ctrl+Shift+B | Use the .NET 10 SDK on PATH. If prompted in **Choose the C# project to build**, select a trusted local `.csproj`. Wait for **Build succeeded.** and an executable path. Inspect **Output** for errors. |
| Run last build | Ctrl+F5 | After a successful current build, launch that executable. If project inputs or output changed, build again. Close the separate application when finished. |

### Destination and ownership checks

1. Save the design first. For a standalone form, **Export generated C#…** prompts for a folder unless a build project path is already remembered, in which case it uses that project's directory. Creating a standalone application also writes a design copy. Continue editing the intended design file.
2. Projects export all forms to the manifest's output directory (new default `Generated`). With a remembered build path and no manifest ExistingProjectPath, export uses `Generated` beside the selected C# project. **Create runnable application…** sets the build path. Build can also set it. **Check the target before exporting**, especially after building an unrelated external project. New/open resets the remembered build path and result.
3. In the application folder inspect `Program.cs`, the project file and handwritten partials separately from generated files. Add a harmless comment to a handwritten file in your test copy. Change a design value, Save, **Export generated C#…** and compare. A new handler declared after scaffolding can require a handwritten method. For a new member added after scaffolding, [add its handwritten constructor](AvaloniaDeveloperReference.md#application-structure-in-c). Investigate ownership or external-change conflicts before continuing.
4. Build uses the remembered project, otherwise the manifest's existing project path if present, otherwise the picker. Only build trusted projects. MSBuild can run project-defined code. Designer requests Release win-x64 even from the x86 shell, under `bin/ProjectPD-Designer/<unique ID>`. It expects one matching executable/runtime configuration and the right architecture. For mathematical exports outside the checkout, configure the [SDK feed](SDK.md). Inspect the build log.
5. Run starts the last verified disk output. Unsaved or unexported design changes need not invalidate that output. Repeat **Save → Export generated C#… → Build Windows x64… → Run last build** after edits. There is no combined regenerate/build/run action.

### Implemented capabilities without a direct shell control

* The build service accepts Debug/Release and x86/x64. The menu fixes Release x64. There is no target/configuration picker, build cancellation command or separate change-build-project button.
* Project files can describe startup, ownership, modal relationships and an existing C# project. Generation provides `ProjectForms.g.cs` helpers. Adding a form alone does not show it. Use [Structure](#application-structure) to connect windows or change startup. Member removal and project Save As have no menu commands.
* Detailed application declarations, workspace definitions, advanced typography and grid fields, style and theme definitions, and unsupported graphical resource details use definition editors where available. The active app excludes the old specialized native workspaces. Do not look for native source navigation, a visual binding wizard or separate editor tabs for each of those types.
* Plot models support more geometry, sampling options and partition data than the toolbar exposes. Vector tangent links apply to adjacent cubic segments. Other geometry retains its own editing rules. The shell offers the controls described above. A compatibility note, stored declaration or keymap listing alone does not establish corresponding runtime behavior.

## Acceptance checklist

### Windows prerelease

Use the [installation checklist](WindowsDistribution.md) in an isolated Windows environment. Exercise the App tab on all three panels. Switch by owner, instance and definition, undo a startup change and reopen after saving. Check automatic and manual resource creation, identifier suggestions and error clearing. Import a small library in a different project, then try a duplicate import. Edit a definition and confirm that explicit zero, false and empty text stay distinct from defaults. Run the SDK example separately and compare its measurements with the source samples.

### Studio refinement

- [ ] Compare both palettes, focus and disabled states, icon and label drag targets and wrapping at compact and large scales. Move across monitors. Compare the DPI readout, toolbar size, zoom and authored size.
- [ ] Search for frames, preview and cancel. Set a swatch, apply, restart and check persistence. Move and resize panes, restart and restore the layout.
- [ ] Insert an attached menu, reparent a nested child and undo it. Filter the Inspector, set padding, create a gradient, change grid tracks and verify Preview and C#.
- [ ] Create and reassign graph, timeline and vector resources. Add and remove a series and channel. Reject a duplicate key time. Test cubic tangent linking and compare the applied mathematical definitions after reopening.


Use [M8 qualification, Owner acceptance still required](M8Qualification.md#owner-acceptance-still-required) as the decision record. Q1–Q5 below correspond to its five items. The references to earlier steps and refinements cover [M8 Avalonia verification, Owner desktop acceptance](M8AvaloniaVerification.md#owner-desktop-acceptance). H/M/L identifiers refer to the qualification findings, not new milestones.

For each check record **Pass / Fail / Blocked**, executable architecture, file or fixture, Windows display scales, Designer scale, focus target, action, observed result and any status/Output text. Repeat applicable workflows on both builds. Use **Blocked** for missing hardware, input methods or fixtures. Never count hidden startup, synthetic input or source inspection as a desktop pass.

### Q1 — Windows shell, input and lifetime

- [ ] **Launch and focus.** Start each [qualification executable](#start-and-navigate). Tab and Shift+Tab through the toolbar, pane tabs, **Find controls**, a Toolbox result and Inspector editors. Try **View > Workspace > Focus artboard**. Check visible focus, sensible traversal, one activation per click, and keyboard return from **View > Command palette… > Cancel**.
- [ ] **Editing and Preview** (earlier step 2). **File > New form** → drag **Button** and **TextBox** to separate positions → move and resize both → set **Text** on the TextBox and **Events > Activated** on the Button → **Undo**, **Redo**. Inspect **Generated C#**. Click **Preview** once, type, select, cut, paste and undo in the TextBox. Click **Return to Design** once. Verify the authored values and handler survive. Preview typing must not rewrite the design.
- [ ] **Repeat and scope** (keyboard refinement, M1). On a selected Canvas child hold an arrow, release, then hold Ctrl+D. Expect repeating nudges and a single duplication per key press. Test Delete in **Hierarchy**, inside **Inspector > Text**, inside Preview text and on a selected middle timeline key. Only the intended target should change. Undo in that context. Try Ctrl+A/C/X/V/Z in the Inspector as well.
- [ ] **Studio colors.** Try each preset on your displays. Check text, focus and selection in Preferences, a resource dialog and the Function Library. Adjust one editor background, reset just that row, then apply a different color and reopen Studio. Compare Design, Preview and Generated C#.
- [ ] **Rebinding.** **Preferences > Keyboard shortcuts… > Export…** the original. Find `edit.undo`, select **Global Designer**, capture a free combination such as Ctrl+Alt+U and **Assign shortcut**. Check the Undo tooltip and use the new key on an artboard edit. Capture the same combination for Redo in the same scope and **Reassign from other command**. Verify the owner changed. Export the modified map separately, restore defaults, import that map and retest. Reimport the original afterward.
- [ ] **Modal, owned and close.** Open **Preferences > Interface… > Keyboard shortcuts…**. Verify ownership, blocked parent interaction and focus return through both **Close** buttons. Dirty a design → title-bar close → **Cancel**, verify the edit remains, then Save. In a trusted multi-window fixture also invoke its declared owned and modal actions after **Run last build**. Check parent availability, close cancellation and child lifetime. An empty second form has no automatic launch button.
- [ ] **Snap Layouts.** On a supporting Windows desktop hover over maximize or use Win+Z, select a layout, resize and restore. Repeat with a generated resizable window. Check title-bar behavior, layout and pointer targets after each change.
- [ ] **Generated command routing** (M1). Use a trusted fixture with known application gestures, observable counters, text-focus rules and command enablement. Review **Code > Edit application declarations…** and generated connections, then build and run both source styles. Press, hold, release and press again with the target in scope, outside it, disabled and inside text input. Compare counts to repeat/text permissions. For physical versus logical keys use an already available differing layout and known mapping. Record lock-modifier or unmappable-key diagnostics separately. Designer keymap tests alone cannot cover this.

### Q2 — Display scaling, placement and accessibility

- [ ] **Unequal DPI and hit targets** (interface refinement). Move the same Designer window between real monitors at different Windows scales. In **Preferences > Interface…** try 0.75, 1.25 and 1.5, change **Control density**, font, toolbar size, both selection radii and splitter width, then **Apply**. At each scale start a drag near a Toolbox row edge, select a Hierarchy row edge, click the **Is enabled** label twice, drag a splitter just beside its line and resize slightly off a handle center. Check for missed, shifted or doubled actions. Verify the central design zoom stays independent. Repeat the plot checks in Q3 and restore preferences.
- [ ] **Canvas and layout.** Place three controls. Marquee two, drag together, Ctrl-click the third and use **Arrange > Align top** then **Distribute horizontally**. Compare grid snapping on/off and Shift-drag. Wheel-zoom at a marker, middle-pan, then **Fit**. Drop children into **StackPanel** and **GridPanel**. Inspect ordering and **Grid row** / **Grid column**, then compare Preview. Check targets and selection outlines after crossing monitors.
- [ ] **UI Automation and screen reader.** With available Windows accessibility inspection tools examine **Find controls**, a Toolbox row, **Hierarchy**, **Is enabled**, **Capture shortcut** and dialog buttons. Compare accessible names, roles, state, focus and invocation against the visible controls. With a screen reader navigate by Tab and arrows, toggle the checkbox and close a dialog. Check announcements and return focus. Check an authored **Accessible name** in Preview and the generated window too.
- [ ] **Genuine IME.** With an installed IME compose text in **Inspector > Text**, accept a candidate, start and cancel another composition, then commit the field. Repeat in a Preview TextBox and a generated TextBox. Verify candidate placement, Unicode text, selection, Undo and cancellation. Check that Enter/Escape during composition do not prematurely commit the design or dismiss an unrelated dialog.

### Q3 — Documents, shared resources and mathematical drafts

- [ ] **Numbers** (H3). Set **Canvas left** to `12.345678901234567` and press Enter. Save, focus and leave unchanged, inspect for a spurious dirty mark or Undo, then reopen and compare the stored value. Try `1,234`, `1,5`, `NaN` and `1e999`. Expect rejection without changing the accepted value. Try `1.25e2`, Enter, then type another draft and Escape. Undo the accepted change. Use **Rotation (radians)** to check `-0` and compare persisted representation where possible. A rounded display alone cannot establish bit identity.
- [ ] **Gradients and transitions** (M2–M4). Follow the [brush procedure](#brush-and-gradient-editor). Change a linear endpoint and a middle stop, Apply and assign **Background key** to a Button. Compare swatch, Preview and generated appearance. Repeat with a centered radial brush and Cancel a change. For **Control transitions…** choose **Opacity**, create a normalized transition, Apply, reopen and change only duration to 350. Reopen to confirm, test `0.00001` for rejection, then Cancel and Undo. Check generated code independently of visible animation.
- [ ] **Functions and three consumers** (function refinement). Create a Back or Elastic preset, inspect overshoot and derivatives in [Function Library](#functions). Link that exact preset to **Function Picker**, **GraphEditor > Graph resource > Create and assign… > Add scalar series** and **TimelineEditor > Timeline resource > Create and assign… > Channel · after start** via **Function Library… > Resource presets > Assign resource**. Apply each plot. Change the preset, Save, reopen, inspect all three and Preview. Reopen one consumer, choose **Use local definition**, Apply where applicable and change the original again. Only the two remaining links should follow it.
- [ ] **Plot handles and draft safety** (earlier step 3, H4). In each [docked editor](#docked-editors) drag a point/key slightly off center, release, drag another and watch for jumps at both Windows scales. Use **Undo draft edit** twice and **Redo draft edit** twice, **Apply**, then document **Undo** and **Redo**. Reopen, modify, try switching project forms and closing the window. Confirm the draft stays available. Try **Edit definition… > Cancel** at the discard prompt. Then use draft **Cancel** and reopen to check no draft change survived. Repeat close protection with a vector. OS-initiated shutdown is a separate check only in a safe disposable session with unrelated work saved. Record it as pending if unavailable.
- [ ] **Vector weights.** Create **RationalQuadratic** and **Nurbs** paths, Apply, reopen → **Edit definition…** and record the weights. Cancel the definition dialog, reopen, **Select** and drag a control marker. Apply, save, reopen and compare the definition, including knots and weights. Verify that Undo restores the point and the curve remains mathematical.
- [ ] **Two forms and library history** (H1–H2, M7). **File > New application project…**, **Add project form…**. Follow [Resource Manager](#resource-manager) to copy a function to the project, use and link that project copy to a picker on each form. Edit a different property on each, edit the project function, switch back and forth and compare both artboards, Preview and **Generated C#**. Undo across the library and form edits, watch the selector and surface, then Redo. In a disposable project also reverse links through library creation and redo in order. Check that adding forms was not undone. Save, close and reopen the project. Check both links again.
- [ ] **Library transfer** (H1). From a participating form choose **Resources > Export resource library…** and a fresh filename. Save the project. **File > New form** → **Resources > Import resource library…** → choose the exported file. Assign the imported function to a new picker and inspect Preview. Try the import again and check that the conflict leaves existing entries intact. Save and reopen the receiving form.
- [ ] **Workspace persistence.** Right-click **Output** → **Move pane to right**, select a different bottom tab if available, adjust a splitter, toggle a panel, then exit and restart. Verify the resulting arrangement and active tabs. Recover hidden panes with **View > Workspace**. Restore the original layout.

### Q4 — Compatibility, generation and sustained use

- [ ] **Legacy files** (earlier step 1, M5). Open a copy of `samples/PD.Samples.CurveReview/CurveReview.pdform` (v2). Inspect **Output** for legacy appearance notes. Preview, edit and Save to a separate v7 file. Compare the original bytes. Repeat with available representative v1–v6 files and a copied legacy project. Cancel an upgrade first, then **Upgrade and save** and compare each backup to its pre-edit original. Report unavailable versions separately.
- [ ] **Scaffold and regenerate** (earlier step 4). Use the Button/TextBox form from Q1. Follow [Code and applications](#code-and-applications) in an empty directory. Build and Run, close the app, mark a handwritten partial with a comment and retain a comparison copy outside the project. Edit **Text**, Save, export, compare handwritten files and rebuild/run. Verify the updated text. Repeat with **Fully qualified style** and **Readable style** in separate test folders and exercise a multi-form export. Check that a generated file deliberately changed in a disposable copy is protected against silent replacement.
- [ ] **External GUI build.** Start a fresh standalone **New form** with no remembered build target. Choose **Code > Build Windows x64…**, select a trusted external GUI `.csproj`, inspect **Output**, then **Run last build**. Check the separate window and close it. In a disposable fixture change a tracked source input and verify Run requests a fresh build. Do not export the blank design into that project.
- [ ] **Large designs and idle** (M6). Open the same large form repeatedly. With **Output** selected, time repeated edits to a TextBox **Text** value. Repeat with **Generated C#** visible, checking source freshness, tree selection and input responsiveness. Compare like-for-like runs at the same zoom, scale, architecture and control count. Use Task Manager to observe settled idle CPU and memory after activity stops. Repeat opening files, editors, Preview and closing Designer. Record delays, resource growth, hangs and lingering processes. The [headless timings](M8Qualification.md#headless-performance) exclude native presentation and include edit-only regressions.

### Q5 — Owner review

- [ ] Review [coverage reconciliation](M8Qualification.md#coverage-reconciliation), [compatibility limits](AvaloniaArchitecture.md#compatibility-limits) and **Output** for hidden layout space, window chrome, font variations/tracking, vector appearances, tab headers/closing, unmapped events, binding commit and transition triggers. Record any visual or behavioral differences, missing historical fixtures, excluded test coverage and blocked native checks. Compare the historical references where needed (L1). This is an owner review step with no Designer command. Keep migration acceptance and any legacy cleanup decision separate. Linux and macOS remain deferred.

## Source reference

The [application project](../src/PD.Designer.App/PD.Designer.App.csproj) excludes the native shell. The active paths are [shell composition](../src/PD.Designer.App/DesignerWindow.cs), [command routing](../src/PD.Designer.App/DesignerWindow.Commands.cs), [keymap](../src/PD.Designer.App/AvaloniaDesignerKeymap.cs), [workspace and interface](../src/PD.Designer.App/DesignerWindow.Interaction.cs), [gestures](../src/PD.Designer/DesignerGestures.cs), [Inspector](../src/PD.Designer.App/DesignerWindow.Inspector.cs), [resource commands](../src/PD.Designer.App/DesignerWindow.ResourceCommands.cs), [editors](../src/PD.Designer.App/DesignerWindow.Resources.cs), [brushes](../src/PD.Designer.App/DesignerWindow.Brushes.cs), [library and transitions](../src/PD.Designer.App/DesignerWindow.Functions.cs), [picker](../src/PD.Controls/FunctionPicker.cs), [files](../src/PD.Designer.App/DesignerWindow.Files.cs) and [build service](../src/PD.Designer.App/ApplicationBuild.cs).
