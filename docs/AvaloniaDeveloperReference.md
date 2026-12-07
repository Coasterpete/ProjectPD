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

Open a plot resource to drag a control point, keyframe, or shared boundary. Apply commits the result. In a vector resource, the Select tool moves existing handles and the shape tools add geometry. Edit definition gives access to exact parameters.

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

## Function Library and plots

Open Resources > Function Library. Search by name or category and compare the miniature curves. Enter the domain and exact parameters, then choose Apply parameters. Start and end values shape a normalized transition. Amplitude and offset transform its output. Reverse argument evaluates the definition from its opposite end. Back and Elastic can overshoot.

- Enable value or derivative traces in the large preview. Use the X and Y controls to zoom the axes independently. Inspect shows the value and available derivatives at an exact argument, including the sided values at a breakpoint.
- Continuity and range reports analytic sided agreement and a conservative enclosure when available. The drawn curves are sampled. Samples and unresolved results cannot establish containment.
- Save a named resource preset to reuse its exact parameters. Favorites and Recently used remember function kinds in your Designer preferences.
- Open a graph or timeline resource in the workspace. Select a scalar series, the outgoing segment after a key, a named timeline region, or a channel region in a shared partition. The partition boundaries remain shared.
- Assign resource keeps a link to the named definition. Use local definition makes an independent copy and disconnects an existing link. Apply publishes the resource draft to the form.

Resource Manager searches by name, type and category, previews functions and opens resources on double-click. Use Import library and Export library to exchange a set of resource definitions in a resource-only form. In a project, copy a local function to the project library and use it on each form that needs a shared preset.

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
