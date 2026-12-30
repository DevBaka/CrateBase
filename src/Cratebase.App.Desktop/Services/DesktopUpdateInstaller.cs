using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Cratebase.App.Desktop.Services;

/// <summary>Prepares a replacement without touching the running version. The detached helper
/// waits for normal shutdown, swaps sibling directories and restores the old app on failure.</summary>
public static class DesktopUpdateInstaller
{
    public const string Executable = "Cratebase.App.Desktop.exe";
    public sealed record PayloadFile(string Path, string Sha256);
    public sealed record PreparedUpdate(string Current, string Candidate, string Backup, string WorkDirectory, string Build, PayloadFile[] Files);

    public static async Task<PreparedUpdate> PrepareAsync(string package, string currentDirectory, IProgress<string>? progress, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new IOException("Automatische Installation ist nur unter Windows verfügbar.");
        var current = Path.GetFullPath(currentDirectory).TrimEnd(Path.DirectorySeparatorChar);
        if (Path.GetPathRoot(current)?.TrimEnd(Path.DirectorySeparatorChar) == current || !File.Exists(Path.Combine(current, Executable)))
            throw new IOException("Der laufende Cratebase-Programmordner ist ungültig.");
        var source = Path.Combine(Path.GetFullPath(package), "payload", "desktop");
        if (Contains(current, source) || Contains(source, current)) throw new IOException("Updatepaket und Programmordner müssen getrennt sein.");
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package, "payload", "manifest.json"), ct));
        var build = manifest.RootElement.GetProperty("build").GetString();
        if (build == null || GitHubUpdates.ReadBuild(source) != build) throw new IOException("Paketversion stimmt nicht überein.");
        var files = new List<PayloadFile>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in manifest.RootElement.GetProperty("files").EnumerateArray())
        {
            var relative = item.GetProperty("path").GetString() ?? "";
            if (!relative.StartsWith("desktop/", StringComparison.Ordinal)) continue;
            relative = relative[8..];
            var path = Child(source, relative);
            var digest = item.GetProperty("sha256").GetString() ?? "";
            if (!names.Add(relative) || digest.Length != 64 || !digest.All(Uri.IsHexDigit)) throw new IOException("Ungültiges Update-Dateimanifest.");
            await VerifyAsync(path, digest, ct);
            files.Add(new(relative, digest));
        }
        if (!names.Contains(Executable) || !names.Contains("cratebase-build.json")) throw new IOException("Desktop-Dateimanifest ist unvollständig.");
        // Never install unlisted executables/content alongside the verified payload.
        foreach (var path in EnumerateFiles(source))
            if (!names.Contains(Path.GetRelativePath(source, path).Replace('\\', '/'))) throw new IOException("Nicht geprüfte Paketdatei: " + Path.GetFileName(path));
        var identity = Guid.NewGuid().ToString("N");
        var parent = Path.GetDirectoryName(current)!;
        var candidate = Path.Combine(parent, ".cratebase-update-" + identity);
        var backup = Path.Combine(parent, ".cratebase-backup-" + identity);
        var work = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cratebase", "updates", "install-" + identity);
        Directory.CreateDirectory(work);
        progress?.Report("Neue Programmversion wird vorbereitet …");
        await Task.Run(async () =>
        {
            Directory.CreateDirectory(candidate);
            // Preserve portable configuration and any extra user files, too. No data directory is removed.
            foreach (var path in EnumerateFiles(current))
            {
                ct.ThrowIfCancellationRequested();
                var target = Child(candidate, Path.GetRelativePath(current, path));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(path, target, false);
            }
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                var target = Child(candidate, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Child(source, file.Path), target, true);
                await VerifyAsync(target, file.Sha256, ct);
            }
        }, ct);
        progress?.Report("Neue App und Webserver werden vor dem Neustart getestet …");
        var resultFile = Path.Combine(work, "startup-check.json");
        var start = new ProcessStartInfo(Path.Combine(candidate, Executable)) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = candidate };
        start.ArgumentList.Add("--server-startup-check"); start.ArgumentList.Add(resultFile);
        using var check = Process.Start(start) ?? throw new IOException("Neue Programmversion konnte nicht getestet werden.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try { await check.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { if (!check.HasExited) check.Kill(true); throw new IOException("Starttest abgebrochen oder Zeitlimit erreicht; laufende Version bleibt erhalten."); }
        if (check.ExitCode != 0 || !File.Exists(resultFile)) throw new IOException("Die neue Version besteht den Starttest nicht; laufende Version bleibt erhalten.");
        using var result = JsonDocument.Parse(await File.ReadAllTextAsync(resultFile, ct));
        if (!result.RootElement.GetProperty("success").GetBoolean() || result.RootElement.GetProperty("status").GetInt32() != 200)
            throw new IOException("Die neue Version besteht den Webserver-Test nicht; laufende Version bleibt erhalten.");
        return new(current, candidate, backup, work, build, files.ToArray());
    }

    public static async Task StartHelperAsync(PreparedUpdate update, CancellationToken ct)
    {
        using var parent = Process.GetCurrentProcess();
        var request = Path.Combine(update.WorkDirectory, "request.json");
        var status = Path.Combine(update.WorkDirectory, "status.json");
        var script = Path.Combine(update.WorkDirectory, "apply-update.ps1");
        await using (var resource = typeof(DesktopUpdateInstaller).Assembly.GetManifestResourceStream("Cratebase.ApplyDesktopUpdate.ps1")!)
        await using (var output = File.Create(script)) await resource.CopyToAsync(output, ct);
        await File.WriteAllTextAsync(request, JsonSerializer.Serialize(new { update.Current, update.Candidate, update.Backup, update.Build, update.Files,
            ParentId = parent.Id, ParentStarted = parent.StartTime.ToUniversalTime().Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture), Status = status }), ct);
        var powerShell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(powerShell) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = update.WorkDirectory };
        // A developer launcher may have inherited PowerShell 7's module path. Windows
        // PowerShell must load its own built-in modules on a clean Windows installation.
        start.Environment.Remove("PSModulePath");
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-Request", request }) start.ArgumentList.Add(arg);
        using var helper = Process.Start(start) ?? throw new IOException("Updatehelfer konnte nicht gestartet werden.");
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (File.Exists(status))
            {
                using var state = JsonDocument.Parse(await File.ReadAllTextAsync(status, ct));
                var phase = state.RootElement.GetProperty("phase").GetString();
                if (phase == "waiting") return;
                if (phase == "failed") throw new IOException(state.RootElement.GetProperty("message").GetString());
            }
            if (helper.HasExited) throw new IOException("Updatehelfer wurde beendet. Details: " + status);
            await Task.Delay(100, ct);
        }
        // The helper also requires an explicit shutdown marker. A timeout/cancel can never
        // leave an armed installation that runs unexpectedly on a later manual app exit.
        throw new IOException("Updatehelfer antwortet nicht rechtzeitig. Die App bleibt geöffnet.");
    }

    public static void CommitShutdown(PreparedUpdate update) => File.WriteAllText(Path.Combine(update.WorkDirectory, "shutdown-authorized"), "1");
    private static bool Contains(string root, string path) => path.Equals(root, StringComparison.OrdinalIgnoreCase) || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private static string Child(string root, string relative)
    {
        if (Path.IsPathRooted(relative) || relative.Contains(':')) throw new IOException("Ungültiger Updatepfad.");
        var path = Path.GetFullPath(Path.Combine(root, relative));
        if (path.Equals(root, StringComparison.OrdinalIgnoreCase) || !Contains(root, path)) throw new IOException("Updatepfad außerhalb des Programmordners.");
        return path;
    }
    private static IEnumerable<string> EnumerateFiles(string directory)
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new IOException("Verknüpfte Programmordner können nicht automatisch ersetzt werden.");
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Verknüpfte Programmdatei kann nicht automatisch ersetzt werden: " + Path.GetFileName(entry));
            if ((attributes & FileAttributes.Directory) != 0) { foreach (var file in EnumerateFiles(entry)) yield return file; }
            else yield return entry;
        }
    }
    private static async Task VerifyAsync(string path, string digest, CancellationToken ct)
    {
        await using var input = File.OpenRead(path);
        if (!Convert.ToHexString(await SHA256.HashDataAsync(input, ct)).Equals(digest, StringComparison.OrdinalIgnoreCase)) throw new IOException("Update-Dateiprüfung fehlgeschlagen: " + Path.GetFileName(path));
    }
}
