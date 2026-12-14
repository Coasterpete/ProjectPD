using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace PD.Designer.App;

internal sealed record BuildResult(int ExitCode, string Output, string? Executable, string? ExecutableHash);

internal static class ApplicationBuild
{
    internal static string ValidateProject(string project)
    {
        string absolute = Path.GetFullPath(project);
        string root = GeneratedPublication.RequireRoot(Path.GetDirectoryName(absolute)!);
        string file = Path.GetFileName(absolute);
        if (!file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(GeneratedPublication.SafePath(root, file)))
        {
            throw new IOException("Choose an existing local .csproj file.");
        }
        return absolute;
    }

    internal static async Task<BuildResult> Build(string project, string config, string arch, CancellationToken cancellation)
    {
        project = ValidateProject(project);
        if (config is not ("Debug" or "Release") || arch is not ("x64" or "x86"))
        {
            throw new ArgumentException("Choose Debug or Release and Windows x64 or x86.");
        }
        string projectFolder = Path.GetDirectoryName(project)!;
        string output = Path.Combine(projectFolder, "bin", "ProjectPD-Designer", Guid.NewGuid().ToString("N"));
        _ = GeneratedPublication.SafePath(projectFolder, $"bin/ProjectPD-Designer/{Path.GetFileName(output)}");
        string? projectRoot = FindProjectRoot(projectFolder);
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = projectFolder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        foreach (string argument in new[] { "build", project, "-c", config, "-r", "win-" + arch,
            "-o", output, "-p:UseAppHost=true", "--nologo", "--verbosity", "minimal" })
        {
            start.ArgumentList.Add(argument);
        }
        if (projectRoot is not null) { start.Environment["ProjectPDRoot"] = projectRoot; }

        cancellation.ThrowIfCancellationRequested();
        using var process = StartSdk(start);
        using var registration = cancellation.Register(() =>
        {
            try { if (!process.HasExited) { process.Kill(entireProcessTree: true); } }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        Task<string> standard = ReadOutput(process.StandardOutput);
        Task<string> errors = ReadOutput(process.StandardError);
        await process.WaitForExitAsync().ConfigureAwait(false);
        string outputText = await standard.ConfigureAwait(false) + await errors.ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            return new(process.ExitCode, outputText + $"\nProject: {project}\n" +
                (projectRoot is null ? "For mathematical controls outside a checkout, configure the ProjectPD SDK feed in NuGet.Config." : $"Discovered ProjectPDRoot: {projectRoot}"), null, null);
        }

        if (!Directory.Exists(output)) { return new(-1, outputText + "\nThe build supplied no isolated output directory.", null, null); }
        var candidates = Directory.EnumerateFiles(output, "*.runtimeconfig.json").Select(file =>
            file[..^".runtimeconfig.json".Length] + ".exe").Where(File.Exists).ToArray();
        if (candidates.Length != 1)
        {
            return new(-1, outputText + "\nExpected one executable with a matching .runtimeconfig.json.", null, null);
        }
        string executable = GeneratedPublication.SafePath(projectFolder,
            Path.GetRelativePath(projectFolder, candidates[0]).Replace('\\', '/'));
        try
        {
            using var binary = new PEReader(File.OpenRead(executable));
            if (binary.PEHeaders.CoffHeader.Machine != (arch == "x64" ? Machine.Amd64 : Machine.I386))
            {
                return new(-1, outputText + "\nThe requested architecture does not match the executable.", null, null);
            }
        }
        catch (BadImageFormatException)
        {
            return new(-1, outputText + "\nThe output is not a Windows executable.", null, null);
        }
        return new(0, outputText, executable, OutputIdentity(executable));
    }

    internal static string ProjectIdentity(string project)
    {
        string path = ValidateProject(project);
        string root = Path.GetDirectoryName(path)!;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        // Cover the project and local authored/generated inputs. Imported files outside this directory
        // remain under the trusted project's own MSBuild configuration.
        Walk(root);
        return Convert.ToHexString(hash.GetHashAndReset());

        void Walk(string directory)
        {
            foreach (string file in Directory.EnumerateFiles(directory).Order(StringComparer.Ordinal))
            {
                string ext = Path.GetExtension(file);
                if (ext is not (".cs" or ".csproj" or ".props" or ".targets" or ".json" or ".manifest" or ".pdform" or ".png" or ".jpeg" or ".font" or ".ttf")) { continue; }
                string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException($"Project input crosses a reparse point: '{relative}'.");
                }
                string fingerprint = FilePublication.Fingerprint(file) ?? throw new IOException($"Project input disappeared: '{relative}'.");
                hash.AppendData(Encoding.UTF8.GetBytes(relative + "\n" + fingerprint + "\n"));
            }
            foreach (string child in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
            {
                string name = Path.GetFileName(child);
                if (name.Equals("bin", StringComparison.OrdinalIgnoreCase) || name.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith('.') || (File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) { continue; }
                Walk(child);
            }
        }
    }

    internal static void Run(string project, BuildResult successful)
    {
        _ = ValidateProject(project);
        if (successful.Executable is not { } executable ||
            successful.ExecutableHash is not { } hash || OutputIdentity(executable) != hash)
        {
            throw new IOException("The successful build output changed. Build again before running.");
        }
        using var process = Process.Start(new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false
        }) ?? throw new IOException("The built application could not be started.");
    }

    private static string OutputIdentity(string executable)
    {
        string directory = GeneratedPublication.RequireRoot(Path.GetDirectoryName(executable)!);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var pending = new Stack<string>();
        pending.Push(directory);
        while (pending.TryPop(out string? folder))
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(folder).Order(StringComparer.Ordinal))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0) { throw new IOException($"Build output contains a reparse point: '{entry}'."); }
                if ((attributes & FileAttributes.Directory) != 0) { pending.Push(entry); continue; }
                string fingerprint = FilePublication.Fingerprint(entry) ?? throw new IOException($"Build output disappeared: '{entry}'.");
                hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(directory, entry) + "\n" + fingerprint + "\n"));
            }
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static Process StartSdk(ProcessStartInfo start)
    {
        try { return Process.Start(start) ?? throw new IOException("The .NET SDK did not start."); }
        catch (System.ComponentModel.Win32Exception error)
        {
            throw new IOException("Could not start dotnet. Install the .NET 10 SDK and make dotnet available on PATH.", error);
        }
    }

    private static string? FindProjectRoot(string projectFolder)
    {
        string? configured = Environment.GetEnvironmentVariable("ProjectPDRoot");
        if (!string.IsNullOrWhiteSpace(configured) && Path.IsPathFullyQualified(configured) && IsCheckout(configured))
        {
            return Path.GetFullPath(configured);
        }
        return FindAbove(projectFolder) ?? FindAbove(AppContext.BaseDirectory);

        static string? FindAbove(string start)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (IsCheckout(directory.FullName)) { return directory.FullName; }
            }
            return null;
        }

        static bool IsCheckout(string directory) => File.Exists(Path.Combine(directory, "ProjectPD.slnx")) &&
            File.Exists(Path.Combine(directory, "src", "PD.Controls", "PD.Controls.csproj")) &&
            File.Exists(Path.Combine(directory, "src", "PD.Platform.Windows", "PD.Platform.Windows.csproj")) &&
            File.Exists(Path.Combine(directory, "src", "PD.Rendering.Skia", "PD.Rendering.Skia.csproj"));
    }

    private static async Task<string> ReadOutput(StreamReader reader)
    {
        const int limit = 160_000;
        var output = new StringBuilder();
        char[] buffer = new char[4096];
        int count;
        bool truncated = false;
        while ((count = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) != 0)
        {
            int remaining = limit - output.Length;
            output.Append(buffer, 0, Math.Min(remaining, count));
            truncated |= count > remaining;
        }
        if (truncated) { output.AppendLine("\nAdditional build output was omitted."); }
        return output.ToString();
    }
}
