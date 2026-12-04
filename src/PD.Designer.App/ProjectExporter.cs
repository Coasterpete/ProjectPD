using System.Text;
using PD.Designer;
using PD.Serialization;
using PD.Serialization.CSharp;
using static PD.Serialization.CSharp.CSharpFormGenerator;

namespace PD.Designer.App;

internal sealed class ProjectExporter(DesignControlRegistry registry, DocumentFiles documents)
{
    private readonly CSharpFormGenerator _generator = new(registry);

    internal CSharpFormOutput Generate(DesignDocument document, string nameSpace, string? stem = null,
        CSharpFormSourceStyle style = CSharpFormSourceStyle.FullyQualified) =>
        _generator.Generate(document, new(nameSpace, stem) { SourceStyle = style });

    internal CSharpFormOutput Inspect(DesignDocument document, string nameSpace, CSharpFormSourceStyle style,
        DesignDocument? library, bool hosted) => _generator.GenerateForm(document,
            new(nameSpace, hosted ? $"Form_{document.Id:N}" : null) { SourceStyle = style }, library, hosted);

    internal void ExportForm(string directory, DesignDocument document, string nameSpace,
        CSharpFormSourceStyle style = CSharpFormSourceStyle.FullyQualified)
    {
        string stem = GeneratedPublication.InstalledStem(directory, document.Id) ?? DefaultFileStem(document);
        var output = Generate(document, nameSpace, stem, style);
        GeneratedPublication.Publish(directory, document.Id, stem, output.Files);
    }

    internal (string Project, string Design, string Fingerprint) CreateProject(
        string directory, DesignDocument document, string nameSpace, bool createCodeBehind,
        CSharpFormSourceStyle style = CSharpFormSourceStyle.FullyQualified)
    {
        directory = GeneratedPublication.RequireRoot(directory);
        if (Directory.EnumerateFileSystemEntries(directory).Any())
        {
            throw new IOException("Creating an application requires an empty folder. Use Export form for an existing project.");
        }

        string stem = DefaultFileStem(document);
        var output = Generate(document, nameSpace, stem, style);
        string projectPath = GeneratedPublication.SafePath(directory, "ProjectPD.Application.csproj");
        string designPath = GeneratedPublication.SafePath(directory, stem + DesignDocumentCodec.FileExtension);
        string sourceNamespace = string.Join('.', nameSpace.Split('.').Select(Identifier));
        string windowName = Identifier(document.Window.Name);
        var scaffold = new List<CSharpOutputFile>
        {
            TextFile("ProjectPD.Application.csproj", ProjectFile(document.Id)),
            TextFile("Program.cs", FormatRules.RequiresVersion3(document)
                ? ApplicationStartup(sourceNamespace, windowName) : Startup(sourceNamespace, windowName)),
            TextFile("global.json", """{"sdk":{"version":"10.0.100","rollForward":"latestFeature"}}"""),
            Embedded("FormAppearance.cs", "ProjectPD.Scaffold.FormAppearance.cs"),
            Embedded("app.manifest", "ProjectPD.Scaffold.app.manifest"),
            Embedded("Fonts/NotoSans-Regular.ttf", "ProjectPD.Fonts.NotoSans-Regular.ttf"),
            Embedded("Fonts/NotoSans-Bold.ttf", "ProjectPD.Fonts.NotoSans-Bold.ttf"),
            Embedded("ThirdParty/Fonts/Noto-OFL.txt", "ProjectPD.Scaffold.Noto-OFL.txt")
        };
        if (createCodeBehind)
        {
            scaffold.Add(TextFile(stem + ".cs", CodeBehind(document, sourceNamespace, windowName)));
        }

        GeneratedPublication.Publish(directory, document.Id, stem, output.Files);
        foreach (var file in scaffold)
        {
            string destination = GeneratedPublication.SafePath(directory, file.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            FilePublication.WriteNew(GeneratedPublication.SafePath(directory, file.RelativePath), file.Bytes.AsSpan());
        }
        return (projectPath, designPath, documents.Save(designPath, document, expected: null));
    }

    private string CodeBehind(DesignDocument document, string nameSpace, string windowName)
    {
        var methods = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        Read(document.Window.EventHandlers, registry.WindowEvents);
        if (document.Window.Content is { } root) { Visit(root); }
        var output = new StringBuilder()
            .Append("namespace ").Append(nameSpace).AppendLine(";").AppendLine()
            .Append("internal partial class ").AppendLine(windowName).AppendLine("{");
        foreach (var method in methods)
        {
            foreach (string args in method.Value)
            {
                output.Append("    private void ").Append(Identifier(method.Key))
                    .Append("(object? sender, ").Append(args).AppendLine(" e)")
                    .AppendLine("    {").AppendLine("    }").AppendLine();
            }
        }
        return output.AppendLine("}").ToString();

        void Visit(DesignElement element)
        {
            Read(element.EventHandlers, registry.Get(element.TypeId).Events);
            foreach (var child in element.Children) { Visit(child.Element); }
        }

        void Read(IReadOnlyDictionary<string, string> entries, IEnumerable<DesignEventDescriptor> descriptors)
        {
            foreach (var entry in entries)
            {
                var args = descriptors.First(eventInfo => eventInfo.Id == entry.Key).HandlerEventArgsType;
                if (args is null) { continue; }
                if (!methods.TryGetValue(entry.Value, out var signatures))
                {
                    signatures = new(StringComparer.Ordinal);
                    methods.Add(entry.Value, signatures);
                }
                signatures.Add(ValueCodec.TypeName(args));
            }
        }
    }

    internal static CSharpOutputFile Embedded(string path, string name)
    {
        using Stream stream = typeof(ProjectExporter).Assembly.GetManifestResourceStream(name) ??
            throw new FileNotFoundException($"Missing scaffold resource '{name}'.");
        using var data = new MemoryStream();
        stream.CopyTo(data);
        return new(path, [.. data.ToArray()]);
    }

    internal static string ProjectFile(Guid? id) => $$"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>{{(id.HasValue ? "WinExe" : "Exe")}}</OutputType>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <SelfContained>false</SelfContained>
            <ApplicationManifest Condition="Exists('app.manifest')">app.manifest</ApplicationManifest>
            <ProjectPDRoot Condition="'$(ProjectPDRoot)' == ''">$([MSBuild]::GetDirectoryNameOfFileAbove('$(MSBuildProjectDirectory)', 'ProjectPD.slnx'))</ProjectPDRoot>
            <_ProjectPDReferencesAvailable Condition="'$(ProjectPDRoot)' != '' and Exists('$(ProjectPDRoot)/src/PD.Controls/PD.Controls.csproj') and Exists('$(ProjectPDRoot)/src/PD.Platform.Windows/PD.Platform.Windows.csproj') and Exists('$(ProjectPDRoot)/src/PD.Rendering.Skia/PD.Rendering.Skia.csproj')">true</_ProjectPDReferencesAvailable>
          </PropertyGroup>
          <ItemGroup Condition="'$(_ProjectPDReferencesAvailable)' == 'true'">
            <ProjectReference Include="$(ProjectPDRoot)/src/PD.Controls/PD.Controls.csproj" />
            <ProjectReference Include="$(ProjectPDRoot)/src/PD.Platform.Windows/PD.Platform.Windows.csproj" />
            <ProjectReference Include="$(ProjectPDRoot)/src/PD.Rendering.Skia/PD.Rendering.Skia.csproj" />
          </ItemGroup>
          <ItemGroup>
            <EmbeddedResource Include="Fonts/*.ttf" LogicalName="ProjectPD.Fonts.%(Filename)%(Extension)" />
            <None Update="ThirdParty/Fonts/Noto-OFL.txt" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
          </ItemGroup>
          {{(id.HasValue ? $"<Import Project=\"_pd/{id:N}/assets.props\" Condition=\"Exists('_pd/{id:N}/assets.props')\" />" : "<Import Project=\"Generated/ProjectAssets.props\" />")}}
          <Target Name="CheckProjectPDRoot" BeforeTargets="PrepareForBuild" Condition="'$(_ProjectPDReferencesAvailable)' != 'true'">
            <Error Code="PD1001" Text="ProjectPD source projects were not found. ProjectPDRoot='$(ProjectPDRoot)'. Use PD Designer Build or pass -p:ProjectPDRoot=&quot;C:\path\to\ProjectPD&quot; to dotnet build." />
          </Target>
        </Project>
        """;

    private static string Startup(string nameSpace, string windowName) => $$"""
        using PD.Controls;
        using PD.Core;
        using PD.Input;
        using PD.Platform;
        using PD.Platform.Windows;
        using PD.Rendering.Skia;
        using PD.Themes;
        using ProjectPD.ApplicationSupport;

        internal static class Program
        {
            [STAThread]
            private static void Main()
            {
                using IPlatformBackend backend = WindowsPlatform.CreateBackend();
                backend.Initialize();
                var dispatcher = backend.Dispatcher;
                var form = new global::{{nameSpace}}.{{windowName}}();
                using IPlatformWindow window = backend.CreateWindow(form.CreateWindowOptions());

                var assets = SkiaAssetServices.Create();
                var appearance = new FormAppearance(assets);
                var root = new ControlRoot { TextServices = appearance.Text, Clipboard = WindowsPlatform.GetClipboard(window) };
                Styling.SetTheme(root, appearance.Theme);
                form.InitializeComponent(root, assets);
                form.ConnectWindowEvents(window);

                using var tree = new VisualTree(dispatcher) { Root = root };
                using var input = new InputManager(tree);
                using var presentation = WindowsRetainedRendering.Attach(window, tree,
                    SkiaRendering.CreateCpuRenderer(), FormAppearance.Background, input);
                window.Closed += (_, _) => dispatcher.RequestStop();
                window.IsVisible = true;
                dispatcher.Run();
            }
        }
        """;

    private static string ApplicationStartup(string nameSpace, string windowName) => $$"""
        using PD.Controls;
        using PD.Platform.Windows;
        using PD.Rendering.Skia;
        using ProjectPD.ApplicationSupport;

        internal static class Program
        {
            [STAThread]
            private static void Main()
            {
                var assets = SkiaAssetServices.Create();
                var appearance = new FormAppearance(assets);
                using var host = new ApplicationHost(WindowsPlatform.CreateBackend(), SkiaRendering.CreateCpuRenderer(),
                    assets, (window, tree, input, renderer, clear) =>
                        WindowsRetainedRendering.Attach(window, tree, renderer, clear, input),
                    new(appearance.Text, FormAppearance.Background)
                    { Theme = appearance.Theme, GetClipboard = WindowsPlatform.GetClipboard,
                      MotionEnabled = WindowsPlatform.ClientAnimationsEnabled });
                var connections = new FormConnections();
                // Register the form's application model sources, converters and commands here.
                var form = new global::{{nameSpace}}.{{windowName}}();
                var main = host.CreateWindow(form.CreateWindowOptions(assets), window =>
                {
                    form.InitializeComponent(window.Root, assets);
                    form.ConnectWindowEvents(window.Window);
                    form.ConnectApplication(host, window, connections);
                });
                host.MainWindow = main;
                main.Show();
                host.Run();
            }
        }
        """;
}
