using InfiniteSky.Core.Interfaces;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace InfiniteSky.App.Platforms.Windows;

public class WindowsPlatformFolderService : IPlatformFolderService
{
    public bool IsAndroid => false;
    public bool IsWindows => true;

    public bool HasAllFilesAccess() => true;

    public Task OpenAllFilesAccessSettingsAsync() => Task.CompletedTask;

    public async Task<string?> PickFolderAsync(CancellationToken ct = default)
    {
        return await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            var picker = new FolderPicker
            {
                SuggestedStartLocation = PickerLocationId.MusicLibrary
            };
            picker.FileTypeFilter.Add("*");

            var hwnd = GetActiveWindowHandle();
            if (hwnd != IntPtr.Zero)
            {
                InitializeWithWindow.Initialize(picker, hwnd);
            }

            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        });
    }

    public async Task<string?> PickImageFileAsync(CancellationToken ct = default)
    {
        return await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                ViewMode = PickerViewMode.Thumbnail
            };
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".webp");

            var hwnd = GetActiveWindowHandle();
            if (hwnd != IntPtr.Zero)
            {
                InitializeWithWindow.Initialize(picker, hwnd);
            }

            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        });
    }

    public Task<FolderAccessCheckResult> CheckFolderAccessAsync(string folderPath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var result = new FolderAccessCheckResult();

            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            {
                result.Exists = false;
                result.DiagnosticMessage = "Folder not found or drive disconnected.";
                return result;
            }

            result.Exists = true;

            try
            {
                _ = Directory.EnumerateFileSystemEntries(folderPath).Take(1).ToList();
                result.CanRead = true;
            }
            catch (UnauthorizedAccessException ex)
            {
                result.CanRead = false;
                result.ControlledFolderAccessSuspected = true;
                result.DiagnosticMessage = $"Access denied reading folder. Windows Security Controlled Folder Access may be blocking access. ({ex.Message})";
                return result;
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
            catch (UnauthorizedAccessException ex)
            {
                result.CanWrite = false;
                result.ControlledFolderAccessSuspected = true;
                result.DiagnosticMessage = $"Windows Security blocked saving to this folder. Allow InfiniteSky in Windows Security → Ransomware protection (Controlled Folder Access). ({ex.Message})";
            }
            catch (IOException ex)
            {
                result.CanWrite = false;
                result.DiagnosticMessage = $"Folder is read-only or unavailable for writing: {ex.Message}";
            }
            finally
            {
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
        => Task.CompletedTask;

    public Task OpenUrlAsync(string url)
        => Launcher.Default.OpenAsync(url);

    private static IntPtr GetActiveWindowHandle()
    {
        var mauiWindow = Application.Current?.Windows.FirstOrDefault();
        if (mauiWindow?.Handler?.PlatformView is Microsoft.UI.Xaml.Window winUiWindow)
        {
            return WindowNative.GetWindowHandle(winUiWindow);
        }

        return IntPtr.Zero;
    }
}
