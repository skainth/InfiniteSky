using System.Diagnostics;
using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Platforms.Windows;

/// <summary>
/// Windows audio fingerprinting service using bundled or PATH-installed fpcalc.exe (Chromaprint).
/// Decodes at most 120 seconds with a 15-second subprocess timeout and returns null if fpcalc.exe is unavailable.
/// </summary>
public sealed class WindowsFingerprintService : IFingerprintService
{
    private static readonly TimeSpan SubprocessTimeout = TimeSpan.FromSeconds(15);

    public bool IsSupported => ResolveFpcalcPath() != null;

    public async Task<FingerprintResult?> GenerateFingerprintAsync(
        string filePath,
        int maxDurationSeconds = 120,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        var fpcalcPath = ResolveFpcalcPath();
        if (fpcalcPath == null)
        {
            return null;
        }

        var clampedDuration = Math.Clamp(maxDurationSeconds, 10, 300);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(SubprocessTimeout);

        var startInfo = new ProcessStartInfo
        {
            FileName = fpcalcPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        startInfo.ArgumentList.Add("-length");
        startInfo.ArgumentList.Add(clampedDuration.ToString());
        startInfo.ArgumentList.Add("-json");
        startInfo.ArgumentList.Add(filePath);

        Process? process = null;
        try
        {
            process = Process.Start(startInfo);
            if (process == null)
            {
                return null;
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

            var stdout = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);

            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            {
                return null;
            }

            return ParseFpcalcJson(stdout);
        }
        catch
        {
            TryKillProcess(process);
            return null;
        }
        finally
        {
            process?.Dispose();
        }
    }

    private static FingerprintResult? ParseFpcalcJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var fp = root.TryGetProperty("fingerprint", out var fpEl) && fpEl.ValueKind == JsonValueKind.String
                ? fpEl.GetString()
                : null;

            double duration = root.TryGetProperty("duration", out var durEl) && durEl.TryGetDouble(out var d)
                ? d
                : 0;

            if (string.IsNullOrWhiteSpace(fp) || duration <= 0)
            {
                return null;
            }

            return new FingerprintResult
            {
                Fingerprint = fp.Trim(),
                DurationSeconds = duration
            };
        }
        catch
        {
            return null;
        }
    }

    private static string? ResolveFpcalcPath()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, "fpcalc.exe"),
            Path.Combine(baseDir, "Tools", "fpcalc.exe"),
            Path.Combine(baseDir, "Assets", "fpcalc.exe")
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var fullPath = Path.Combine(dir.Trim(), "fpcalc.exe");
                    if (File.Exists(fullPath))
                    {
                        return fullPath;
                    }
                }
                catch
                {
                    // Skip malformed PATH entries.
                }
            }
        }

        return null;
    }

    private static void TryKillProcess(Process? process)
    {
        if (process == null) return;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Ignore kill failures.
        }
    }
}
