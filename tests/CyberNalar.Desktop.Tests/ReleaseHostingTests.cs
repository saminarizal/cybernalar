using CyberNalar.Desktop.Hosting;

namespace CyberNalar.Desktop.Tests;

/// <summary>Pencarian engine yang dibundel paket rilis dan laporan crash lokal (docs/release).</summary>
public sealed class ReleaseHostingTests : IDisposable
{
    private static readonly string[] IsolatedModuleArgs = ["-I", "-m", "app.main"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cn-release-" + Guid.NewGuid().ToString("N"));

    public ReleaseHostingTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string PythonRelative => OperatingSystem.IsWindows() ? Path.Combine("python", "python.exe") : Path.Combine("python", "bin", "python3");

    private static void MakeEngine(string engineRoot, bool withManifest = true)
    {
        var python = Path.Combine(engineRoot, PythonRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(python)!);
        File.WriteAllText(python, "");
        if (withManifest)
        {
            File.WriteAllText(Path.Combine(engineRoot, BundledEngine.ManifestFileName), "{}");
        }
    }

    [Fact]
    public void Finds_engine_next_to_the_application()
    {
        MakeEngine(Path.Combine(_root, "engine"));
        var found = BundledEngine.Locate(_root);
        Assert.NotNull(found);
        Assert.Equal(Path.Combine(_root, "engine", PythonRelative), found.Value.Python);
    }

    [Fact]
    public void Finds_engine_in_macos_bundle_resources()
    {
        var macos = Path.Combine(_root, "CyberNalar.app", "Contents", "MacOS");
        Directory.CreateDirectory(macos);
        MakeEngine(Path.Combine(_root, "CyberNalar.app", "Contents", "Resources", "engine"));
        var found = BundledEngine.Locate(macos);
        Assert.NotNull(found);
        Assert.EndsWith(Path.Combine("Resources", "engine"), found.Value.Directory, StringComparison.Ordinal);
    }

    [Fact]
    public void Engine_without_build_manifest_is_not_used()
    {
        MakeEngine(Path.Combine(_root, "engine"), withManifest: false);
        Assert.Null(BundledEngine.Locate(_root));
    }

    [Fact]
    public void Bundled_engine_runs_python_in_isolated_mode() =>
        Assert.Equal(IsolatedModuleArgs, BundledEngine.Arguments.Take(3));

    [Fact]
    public void Crash_report_hides_user_and_data_folders_and_exception_message()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var data = Path.Combine(_root, "data");
        Exception thrown;
        try
        {
            throw new InvalidOperationException($"temuan rahasia di {Path.Combine(data, "workspaces", "klien-a")}");
        }
        catch (InvalidOperationException ex)
        {
            thrown = new AggregateException("luar", ex);
        }
        var text = CrashReporter.Compose(thrown, data, DateTimeOffset.UnixEpoch);
        Assert.Contains("System.AggregateException", text, StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException", text, StringComparison.Ordinal);
        Assert.DoesNotContain("temuan rahasia", text, StringComparison.Ordinal);
        Assert.DoesNotContain("klien-a", text, StringComparison.Ordinal);
        Assert.Equal($"{Path.Combine("<data>", "x")} {Path.Combine("~", "y")}",
            CrashReporter.Redact($"{Path.Combine(data, "x")} {Path.Combine(home, "y")}", data, home));
    }

    [Fact]
    public void Crash_reports_are_written_locally_and_pruned()
    {
        var logs = Path.Combine(_root, "logs");
        for (var i = 0; i < CrashReporter.RetainedReports + 3; i++)
        {
            Assert.NotNull(CrashReporter.Write(new InvalidOperationException(), logs, _root, DateTimeOffset.UnixEpoch.AddSeconds(i)));
        }
        Assert.Equal(CrashReporter.RetainedReports, Directory.GetFiles(Path.Combine(logs, "crash"), "crash-*.txt").Length);
    }
}
