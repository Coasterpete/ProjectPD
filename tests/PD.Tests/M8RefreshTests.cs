using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Designer;
using PD.Designer.App;
using static PD.Tests.AvaloniaDesignerTests;

namespace PD.Tests;

[TestClass]
public sealed class M8RefreshTests
{
    [TestMethod]
    public Task RefreshWorkloads() => Ui(() =>
    {
        string? report = Environment.GetEnvironmentVariable("PD_REFRESH_REPORT");
        if (report is null)
        {
            using var profile = new ScratchFolder();
            var shell = new DesignerWindow(settingsDirectory: profile.Path);
            var session = shell.Session;
            var root = session.Document.Window.Content!;
            var components = new List<string>();
            shell.RefreshSample = (name, _) => components.Add(name);
            Assert.IsTrue(session.TryApply(new DesignEdit.Rename(root.Id, "LayoutRoot"), out var error), error);
            shell.Refresh();
            Assert.Contains("tree", components);
            components.Clear();
            shell.Refresh();
            Assert.DoesNotContain("tree", components);
            Assert.DoesNotContain("inspector", components);
            Assert.IsTrue(session.TryUndo(out _));
            shell.Close();
            return;
        }
        using var process = Process.GetCurrentProcess();
        var settings = Directory.CreateTempSubdirectory();
        try
        {
            foreach (int count in new[] { 10, 100, 1000 })
            {
                var window = new DesignerWindow(settingsDirectory: settings.FullName);
                var document = Form("BenchWindow", Enumerable.Range(0, count).Select(i => Element("pd.text-box", $"box{i}")).ToArray());
                window.Install(document);
                var session = window.Session;
                var id = document.Window.Content!.Children[0].Element.Id;
                session.TrySelect([id]);
                window.Refresh();
                var samples = new Dictionary<string, List<double>>();
                void Record(string name, double value)
                {
                    if (!samples.ContainsKey(name)) { samples[name] = []; }
                    samples[name].Add(value);
                }
                window.RefreshSample = (name, ticks) => Record(name, ticks * 1000d / Stopwatch.Frequency);
                int collections = 0;
                double maxWithoutCollection = 0, maxWithCollection = 0;
                for (int i = -5; i < 30; i++)
                {
                    if (i == 0) { samples.Clear(); }
                    var edit = new DesignEdit.SetProperty(id, "text", new DesignLiteral<string>($"Value{i}"));
                    int gen0 = GC.CollectionCount(0);
                    long bytes = GC.GetAllocatedBytesForCurrentThread();
                    long start = Stopwatch.GetTimestamp();
                    Assert.IsTrue(session.TryApply(edit, out string? error), error);
                    long middle = Stopwatch.GetTimestamp();
                    window.Refresh();
                    long end = Stopwatch.GetTimestamp();
                    if (i >= 0)
                    {
                        double elapsed = Stopwatch.GetElapsedTime(start, middle).TotalMilliseconds;
                        if (GC.CollectionCount(0) != gen0) { collections++; maxWithCollection = Math.Max(maxWithCollection, elapsed); }
                        else { maxWithoutCollection = Math.Max(maxWithoutCollection, elapsed); }
                    }
                    Record("bytes", GC.GetAllocatedBytesForCurrentThread() - bytes);
                    Record("edit", Stopwatch.GetElapsedTime(start, middle).TotalMilliseconds);
                    Record("shell", Stopwatch.GetElapsedTime(middle, end).TotalMilliseconds);
                }
                process.Refresh();
                File.AppendAllText(report, $"{count} private={process.PrivateMemorySize64} managed={GC.GetTotalMemory(false)} handles={process.HandleCount}\n");
                File.AppendAllText(report, $"collectionEdits={collections} maxWith={maxWithCollection:F4} maxWithout={maxWithoutCollection:F4}\n");
                foreach (var (name, values) in samples)
                {
                    values.Sort();
                    File.AppendAllText(report, $"{name} {values[14]:F4} {values[28]:F4}\n");
                }
                while (session.CanUndo) { Assert.IsTrue(session.TryUndo(out _)); }
                window.Close();
            }
            // Sample retained process resources only after queued refreshes have drained.
            for (int cycle = 1; cycle <= 20; cycle++)
            {
                var window = new DesignerWindow(settingsDirectory: settings.FullName);
                var item = Element("pd.text-box", "box");
                window.Install(Form("CycleWindow", item));
                Assert.IsTrue(window.Session.TryApply(new DesignEdit.Rename(item.Id, "changed"), out _));
                window.Refresh();
                Assert.IsTrue(window.Session.TryUndo(out _));
                window.Close();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                if (cycle % 5 != 0) { continue; }
                long live = GC.GetTotalMemory(true);
                process.Refresh();
                File.AppendAllText(report, $"cycle={cycle} private={process.PrivateMemorySize64} live={live} handles={process.HandleCount}\n");
            }
        }
        finally { settings.Delete(true); }
    });
}
