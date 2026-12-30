using System.Diagnostics;
using System.Text.Json;

namespace Cratebase.App.Desktop.Services;

/// <summary>Local/offline installer entry point, also used to deliver the updater itself
/// to installations that only know the old download-only workflow.</summary>
internal static class UpdateInstallCommand
{
    public static async Task<int> RunAsync(string package, string destination, string report)
    {
        try
        {
            var executable = Path.Combine(Path.GetFullPath(destination), DesktopUpdateInstaller.Executable);
            foreach (var process in Process.GetProcessesByName("Cratebase.App.Desktop"))
            {
                using (process)
                {
                    if (process.Id != Environment.ProcessId && string.Equals(process.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Die Zielinstallation läuft noch. Cratebase zuerst sauber schließen.");
                }
            }
            var prepared = await DesktopUpdateInstaller.PrepareAsync(package, destination, null, default);
            await DesktopUpdateInstaller.StartHelperAsync(prepared, default);
            await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new { success = true, status = Path.Combine(prepared.WorkDirectory, "status.json"), prepared }));
            DesktopUpdateInstaller.CommitShutdown(prepared);
            return 0;
        }
        catch (Exception ex) { await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new { success = false, error = ex.Message })); return 1; }
    }
}
