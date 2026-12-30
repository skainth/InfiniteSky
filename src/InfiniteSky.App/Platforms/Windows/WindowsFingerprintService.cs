using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Platforms.Windows;

/// <summary>
/// Windows audio fingerprinting service using bundled fpcalc.exe (Chromaprint) verified by SHA-256.
/// Decodes at most 120 seconds with a 15-second subprocess timeout and returns null if fpcalc.exe is unavailable or fails verification.
/// </summary>
public sealed class WindowsFingerprintService : IFingerprintService
{
    private const string ExpectedFpcalcSha256 = "1FFF0E00387AE96EB461F9913511E3ADFD4F634CF80C67C761FC88F69027251E";
    private static readonly TimeSpan SubprocessTimeout = TimeSpan.FromSeconds(15);
    private static readonly object VerifyLock = new();
    private static (string Path, long Length, long LastWriteTicks, bool IsValid)? _verifiedCache;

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

        var fullFilePath = Path.GetFullPath(filePath);
        startInfo.ArgumentList.Add("-length");
        startInfo.ArgumentList.Add(clampedDuration.ToString());
        startInfo.ArgumentList.Add("-json");
        startInfo.ArgumentList.Add(fullFilePath);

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
            if (File.Exists(candidate) && VerifyFpcalcHash(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool VerifyFpcalcHash(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= 0)
                return false;

            var fullPath = info.FullName;
            var ticks = info.LastWriteTimeUtc.Ticks;

            lock (VerifyLock)
            {
                if (_verifiedCache is { } cached &&
                    string.Equals(cached.Path, fullPath, StringComparison.OrdinalIgnoreCase) &&
                    cached.Length == info.Length &&
                    cached.LastWriteTicks == ticks)
                {
                    return cached.IsValid;
                }
            }

            using var stream = File.OpenRead(fullPath);
            var actualHash = Convert.ToHexString(SHA256.HashData(stream));
            var isValid = string.Equals(actualHash, ExpectedFpcalcSha256, StringComparison.OrdinalIgnoreCase);

            lock (VerifyLock)
            {
                _verifiedCache = (fullPath, info.Length, ticks, isValid);
            }

            return isValid;
        }
        catch
        {
            return false;
        }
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
