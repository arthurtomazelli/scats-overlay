using System.Diagnostics;

namespace Overlay.LocalSend;

/// <summary>
/// The inbound rules receiving needs: this program only, the LocalSend port only, from the local
/// subnet only. Adding them needs admin rights; without, Windows asks on its own when we listen.
/// </summary>
internal static class ReceiveFirewall
{
    private const string Name = "scats LocalSend receive";

    public static void Allow(int port)
    {
        Remove();
        foreach (var protocol in new[] { "TCP", "UDP" })
            Netsh("add", "rule", $"name={Name}", "dir=in", "action=allow", $"program={Environment.ProcessPath}",
                $"protocol={protocol}", $"localport={port}", "remoteip=localsubnet", "profile=any");
    }

    public static void Remove() => Netsh("delete", "rule", $"name={Name}");

    private static void Netsh(params string[] arguments)
    {
        try
        {
            var info = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "netsh.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            };
            info.ArgumentList.Add("advfirewall");
            info.ArgumentList.Add("firewall");
            foreach (var argument in arguments) info.ArgumentList.Add(argument);
            using var process = Process.Start(info);
            if (process is null) return;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(10_000);
            // "delete" fails when there is nothing to delete, which is fine.
            if (arguments[0] == "add" && process.ExitCode != 0) Log.Info("Firewall rule not added: " + output.Trim());
        }
        catch (Exception ex) { Log.Error("Firewall rule not changed", ex); }
    }
}
