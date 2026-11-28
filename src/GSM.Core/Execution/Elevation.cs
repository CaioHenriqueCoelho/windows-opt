using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace GSM.Core.Execution;

public enum RelaunchResult { Started, Cancelled, Failed }

/// <summary>The app runs as a normal user and only restarts elevated when the user asks for an admin operation.</summary>
public static class Elevation
{
    public static bool IsElevated { get; } =
        new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    /// <summary>Starts a new elevated instance via UAC. The caller shuts down the current one on <see cref="RelaunchResult.Started"/>.</summary>
    public static RelaunchResult RelaunchElevated()
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return RelaunchResult.Failed;
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
            return RelaunchResult.Started;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED: user said no to UAC
        {
            return RelaunchResult.Cancelled;
        }
    }
}
