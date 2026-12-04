# Application Review

This fixture contains a welcome window, an application workspace, and an owned settings dialog. Its authored `.pdform` documents drive the generated control trees. The program scaffold supplies the shared model, command implementations, collection projection, and explicit window navigation.

From the repository, build Designer and create the fixture in an empty directory. Select `FullyQualified` or `Readable` for the C# style.

```powershell
dotnet build src/PD.Designer.App/PD.Designer.App.csproj -c Release -a x64
$designer = Resolve-Path src/PD.Designer.App/bin/Release/net10.0/win-x64/PD.Designer.App.exe
Start-Process $designer -ArgumentList '--create-application-fixture', 'artifacts/ApplicationReview', 'Readable', '--reference-light' -Wait -WindowStyle Hidden
dotnet build artifacts/ApplicationReview/Application.csproj -c Release -a x64
dotnet run --project artifacts/ApplicationReview/Application.csproj -c Release -a x64 --no-build
```

Use `--reference-dark` for the dark theme. Both reference options include the shared-region graph and timeline. Use a fresh output directory for each variant. For a legacy fixture or an exported project outside the checkout, use Designer Build or pass `-p:ProjectPDRoot="C:\DEV1\ProjectPD"` on the command line.

Open `Application.pdproject` in Designer to inspect the authored forms and shared palette. Start the application, then invoke Review from the toolbar, Application menu, or Ctrl+R. The title shows the accepted invocation count. Use **Cancel next review** before an activation to exercise cancellation. Remove both curve labels to disable Review, then add a curve to enable it again. Open Settings and step the numerical position to move the bound sliders and graph marker. `--smoke` checks command cancellation and disablement, multi-window model updates, list order after collection edits, and shutdown. [Project tutorial](../../docs/M5DesignerTutorial.md#author-a-multi-window-project)
