using System.Diagnostics;
using System.Runtime.InteropServices;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Services.Security;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;
using WinClipboard = Windows.ApplicationModel.DataTransfer.Clipboard;

namespace InfiniteSky.App.Platforms.Windows;

public class WindowsPlatformFolderService : IPlatformFolderService
{
    private const long MaxClipboardImageBytes = 25L * 1024 * 1024;

    public bool IsAndroid => false;
    public bool IsWindows => true;

    public bool HasAllFilesAccess() => true;

    public Task OpenAllFilesAccessSettingsAsync() => Task.CompletedTask;

    public Task<string?> PickFolderAsync(CancellationToken ct = default)
        => PickFolderInternalAsync(ct);

    public Task<DestinationPickerResult?> PickDestinationFolderAsync(DestinationPickerRequest request, CancellationToken ct = default)
        => WindowsDestinationPickerDialog.ShowAsync(request, ct);

    public Task<SubfolderPickerResult?> PickSubfolderAsync(SubfolderPickerRequest request, CancellationToken ct = default)
        => WindowsSubfolderPickerDialog.ShowAsync(request, ct);

    private static async Task<string?> PickFolderInternalAsync(CancellationToken ct = default)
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
    {
        if (!UrlSecurityHelper.IsSafeHttpsUrl(url, out var safeUri) || safeUri == null)
            return Task.CompletedTask;

        return Launcher.Default.OpenAsync(safeUri);
    }

    public Task<FileDeleteResult> DeleteFileAsync(string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            try
            {
                if (string.IsNullOrWhiteSpace(filePath))
                    return new FileDeleteResult { Success = false, ErrorMessage = "Invalid file path." };

                var fullPath = Path.GetFullPath(filePath);
                if (!File.Exists(fullPath))
                    return new FileDeleteResult { Success = true, MovedToRecycleBin = false };

                int opResult;
                bool aborted;

                if (IntPtr.Size == 4)
                {
                    var op32 = new SHFILEOPSTRUCT32
                    {
                        hwnd = IntPtr.Zero,
                        wFunc = FO_DELETE,
                        pFrom = fullPath + "\0\0",
                        pTo = null,
                        fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT
                    };
                    opResult = SHFileOperation32(ref op32);
                    aborted = op32.fAnyOperationsAborted != 0;
                }
                else
                {
                    var op64 = new SHFILEOPSTRUCT64
                    {
                        hwnd = IntPtr.Zero,
                        wFunc = FO_DELETE,
                        pFrom = fullPath + "\0\0",
                        pTo = null,
                        fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT
                    };
                    opResult = SHFileOperation64(ref op64);
                    aborted = op64.fAnyOperationsAborted != 0;
                }

                if (opResult == 0 && !aborted && !File.Exists(fullPath))
                {
                    return new FileDeleteResult { Success = true, MovedToRecycleBin = true };
                }

                if (aborted)
                {
                    return new FileDeleteResult { Success = false, ErrorMessage = "Delete operation was cancelled." };
                }

                return new FileDeleteResult
                {
                    Success = false,
                    ErrorMessage = $"Windows could not move the file to the Recycle Bin (code 0x{opResult:X}). Make sure the file is not open in another app."
                };
            }
            catch (Exception ex)
            {
                return new FileDeleteResult { Success = false, ErrorMessage = ex.Message };
            }
        }, ct);
    }

    public async Task RevealInFileExplorerAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(filePath);
        }
        catch
        {
            return;
        }

        try
        {
            if (File.Exists(fullPath))
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    if (!TryOpenFolderAndSelectItem(fullPath))
                    {
                        LaunchExplorerFallback(fullPath, selectFile: true);
                    }
                });
            }
            else
            {
                var dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        if (!TryOpenFolderAndSelectItem(dir))
                        {
                            LaunchExplorerFallback(dir, selectFile: false);
                        }
                    });
                }
            }
        }
        catch
        {
            // Ignore shell launch errors.
        }
    }

    private static bool TryOpenFolderAndSelectItem(string fullPath)
    {
        IntPtr pidl = IntPtr.Zero;
        try
        {
            int hr = SHParseDisplayName(fullPath, IntPtr.Zero, out pidl, 0, out _);
            if (hr != 0 || pidl == IntPtr.Zero)
                return false;

            return SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0) == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (pidl != IntPtr.Zero)
                Marshal.FreeCoTaskMem(pidl);
        }
    }

    private static void LaunchExplorerFallback(string fullPath, bool selectFile)
    {
        var explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        if (!File.Exists(explorerPath))
            return;

        var startInfo = new ProcessStartInfo
        {
            FileName = explorerPath,
            UseShellExecute = false
        };
        if (selectFile)
        {
            startInfo.ArgumentList.Add($"/select,{fullPath}");
        }
        else
        {
            startInfo.ArgumentList.Add(fullPath);
        }

        Process.Start(startInfo);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        [MarshalAs(UnmanagedType.LPWStr)] string name,
        IntPtr bindingContext,
        out IntPtr pidl,
        uint sfgaoIn,
        out uint psfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(
        IntPtr pidlFolder,
        uint cidl,
        IntPtr apidl,
        uint dwFlags);

    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    private struct SHFILEOPSTRUCT32
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT64
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation32(ref SHFILEOPSTRUCT32 lpFileOp);

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation64(ref SHFILEOPSTRUCT64 lpFileOp);

    private static readonly HashSet<string> SupportedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif"
    };

    public async Task<bool> HasClipboardImageAsync(CancellationToken ct = default)
    {
        try
        {
            return await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                var content = WinClipboard.GetContent();
                if (content == null)
                    return false;

                if (content.Contains(StandardDataFormats.Bitmap))
                    return true;

                if (content.Contains(StandardDataFormats.StorageItems))
                {
                    var items = await content.GetStorageItemsAsync();
                    foreach (var item in items)
                    {
                        if (item is StorageFile file && SupportedImageExtensions.Contains(file.FileType ?? string.Empty))
                            return true;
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
                var content = WinClipboard.GetContent();
                if (content == null)
                    return null;

                if (content.Contains(StandardDataFormats.Bitmap))
                {
                    var streamRef = await content.GetBitmapAsync();
                    if (streamRef != null)
                    {
                        using var winStream = await streamRef.OpenReadAsync();
                        using var netStream = winStream.AsStreamForRead();
                        var data = await ReadBoundedClipboardStreamAsync(netStream, ct);
                        if (data is { Length: > 0 })
                            return data;
                    }
                }

                if (content.Contains(StandardDataFormats.StorageItems))
                {
                    var items = await content.GetStorageItemsAsync();
                    foreach (var item in items)
                    {
                        if (item is StorageFile file && SupportedImageExtensions.Contains(file.FileType ?? string.Empty))
                        {
                            var props = await file.GetBasicPropertiesAsync();
                            if (props.Size > MaxClipboardImageBytes)
                                continue;

                            using var netStream = await file.OpenStreamForReadAsync();
                            var data = await ReadBoundedClipboardStreamAsync(netStream, ct);
                            if (data is { Length: > 0 })
                                return data;
                        }
                    }
                }

                return null;
            });
        }
        catch
        {
            return null;
        }
    }

    private static async Task<byte[]?> ReadBoundedClipboardStreamAsync(Stream stream, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        long totalRead = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            totalRead += read;
            if (totalRead > MaxClipboardImageBytes)
                return null;

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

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
