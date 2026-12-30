using System.Text;
using InfiniteSky.Core.Interfaces;
using Microsoft.Maui.Storage;
#if WINDOWS
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.AccessControl;
using System.Security.Principal;
using Windows.Security.Cryptography.DataProtection;
#endif

namespace InfiniteSky.App.Services;

/// <summary>
/// Platform secure credential store implementing ISecureKeyStore using Microsoft.Maui.Storage.SecureStorage
/// (Android Keystore on Android, Windows Credential Manager / DPAPI fallback for unpackaged Windows).
/// API keys are never written to logs.
/// </summary>
public sealed class MauiSecureKeyStore : ISecureKeyStore
{
    private const string KeyPrefix = "infinitesky_apikey_";

    public async Task<string?> GetKeyAsync(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return null;
        }

        var storageKey = NormalizeKey(providerId);
        try
        {
            var value = await SecureStorage.Default.GetAsync(storageKey).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }
        catch
        {
            // Fall through to unpackaged Windows DPAPI fallback when applicable.
        }

#if WINDOWS
        return await ReadWindowsFallbackAsync(storageKey).ConfigureAwait(false);
#else
        return null;
#endif
    }

    public async Task SetKeyAsync(string providerId, string apiKey)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            await RemoveKeyAsync(providerId).ConfigureAwait(false);
            return;
        }

        var storageKey = NormalizeKey(providerId);
        var trimmed = apiKey.Trim();

        try
        {
            await SecureStorage.Default.SetAsync(storageKey, trimmed).ConfigureAwait(false);
            return;
        }
        catch
        {
            // Fall through to unpackaged Windows DPAPI fallback when applicable.
        }

#if WINDOWS
        await WriteWindowsFallbackAsync(storageKey, trimmed).ConfigureAwait(false);
#endif
    }

    public Task RemoveKeyAsync(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return Task.CompletedTask;
        }

        var storageKey = NormalizeKey(providerId);
        try
        {
            SecureStorage.Default.Remove(storageKey);
        }
        catch
        {
            // Ignore platform error when key does not exist or unpackaged fallback is used.
        }

#if WINDOWS
        DeleteWindowsFallback(storageKey);
#endif
        return Task.CompletedTask;
    }

    public async Task<bool> HasKeyAsync(string providerId)
    {
        var value = await GetKeyAsync(providerId).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(value);
    }

    private static string NormalizeKey(string providerId)
    {
        var sanitized = new string(providerId.Trim().ToLowerInvariant()
            .Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-')
            .ToArray());
        if (string.IsNullOrEmpty(sanitized))
            throw new ArgumentException("Provider identifier must contain alphanumeric characters.", nameof(providerId));
        return KeyPrefix + sanitized;
    }

#if WINDOWS
    private static string GetFallbackFilePath(string storageKey)
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InfiniteSky",
            "Credentials");
        Directory.CreateDirectory(dir);
        ApplyCurrentUserOnlyAcl(dir);
        return Path.Combine(dir, storageKey + ".bin");
    }

    private static void ApplyCurrentUserOnlyAcl(string directoryPath)
    {
        try
        {
            var currentUser = WindowsIdentity.GetCurrent().User;
            if (currentUser == null)
                return;

            var dirInfo = new DirectoryInfo(directoryPath);
            var security = dirInfo.GetAccessControl();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                security.RemoveAccessRule(rule);
            }

            security.AddAccessRule(new FileSystemAccessRule(
                currentUser,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            dirInfo.SetAccessControl(security);
        }
        catch
        {
            // Best-effort ACL tightening; DPAPI still scopes decryption to the current Windows user.
        }
    }

    private static async Task<string?> ReadWindowsFallbackAsync(string storageKey)
    {
        try
        {
            var path = GetFallbackFilePath(storageKey);
            if (!File.Exists(path))
            {
                return null;
            }

            var encrypted = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
            if (encrypted.Length == 0)
            {
                return null;
            }

            var provider = new DataProtectionProvider();
            var unprotected = await provider.UnprotectAsync(encrypted.AsBuffer()).AsTask().ConfigureAwait(false);
            return Encoding.UTF8.GetString(unprotected.ToArray());
        }
        catch
        {
            return null;
        }
    }

    private static async Task WriteWindowsFallbackAsync(string storageKey, string value)
    {
        string? tempPath = null;
        try
        {
            var path = GetFallbackFilePath(storageKey);
            var raw = Encoding.UTF8.GetBytes(value);
            byte[] protectedBytes;
            try
            {
                var provider = new DataProtectionProvider("LOCAL=user");
                var protectedBuf = await provider.ProtectAsync(raw.AsBuffer()).AsTask().ConfigureAwait(false);
                protectedBytes = protectedBuf.ToArray();
            }
            finally
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(raw);
            }

            tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
            await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await fs.WriteAsync(protectedBytes).ConfigureAwait(false);
                await fs.FlushAsync().ConfigureAwait(false);
            }

            File.Move(tempPath, path, overwrite: true);
            tempPath = null;
        }
        catch
        {
            throw new InvalidOperationException("Failed to save API key to local credential store.");
        }
        finally
        {
            if (tempPath != null)
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
        }
    }

    private static void DeleteWindowsFallback(string storageKey)
    {
        try
        {
            var path = GetFallbackFilePath(storageKey);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore deletion errors.
        }
    }
#endif
}
