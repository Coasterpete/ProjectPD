# PDV Studio developer reference

Windows x64 and x86 Studio · Code-only Avalonia · ProjectPD

## Design and export

A form starts with a Canvas. Drag controls from Toolbox onto the artboard. Use Hierarchy to reach nested controls and Inspector to set the selected object's values. A Button's caption can be its child TextBlock.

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

## Application structure in C#

Choose **Structure** in an application project. Make a page called `NotesPage`, put an empty Border and a Button on the main design, then connect Navigate. Inspect **Generated C#** on each design. The button owns an ICommand. Its delegate asks the host's PageHistory to create a page using `ProjectForms.CreateNotesPage()`. A persistent destination returns the same object when you navigate back. A transient destination runs the factory again. The page waits for navigation before creating controls. Use the Structure workspace to opt into shared DataContext. For isolated state set your page model in the handwritten constructor after InitializeComponent or on Loaded.

For project startup `BeginApp`, exit `EndApp` and an ApplicationCommand called `SaveAll`, create a handwritten `ProjectForms.cs` beside App.cs, substituting the namespace you chose. The partial method declaration and its implementation compile into the same class. The optional callbacks do nothing until implemented.

```csharp
namespace DesignedApplication;

public static partial class ProjectForms
{
    static partial void BeginApp() { /* Initialize shared state. */ }
    static partial void ExecuteSaveAll() { /* Ask the model to save. */ }
    static partial void EndApp() { /* Release application resources. */ }
}
```

Two controls using the same ApplicationCommand reference the same ICommand object. A form's existing command declaration belongs to its own handwritten class. For views, Opened and Closed map to Loaded and Unloaded, which can occur more than once. Window Closing supports cancellation through `WindowClosingEventArgs.Cancel`. Modal factories return a Task. For an explicit shutdown policy connect a Shutdown trigger or call the Avalonia desktop lifetime's Shutdown method from your code.

Creating an application writes one handwritten constructor per member. Regenerating replaces only owned files. After adding a class to an already scaffolded application, supply a matching public partial class with a parameterless constructor calling `InitializeComponent();` and implement any new required handlers or partial properties. A fresh scaffold in an empty folder shows the signatures. Keep handwritten files outside Generated. For a source-based build, compile math consumers with `-p:ProjectPDRoot=C:\DEV1\ProjectPD` when the checkout is outside the application tree. Generated imports select the checkout's NuGet configuration for those dependencies.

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

In this example, statusText is an authored TextBlock and OnSubmit is the Button's Activated handler. Avalonia passes the source object and event arguments. Use the handler signature shown in Inspector or in the scaffold.

A binding gets a value through the window's DataContext. A binding path such as Customer.Name names properties on that object. A command implements ICommand. Use its execute method for reusable actions such as Save, where a button and a shortcut can invoke the same behavior.

Readable and FullyQualified generation produce the same interface. Readable uses short type names where possible. FullyQualified makes each namespace explicit.

## Mathematics and independent builds

Graph and timeline resources store functions, keyframes, shared boundaries, and their domains. Vector artwork stores mathematical definitions including Bézier controls, weights, and knots. Binary64 remains the authoritative representation. The Skia bridge uses the 0.25 physical-pixel conversion budget.

Open a plot resource to drag a control point, keyframe, or shared boundary. Apply commits the result. In a vector resource, the Select tool moves existing handles and the shape tools add geometry. Edit definition gives access to exact parameters.

Run the generated project from a terminal with the .NET 10 SDK.

```powershell
dotnet build .\MyApplication.csproj -c Release -r win-x64
dotnet run --project .\MyApplication.csproj -c Release
```

Projects using standard controls need the Avalonia packages. Mathematical exports outside a checkout use the [packaged runtime SDK](SDK.md). Restore with its NuGet.Config, then build with `--no-restore`. To select source projects instead, provide the checkout explicitly.

```powershell
dotnet build .\CurveReview.csproj -c Release -r win-x64 `
  -p:ProjectPDRoot=C:\DEV1\ProjectPD
```

For a native-era form, open the original and inspect Output for compatibility notes. Save a changed standalone design as a new file. Keep a native-era export against the pd-native-final tag and create a separate Avalonia application for migration.

## Runtime plotting and component exchange

[TelemetryPlot](EngineeringPlots.md) accepts ordered binary64 samples. GraphEditor continues to edit mathematical definitions. [Portable components](ComponentLibraries.md) use per-instance typed setters in the generated view class. The host constructor creates a fresh UserControl, assigns explicit overrides and sets the Border child. Fields retain element IDs even if their display names change. No library loader runs in the application.

## Function Library and plots

Open Resources > Function Library. Search by name or category and compare the miniature curves. Enter the domain and exact parameters, then choose Apply parameters. Start and end values shape a normalized transition. Amplitude and offset transform its output. Reverse argument evaluates the definition from its opposite end. Back and Elastic can overshoot.

- Enable value or derivative traces in the large preview. Use the X and Y controls to zoom the axes independently. Inspect shows the value and available derivatives at an exact argument, including the sided values at a breakpoint.
- Continuity and range reports analytic sided agreement and a conservative enclosure when available. The drawn curves are sampled. Samples and unresolved results cannot establish containment.
- Save a named resource preset to reuse its exact parameters. Favorites and Recently used remember function kinds in your Designer preferences.
- Open a graph or timeline resource in the workspace. Select a scalar series, the outgoing segment after a key, a named timeline region, or a channel region in a shared partition. The partition boundaries remain shared.
- Assign resource keeps a link to the named definition. Use local definition makes an independent copy and disconnects an existing link. Apply publishes the resource draft to the form.

Resource Manager searches by name, type and category, previews functions and opens resources on double-click. Use Import library and Export library to exchange a set of resource definitions in a resource-only form. In a project, copy a local resource to the project library and use it on each design that needs the shared definition.

Use draft Undo and Redo in the docked plot and vector editors to step through individual gestures. Apply saves a single document edit.

## Use a Function Picker in C#

Drag Function Picker from Toolbox. Set Function category and choose the initial Function in the Inspector. Give the picker a name and set the Function changed event to OnProfileChanged. In the handwritten partial class, inspect the selected evaluator and check availability before reading a derivative.

```csharp
using PD.Controls;
using QuantumDynamix.Mathematics;

namespace MyApplication;

public partial class MainWindow
{
    private void OnProfileChanged(object? sender, FunctionSelectionEventArgs e)
    {
        MathFunction function = e.Current.Create();
        double x = function.Minimum;
        MathJet jet = function.Evaluate(x, MathEvaluationSide.Right);
        profileStatus.Text = jet.DerivativeOrder >= 1
            ? $"Value {jet.Value:R}, slope {jet.FirstDerivative:R}"
            : $"Value {jet.Value:R}, slope unavailable";
    }
}
```

In this example, profileStatus is an authored TextBlock. Derivatives use units of the function's argument. Choose Control transitions in the Inspector to animate a supported property. Keyframe and control transitions require a normalized domain and exact inward endpoint values of 0 and 1.

Call MathFunction.Custom from handwritten C# when you supply the analytic evaluator. MathematicalScalarFunction exposes the result to ProjectPD scalar APIs. Declarative polynomial, Hermite, piecewise and composition definitions remain editable in Designer. Application callbacks stay in developer-owned files.
