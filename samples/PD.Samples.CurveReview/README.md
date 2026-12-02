# Curve Review

Open `CurveReview.pdform` in ProjectPD Designer. The editable form includes two vector views, a mathematical graph and timeline, a custom Button appearance, reusable colors and a theme, and a managed notes and numerical panel. It builds on the M5 desktop-authored resource fixture. The Curve Review title and the notes and number controls were edited and placed in Designer during M6. Use **Preview** to edit the notes and commit a number without changing the saved form.

To run the complete sample, create an application project in an empty directory from the **Application** menu. Use the namespace `ProjectPD.CurveReview` and either C# generation style. Replace the fresh scaffolded `Program.cs` and `MainWindow.cs` with the two handwritten files beside this README. Keep `MainWindow.g.cs` and the generated asset ownership files under Designer control.

The handwritten startup provides custom chrome, a menu and toolbar, and a runtime PropertyGrid. The demo handler reads the note and evaluation position, updates the graph and timeline markers, and displays status. The **Graph properties** and **Timeline properties** commands choose the live inspector target.

Set `ProjectPDRoot` to the checkout path, configure the same local mathematics package source used for ProjectPD, and build the generated `ProjectPD.Application.csproj` for `win-x64` or `win-x86`. Run the executable with `--smoke` to exercise the generated event and review markers. On Windows 11, `--snap-experiment` opts the custom maximize button into the native pilot. [Designer tutorial](../../docs/M5DesignerTutorial.md) · [Phase A verification](../../docs/M6PhaseA.md#verification-and-limitations)
