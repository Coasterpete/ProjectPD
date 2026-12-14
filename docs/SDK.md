# ProjectPD runtime SDK

ProjectPD 0.10.0-preview.1 targets .NET 10. PDV Studio 0.10.0-alpha.1 is a separate product.
Unzip the SDK. Run these commands from its root with a .NET 10 SDK and NuGet.org access.

    dotnet restore examples/Telemetry/Telemetry.csproj --configfile NuGet.Config
    dotnet run --project examples/Telemetry --no-restore

Place generated mathematical applications beneath the SDK directory or pass the absolute path to its NuGet.Config with dotnet restore --configfile followed by dotnet build --no-restore. For Studio Build outside the SDK, copy the feed directory and NuGet.Config beside the application in a new directory. Preserve existing developer configuration and merge source mappings manually. The local source supplies ProjectPD.* and the unchanged QuantumDynamix.Mathematics 0.1.1-functions.1. NuGet.org supplies the other packages. Use an empty NUGET_PACKAGES directory if a conflicting archive has been cached.

Reference ProjectPD.Controls at [0.10.0-preview.1] for mathematical controls. Its dependencies bring in ProjectPD.Geometry, ProjectPD.Rendering and ProjectPD.Rendering.Skia. ProjectPD.Themes is optional. Namespaces and assembly names still start with PD. The lib directory includes managed runtime assemblies and XML comments, with incomplete API comment coverage. Prefer NuGet to resolve native assets and dependency versions. No Designer, serialization library, AXAML or Studio installation is required.

Studio detects source checkouts above generated projects or via ProjectPDRoot. Outside a checkout the generated props select the runtime package automatically. Standard Avalonia exports use neither. Regenerate older props through Studio to adopt this behavior. Publish explicitly with dotnet publish -c Release -r win-x64 --self-contained true or substitute win-x86. Carry applicable third-party notices into your distribution and check licenses for your own assets. Verify SHA256SUMS before use.
