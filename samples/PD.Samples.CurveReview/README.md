# Curve Review

Curve Review combines a Designer-authored Canvas, binary64 graph and timeline resources, two vector views, and handwritten C# behavior.

Open `CurveReview.pdform` in PD Designer to inspect the layout and generated C#. The form retains its original version 2 serialization. The compatibility report lists legacy authored appearances that Avalonia preserves as data.

Run the code-only sample on Windows from the repository root.

```powershell
dotnet run --project samples/PD.Samples.CurveReview -c Release
```

Enter a review position and press **Evaluate position**. The handwritten `OnSubmit` method updates the marker in both plots. `MainWindow.g.cs` contains the controls and event connection. `MainWindow.cs` contains the handwritten constructor and behavior.
