using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Overlay.LocalSend;

/// <summary>What the menu needs to know about the LocalSend app installed on this PC, if any.</summary>
internal static class LocalSendApp
{
    private const string ProcessName = "localsend_app";

    private static string SettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LocalSend", "settings.json");

    /// <summary>One text value from the app's settings; nothing else in the file is used.</summary>
    private static string? Setting(string key)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(SettingsPath)); // ReadAllText drops a BOM
            return doc.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        catch { return null; }
    }

    public static string Alias => Setting("flutter.ls_alias") is { Length: > 0 } alias ? alias : Environment.MachineName;

    public static string ReceiveFolder => Setting("flutter.ls_destination") is { Length: > 0 } folder && Directory.Exists(folder)
        ? folder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public static bool IsRunning
    {
        get
        {
            var found = Process.GetProcessesByName(ProcessName);
            foreach (var p in found) p.Dispose();
            return found.Length > 0;
        }
    }

    private static string? ExePath => new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
    }.Select(root => Path.Combine(root, "LocalSend", "localsend_app.exe")).FirstOrDefault(File.Exists);

    public static bool IsInstalled => ExePath is not null;

    public static void Open()
    {
        if (ExePath is { } exe) ViaExplorer(exe);
    }

    public static void OpenReceiveFolder() => ViaExplorer(ReceiveFolder);

    public static void ShowInFolder(string path)
    {
        try
        {
            // Explorer wants the quotes around the path alone; a file name can't contain one.
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex) { Log.Error("Could not show " + path, ex); }
    }

    /// <summary>Through Explorer, so what opens doesn't inherit the overlay's admin rights.</summary>
    private static void ViaExplorer(string target)
    {
        try
        {
            var info = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            info.ArgumentList.Add(target);
            Process.Start(info)?.Dispose();
        }
        catch (Exception ex) { Log.Error("Could not open " + target, ex); }
    }
}
