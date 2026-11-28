using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace GSM.Core.Execution;

public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, bool TimedOut);

/// <summary>
/// The only way the app starts external programs: fixed executables, arguments passed as a list
/// (never through a shell), mandatory timeout, stdout/stderr captured and logged.
/// </summary>
public sealed class ProcessRunner(ILogger<ProcessRunner> log)
{
    private readonly HashSet<string> _allowed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registers an executable by absolute path. Anything not registered is refused.</summary>
    public void Allow(string exePath)
    {
        if (!Path.IsPathFullyQualified(exePath)) throw new ArgumentException("Executable must be an absolute path.", nameof(exePath));
        _allowed.Add(Path.GetFullPath(exePath));
    }

    /// <summary>Encoding of classic console tools (bcdedit, sfc, netsh): the OEM code page, e.g. 850 on pt-BR.</summary>
    public static Encoding OemEncoding { get; } = CreateOem();

    private static Encoding CreateOem()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
    }

    /// <param name="outputEncoding">Defaults to UTF-8 (winget); pass <see cref="OemEncoding"/> for classic console tools.</param>
    public async Task<ProcessResult> RunAsync(string exePath, IReadOnlyList<string> args, TimeSpan timeout,
        CancellationToken ct = default, Action<string>? onOutputLine = null, Encoding? outputEncoding = null)
    {
        if (!_allowed.Contains(Path.GetFullPath(exePath)))
            throw new InvalidOperationException($"Executable not allowed: {exePath}");

        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = outputEncoding ?? Encoding.UTF8, StandardErrorEncoding = outputEncoding ?? Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        log.LogInformation("Run {Exe} {Args} (timeout {Timeout})", Path.GetFileName(exePath), string.Join(' ', args), timeout);
        using var p = new Process { StartInfo = psi };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data is null) return; lock (stdout) stdout.AppendLine(e.Data); onOutputLine?.Invoke(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is null) return; lock (stderr) stderr.AppendLine(e.Data); };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var timedOut = false;
        try
        {
            await p.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* already exited */ }
            await p.WaitForExitAsync(CancellationToken.None);
            if (ct.IsCancellationRequested) throw;
            timedOut = true;
        }
        p.WaitForExit(); // flush async output readers

        var result = new ProcessResult(timedOut ? -1 : p.ExitCode, stdout.ToString(), stderr.ToString(), timedOut);
        if (timedOut || result.ExitCode != 0)
            log.LogWarning("{Exe} exit={Code} timedOut={TimedOut}\nstdout: {Out}\nstderr: {Err}",
                Path.GetFileName(exePath), result.ExitCode, timedOut, Tail(result.StdOut), Tail(result.StdErr));
        else
            log.LogDebug("{Exe} exit=0\nstdout: {Out}", Path.GetFileName(exePath), Tail(result.StdOut));
        return result;
    }

    private static string Tail(string s) => s.Length <= 4000 ? s : "…" + s[^4000..];
}
