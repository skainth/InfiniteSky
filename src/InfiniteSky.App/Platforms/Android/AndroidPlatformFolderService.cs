using Android.Content;
using Android.Media;
using Android.OS;
using Android.Provider;
using CommunityToolkit.Maui.Storage;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Services.Security;
using AndroidApp = Android.App.Application;
using AndroidEnv = Android.OS.Environment;
using AndroidUri = Android.Net.Uri;

namespace InfiniteSky.App.Platforms.Android;

public class AndroidPlatformFolderService : IPlatformFolderService
{
    private const long MaxClipboardImageBytes = 25L * 1024 * 1024;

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

    public Task<DestinationPickerResult?> PickDestinationFolderAsync(DestinationPickerRequest request, CancellationToken ct = default)
        => AndroidDestinationPickerDialog.ShowAsync(request, ct);

    public Task<SubfolderPickerResult?> PickSubfolderAsync(SubfolderPickerRequest request, CancellationToken ct = default)
        => AndroidSubfolderPickerDialog.ShowAsync(request, ct);

    public async Task<string?> PickFolderAsync(CancellationToken ct = default)
    {
        var page = GetCurrentPage();
        if (page == null)
        {
            return await PickWithSystemFolderPickerAsync(ct);
        }

        const string browseOption = "Browse Folders (System Picker)";
        const string downloadsOption = "Downloads (Quick Add)";
        const string manualPathOption = "Enter Folder Path Manually…";

        var downloadsPath = GetPublicDownloadsPath();
        var options = new List<string> { browseOption };
        if (!string.IsNullOrWhiteSpace(downloadsPath) && Directory.Exists(downloadsPath))
        {
            options.Add(downloadsOption);
        }
        options.Add(manualPathOption);

        string? choice;
        try
        {
            choice = await MainThread.InvokeOnMainThreadAsync(() =>
                page.DisplayActionSheetAsync("Select Folder", "Cancel", null, options.ToArray()));
        }
        catch
        {
            return await PickWithSystemFolderPickerAsync(ct);
        }

        if (string.IsNullOrWhiteSpace(choice) || choice == "Cancel")
        {
            return null;
        }

        if (choice == browseOption)
        {
            return await PickWithSystemFolderPickerAsync(ct);
        }

        if (choice == downloadsOption)
        {
            return downloadsPath;
        }

        if (choice == manualPathOption)
        {
            return await PromptManualFolderPathAsync(page, downloadsPath ?? "/storage/emulated/0/");
        }

        return null;
    }

    private static async Task<string?> PickWithSystemFolderPickerAsync(CancellationToken ct)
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

    private static async Task<string?> PromptManualFolderPathAsync(Page page, string initialPath)
    {
        var currentInput = initialPath;

        while (true)
        {
            string? input;
            try
            {
                input = await MainThread.InvokeOnMainThreadAsync(() =>
                    page.DisplayPromptAsync(
                        "Enter Folder Path",
                        "Enter the full path to a folder on local storage (e.g., /storage/emulated/0/Download):",
                        accept: "Add",
                        cancel: "Cancel",
                        placeholder: "/storage/emulated/0/Download",
                        initialValue: currentInput));
            }
            catch
            {
                return null;
            }

            if (input == null)
            {
                return null;
            }

            var normalized = NormalizeManualPath(input);
            if (!string.IsNullOrWhiteSpace(normalized) && Directory.Exists(normalized))
            {
                return normalized;
            }

            currentInput = normalized;
            try
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                    page.DisplayAlertAsync(
                        "Folder Not Found",
                        string.IsNullOrWhiteSpace(normalized)
                            ? "Please enter a valid folder path."
                            : $"The folder \"{normalized}\" does not exist on this device. Please check the path and try again.",
                        "OK"));
            }
            catch
            {
                return null;
            }
        }
    }

    private static string NormalizeManualPath(string rawPath)
    {
        var trimmed = rawPath.Trim().Trim('"', '\'').Trim();
        if (trimmed.Length > 1)
        {
            trimmed = trimmed.TrimEnd('/', '\\');
        }

        return trimmed;
    }

    private static string? GetPublicDownloadsPath()
    {
        try
        {
#pragma warning disable CA1422 // Direct filesystem path is valid when MANAGE_EXTERNAL_STORAGE is granted.
            var downloadsDir = AndroidEnv.GetExternalStoragePublicDirectory(AndroidEnv.DirectoryDownloads);
#pragma warning restore CA1422
            if (downloadsDir != null && !string.IsNullOrWhiteSpace(downloadsDir.AbsolutePath))
            {
                return downloadsDir.AbsolutePath;
            }
        }
        catch
        {
            // Fall through to standard path.
        }

        const string standardPath = "/storage/emulated/0/Download";
        return Directory.Exists(standardPath) ? standardPath : null;
    }

    private static Page? GetCurrentPage()
        => Shell.Current?.CurrentPage ?? Application.Current?.Windows.FirstOrDefault()?.Page;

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
    {
        if (!UrlSecurityHelper.IsSafeHttpsUrl(url, out var safeUri) || safeUri == null)
            return Task.CompletedTask;

        return Launcher.Default.OpenAsync(safeUri);
    }

    public async Task<FileDeleteResult> DeleteFileAsync(string filePath, CancellationToken ct = default)
    {
        return await Task.Run(async () =>
        {
            try
            {
                if (string.IsNullOrWhiteSpace(filePath))
                    return new FileDeleteResult { Success = false, ErrorMessage = "Invalid file path." };

                if (!HasAllFilesAccess())
                {
                    return new FileDeleteResult
                    {
                        Success = false,
                        ErrorMessage = "Android All Files Access permission is required to delete files."
                    };
                }

                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                    await NotifyMediaStoreAsync(filePath);
                }

                return new FileDeleteResult { Success = true, MovedToRecycleBin = false };
            }
            catch (Exception ex)
            {
                return new FileDeleteResult { Success = false, ErrorMessage = ex.Message };
            }
        }, ct);
    }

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
                    var buffer = new byte[81920];
                    long totalRead = 0;
                    int read;
                    var exceeded = false;
                    while ((read = await input.ReadAsync(buffer, ct)) > 0)
                    {
                        totalRead += read;
                        if (totalRead > MaxClipboardImageBytes)
                        {
                            exceeded = true;
                            break;
                        }
                        ms.Write(buffer, 0, read);
                    }

                    if (exceeded)
                        continue;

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
