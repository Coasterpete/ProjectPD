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
