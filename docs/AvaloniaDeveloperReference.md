# PD Designer developer reference

Windows x64 · Code-only Avalonia · ProjectPD

## Design and export

A form starts with a Canvas. Drag controls from Toolbox onto the artboard. Use Hierarchy to reach nested controls and Properties and events to set the selected object's values. A Button's caption can be its child TextBlock.

- Enter commits a draft. Escape restores the draft. Undo and Redo operate on committed form edits.
- Preview opens an interactive realization. Return to Design restores the editing session.
- Choose Code > Create runnable application and select an empty folder.
- Choose Code > Export generated C# after form changes. Build and Run are explicit actions.
- A project with multiple forms uses a .pdproject file to identify its startup form, generated output, and window relationships.

| File | What belongs there |
| --- | --- |
| .pdform and .pdproject | Authored design, asset references, event names, and project relationships |
| MainWindow.g.cs | Generated control construction, property assignments, placement, and connections |
| MainWindow.cs | Your partial class, constructor, event handlers, and application behavior |
| Program.cs and App.cs | Your entry point, Avalonia initialization, theme, and startup window |
| _pd/ and Generated/ | Generated assets, MSBuild imports, and file ownership records |

Generated files are rebuilt from the design. Add your logic to the handwritten files. Regeneration checks the existing generated file hashes and stops if it finds a conflict.

## Read the generated C#

A partial class lets the compiler combine the generated control declarations and your application code in one class. The constructor creates the window and calls InitializeComponent. Find the authored control name in MainWindow.g.cs to see its type, properties and container.

```csharp
using Avalonia.Interactivity;

namespace MyApplication;

public partial class MainWindow
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void OnSubmit(object? sender, RoutedEventArgs e)
    {
        statusText.Text = "Saved";
    }
}
```

In this example, statusText is an authored TextBlock and OnSubmit is the Button's Activated handler. Avalonia passes the source object and event arguments. Use the handler signature shown in Properties and events or in the scaffold.

A binding gets a value through the window's DataContext. A binding path such as Customer.Name names properties on that object. A command implements ICommand. Use its execute method for reusable actions such as Save, where a button and a shortcut can invoke the same behavior.

Readable and FullyQualified generation produce the same interface. Readable uses short type names where possible. FullyQualified makes each namespace explicit.

## Mathematics and independent builds

Graph and timeline resources store functions, keyframes, shared boundaries, and their domains. Vector artwork stores mathematical definitions including Bézier controls, weights, and knots. Binary64 remains the authoritative representation. The Skia bridge uses the 0.25 physical-pixel conversion budget.

Open a plot resource to drag a control point, keyframe, or shared boundary. Apply commits the result. Edit definition gives access to exact parameters. The vector editor creates shapes through pointer drags and exposes the mathematical definition for exact edits.

Run the generated project from a terminal with the .NET 10 SDK.

```powershell
dotnet build .\MyApplication.csproj -c Release -r win-x64
dotnet run --project .\MyApplication.csproj -c Release
```

Projects using standard controls need the Avalonia packages. Projects using ProjectPD mathematical controls also need the runtime source checkout or an equivalent developer-managed runtime reference. An exported project outside the checkout can be built as follows.

```powershell
dotnet build .\CurveReview.csproj -c Release -r win-x64 `
  -p:ProjectPDRoot=C:\DEV1\ProjectPD
```

For a native-era form, open the original and inspect Output for compatibility notes. Save a changed standalone design as a new file. Keep a native-era export against the pd-native-final tag and create a separate Avalonia application for migration.
