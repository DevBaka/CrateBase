using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Cratebase.App.Desktop.Services;

internal static class AutomaticUpdateChecks
{
    private const string Build = "20261230-100000";
    public static async Task ChildAsync(string package, string current, string report, string mode)
    {
        try
        {
            var prepared = await DesktopUpdateInstaller.PrepareAsync(package, current, null, default);
            await File.WriteAllTextAsync(report, JsonSerializer.Serialize(prepared));
            // This models a final portable-settings write during shutdown, after preparation.
            await File.WriteAllTextAsync(Path.Combine(current, "portable-settings.txt"), "last shutdown settings");
            if (mode == "tamper") await File.AppendAllTextAsync(Path.Combine(prepared.Candidate, DesktopUpdateInstaller.Executable), "tampered");
            await DesktopUpdateInstaller.StartHelperAsync(prepared, default);
            if (mode != "cancel") DesktopUpdateInstaller.CommitShutdown(prepared);
        }
        catch (Exception ex) { await File.WriteAllTextAsync(report + ".error", ex.Message); }
    }

    public static async Task RunAsync()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "Cratebase automatic update ü " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var code = Path.Combine(root, "fixture.cs");
        await File.WriteAllTextAsync(code, """
            using System;
            using System.IO;
            using System.Diagnostics;
            using System.Threading;
            class Fixture {
                static int Main(string[] args) {
                    var folder=AppDomain.CurrentDomain.BaseDirectory;
                    if(args.Length==2&&args[0]=="--server-startup-check") {
                        File.WriteAllText(args[1],"{\"success\":true,\"status\":200}");
                        return File.Exists(Path.Combine(folder,"fail-check"))?1:0;
                    }
                    if(File.Exists(Path.Combine(folder,"fail-start")))return 1;
                    File.WriteAllText(Path.Combine(folder,"restarted.txt"),Process.GetCurrentProcess().Id.ToString());
                    Thread.Sleep(60000);return 0;
                }
            }
            """);
        var fixture = Path.Combine(root, DesktopUpdateInstaller.Executable);
        var compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe");
        var compile = new ProcessStartInfo(compiler) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "/nologo", "/target:winexe", "/out:" + fixture, code }) compile.ArgumentList.Add(arg);
        using (var process = Process.Start(compile)!) { await process.WaitForExitAsync(); if (process.ExitCode != 0) throw new Exception(await process.StandardOutput.ReadToEndAsync() + await process.StandardError.ReadToEndAsync()); }
        foreach (var mode in new[] { "success", "rollback", "cancel", "tamper", "check-failure", "unlisted", "traversal" })
        {
            var scenario = Path.Combine(root, mode); var current = Path.Combine(scenario, "portable app");
            var package = Path.Combine(scenario, "download"); var payload = Path.Combine(package, "payload"); var source = Path.Combine(payload, "desktop");
            Directory.CreateDirectory(current); Directory.CreateDirectory(source);
            File.Copy(fixture, Path.Combine(current, DesktopUpdateInstaller.Executable));
            await File.WriteAllTextAsync(Path.Combine(current, "cratebase-build.json"), "{\"build\":\"20261201-100000\"}");
            await File.WriteAllTextAsync(Path.Combine(current, "portable-settings.txt"), "old settings");
            await File.WriteAllBytesAsync(Path.Combine(current, "library.db"), [1, 3, 5, 7]);
            File.Copy(fixture, Path.Combine(source, DesktopUpdateInstaller.Executable));
            await File.WriteAllTextAsync(Path.Combine(source, "cratebase-build.json"), JsonSerializer.Serialize(new { build = Build }));
            if (mode == "rollback") await File.WriteAllTextAsync(Path.Combine(source, "fail-start"), "1");
            if (mode == "check-failure") await File.WriteAllTextAsync(Path.Combine(source, "fail-check"), "1");
            var files = Directory.GetFiles(source).Select(path => new { path = "desktop/" + Path.GetFileName(path), sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) }).ToList();
            if (mode == "traversal") files.Add(new { path = "desktop/../../outside", sha256 = new string('a', 64) });
            await File.WriteAllTextAsync(Path.Combine(payload, "manifest.json"), JsonSerializer.Serialize(new { build = Build, files }));
            if (mode == "unlisted") await File.WriteAllTextAsync(Path.Combine(source, "unknown.dll"), "unsafe");
            var report = Path.Combine(scenario, "child.json");
            var child = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { typeof(AutomaticUpdateChecks).Assembly.Location, "--automatic-update-child", package, current, report, mode }) child.ArgumentList.Add(arg);
            using (var process = Process.Start(child)!) { using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60)); await process.WaitForExitAsync(timeout.Token); Check(process.ExitCode == 0, mode + ": installer handoff process completes"); }
            if (mode is "tamper" or "check-failure" or "unlisted" or "traversal")
            {
                Check(File.Exists(report + ".error") && GitHubUpdates.ReadBuild(current) == "20261201-100000", mode + ": invalid payload/startup is refused before replacing the running installation");
                continue;
            }
            if(File.Exists(report+".error"))throw new Exception(mode+": "+await File.ReadAllTextAsync(report+".error"));
            var prepared = JsonSerializer.Deserialize<DesktopUpdateInstaller.PreparedUpdate>(await File.ReadAllTextAsync(report))!;
            var status = Path.Combine(prepared.WorkDirectory, "status.json");
            await UntilAsync(() => File.Exists(status) && ReadPhase(status) is "complete" or "failed");
            if (mode == "cancel")
            {
                Check(ReadPhase(status) == "failed" && GitHubUpdates.ReadBuild(current) == "20261201-100000" && !Directory.Exists(prepared.Backup), "Closing/cancelling without explicit handoff never replaces the app");
                continue;
            }
            await UntilAsync(() => File.Exists(Path.Combine(current, "restarted.txt")));
            var restarted = int.Parse(await File.ReadAllTextAsync(Path.Combine(current, "restarted.txt")));
            using (var process = Process.GetProcessById(restarted)) { process.Kill(); await process.WaitForExitAsync(); }
            Check(GitHubUpdates.ReadBuild(current) == (mode == "success" ? Build : "20261201-100000"), mode + ": correct app version is restarted");
            Check(ReadPhase(status) == (mode == "success" ? "complete" : "failed"), mode + ": completion/rollback is recorded");
            Check(File.ReadAllBytes(Path.Combine(current, "library.db")).SequenceEqual(new byte[] { 1, 3, 5, 7 }), mode + ": portable database is untouched");
            Check(await File.ReadAllTextAsync(Path.Combine(current, "portable-settings.txt")) == "last shutdown settings", mode + ": settings saved during shutdown survive");
            if (mode == "success") Check(GitHubUpdates.ReadBuild(prepared.Backup) == "20261201-100000", "Previous installation is retained as a complete backup");
        }
        Console.WriteLine("Automatic update fixtures: " + root);
    }
    private static string? ReadPhase(string path) { using var json = JsonDocument.Parse(File.ReadAllText(path)); return json.RootElement.GetProperty("phase").GetString(); }
    private static async Task UntilAsync(Func<bool> condition) { var end = DateTime.UtcNow.AddSeconds(35); while (!condition()) { if (DateTime.UtcNow >= end) throw new TimeoutException("Automatic update helper"); await Task.Delay(100); } }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); Console.WriteLine("PASS: " + message); }
}
