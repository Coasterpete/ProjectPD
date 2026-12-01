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
            TextFile("Program.cs", Startup(sourceNamespace, windowName)),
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

    private static CSharpOutputFile Embedded(string path, string name)
    {
        using Stream stream = typeof(ProjectExporter).Assembly.GetManifestResourceStream(name) ??
            throw new FileNotFoundException($"Missing scaffold resource '{name}'.");
        using var data = new MemoryStream();
        stream.CopyTo(data);
        return new(path, [.. data.ToArray()]);
    }

    private static string ProjectFile(Guid id) => $$"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>WinExe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <SelfContained>false</SelfContained>
            <ApplicationManifest>app.manifest</ApplicationManifest>
          </PropertyGroup>
          <ItemGroup Condition="'$(ProjectPDRoot)' != ''">
            <ProjectReference Include="$(ProjectPDRoot)/src/PD.Controls/PD.Controls.csproj" />
            <ProjectReference Include="$(ProjectPDRoot)/src/PD.Platform.Windows/PD.Platform.Windows.csproj" />
            <ProjectReference Include="$(ProjectPDRoot)/src/PD.Rendering.Skia/PD.Rendering.Skia.csproj" />
          </ItemGroup>
          <ItemGroup>
            <EmbeddedResource Include="Fonts/*.ttf" LogicalName="ProjectPD.Fonts.%(Filename)%(Extension)" />
            <None Update="ThirdParty/Fonts/Noto-OFL.txt" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
          </ItemGroup>
          <Import Project="_pd/{{id:N}}/assets.props" Condition="Exists('_pd/{{id:N}}/assets.props')" />
          <Target Name="CheckProjectPDRoot" BeforeTargets="PrepareForBuild" Condition="'$(ProjectPDRoot)' == ''">
            <Error Text="Set ProjectPDRoot to the compatible ProjectPD checkout." />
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
}
