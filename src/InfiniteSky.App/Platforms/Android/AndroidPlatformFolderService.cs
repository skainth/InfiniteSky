using Android.Content;
using Android.Media;
using Android.OS;
using Android.Provider;
using CommunityToolkit.Maui.Storage;
using InfiniteSky.Core.Interfaces;
using AndroidApp = Android.App.Application;
using AndroidEnv = Android.OS.Environment;
using AndroidUri = Android.Net.Uri;

namespace InfiniteSky.App.Platforms.Android;

public class AndroidPlatformFolderService : IPlatformFolderService
{
    public bool IsAndroid => true;
    public bool IsWindows => false;

    public bool HasAllFilesAccess()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
        {
            return AndroidEnv.IsExternalStorageManager;
        }

        return true;
    }

    public Task OpenAllFilesAccessSettingsAsync()
    {
        return MainThread.InvokeOnMainThreadAsync(() =>
        {
            var context = AndroidApp.Context;
            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            {
                try
                {
                    var intent = new Intent(Settings.ActionManageAppAllFilesAccessPermission);
                    intent.SetData(AndroidUri.Parse($"package:{context.PackageName}"));
                    intent.AddFlags(ActivityFlags.NewTask);
                    context.StartActivity(intent);
                    return;
                }
                catch
                {
                    var fallback = new Intent(Settings.ActionManageAllFilesAccessPermission);
                    fallback.AddFlags(ActivityFlags.NewTask);
                    context.StartActivity(fallback);
                    return;
                }
            }

            var appSettings = new Intent(Settings.ActionApplicationDetailsSettings);
            appSettings.SetData(AndroidUri.Parse($"package:{context.PackageName}"));
            appSettings.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(appSettings);
        });
    }

    public async Task<string?> PickFolderAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await MainThread.InvokeOnMainThreadAsync(() => FolderPicker.Default.PickAsync(ct));
            if (result.IsSuccessful && result.Folder != null && !string.IsNullOrWhiteSpace(result.Folder.Path))
            {
                return result.Folder.Path;
            }
        }
        catch
        {
            // Fall through to null if cancelled or unavailable.
        }

        return null;
    }

    public async Task<string?> PickImageFileAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await MainThread.InvokeOnMainThreadAsync(() => FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Select Album Art",
                FileTypes = FilePickerFileType.Images
            }));

            return result?.FullPath;
        }
        catch
        {
            return null;
        }
    }

    public Task<FolderAccessCheckResult> CheckFolderAccessAsync(string folderPath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var result = new FolderAccessCheckResult();

            if (!HasAllFilesAccess())
            {
                result.Exists = Directory.Exists(folderPath);
                result.CanRead = false;
                result.CanWrite = false;
                result.DiagnosticMessage = "Android All Files Access permission is not granted.";
                return result;
            }

            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            {
                result.Exists = false;
                result.DiagnosticMessage = "Folder does not exist or storage is unmounted.";
                return result;
            }

            result.Exists = true;

            try
            {
                _ = Directory.EnumerateFileSystemEntries(folderPath).Take(1).ToList();
                result.CanRead = true;
            }
            catch (Exception ex)
            {
                result.CanRead = false;
                result.DiagnosticMessage = $"Cannot read folder: {ex.Message}";
                return result;
            }

            var probePath = Path.Combine(folderPath, $".infinitesky_probe_{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllText(probePath, "ok");
                File.Delete(probePath);
                result.CanWrite = true;
            }
            catch (Exception ex)
            {
                result.CanWrite = false;
                result.DiagnosticMessage = $"Folder is read-only: {ex.Message}";
                try
                {
                    if (File.Exists(probePath)) File.Delete(probePath);
                }
                catch
                {
                    // Ignore cleanup failure.
                }
            }

            return result;
        }, ct);
    }

    public Task NotifyMediaStoreAsync(string filePath, string? oldFilePath = null)
    {
        try
        {
            var paths = new List<string>();
            if (!string.IsNullOrWhiteSpace(filePath))
                paths.Add(filePath);
            if (!string.IsNullOrWhiteSpace(oldFilePath) && !string.Equals(oldFilePath, filePath, StringComparison.OrdinalIgnoreCase))
                paths.Add(oldFilePath);

            if (paths.Count > 0)
            {
                MediaScannerConnection.ScanFile(AndroidApp.Context, paths.ToArray(), null, null);
            }
        }
        catch
        {
            // MediaStore scan is best-effort.
        }

        return Task.CompletedTask;
    }

    public Task OpenUrlAsync(string url)
        => Launcher.Default.OpenAsync(url);

    public async Task<bool> HasClipboardImageAsync(CancellationToken ct = default)
    {
        try
        {
            return await MainThread.InvokeOnMainThreadAsync(() =>
            {
                var context = AndroidApp.Context;
                if (context.GetSystemService(Context.ClipboardService) is not ClipboardManager clipboard ||
                    !clipboard.HasPrimaryClip)
                {
                    return false;
                }

                var desc = clipboard.PrimaryClipDescription;
                if (desc != null && desc.HasMimeType("image/*"))
                    return true;

                var clip = clipboard.PrimaryClip;
                if (clip != null && clip.ItemCount > 0)
                {
                    var uri = clip.GetItemAt(0)?.Uri;
                    if (uri != null)
                    {
                        var mime = context.ContentResolver?.GetType(uri);
                        if (!string.IsNullOrWhiteSpace(mime) &&
                            mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }

                return false;
            });
        }
        catch
        {
            return false;
        }
    }

    public async Task<byte[]?> GetClipboardImageBytesAsync(CancellationToken ct = default)
    {
        try
        {
            return await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                var context = AndroidApp.Context;
                if (context.GetSystemService(Context.ClipboardService) is not ClipboardManager clipboard ||
                    !clipboard.HasPrimaryClip)
                {
                    return null;
                }

                var clip = clipboard.PrimaryClip;
                if (clip == null || clip.ItemCount == 0)
                    return null;

                for (int i = 0; i < clip.ItemCount; i++)
                {
                    var uri = clip.GetItemAt(i)?.Uri;
                    if (uri == null)
                        continue;

                    using var input = context.ContentResolver?.OpenInputStream(uri);
                    if (input == null)
                        continue;

                    using var ms = new MemoryStream();
                    await input.CopyToAsync(ms, ct);
                    var data = ms.ToArray();
                    if (data.Length > 0)
                        return data;
                }

                return null;
            });
        }
        catch
        {
            return null;
        }
    }
}
