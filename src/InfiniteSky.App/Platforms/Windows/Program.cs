using System.Diagnostics;
using System.Runtime.InteropServices;

namespace InfiniteSky.App.WinUI;

public static class Program
{
    private const string SingleInstanceMutexName = "Local\\com.infinitesky.musicorganizer.SingleInstance";
    private const string ActivateEventName = "Local\\com.infinitesky.musicorganizer.SingleInstance.Activate";

    private const uint ASFW_ANY = unchecked((uint)-1);
    private const int SW_SHOW = 5;
    private const int SW_RESTORE = 9;

    private static Mutex? _singleInstanceMutex;
    private static EventWaitHandle? _activateEvent;
    private static volatile bool _isExiting;
    private static global::Microsoft.UI.Dispatching.DispatcherQueue? _uiDispatcherQueue;

    [STAThread]
    static void Main(string[] args)
    {
        var mutex = new Mutex(initiallyOwned: true, name: SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            // Second instance: allow the existing running process to take foreground focus and signal it.
            AllowExistingInstanceForeground();
            SignalExistingInstance();
            mutex.Dispose();
            return;
        }

        _singleInstanceMutex = mutex;

        try
        {
            _activateEvent = new EventWaitHandle(
                initialState: false,
                mode: EventResetMode.AutoReset,
                name: ActivateEventName);

            StartActivationListener(_activateEvent);

            global::WinRT.ComWrappersSupport.InitializeComWrappers();
            global::Microsoft.UI.Xaml.Application.Start((p) =>
            {
                var dispatcherQueue = global::Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                _uiDispatcherQueue = dispatcherQueue;
                var context = new global::Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(dispatcherQueue);
                global::System.Threading.SynchronizationContext.SetSynchronizationContext(context);
                new App();
            });
        }
        finally
        {
            _isExiting = true;
            try { _activateEvent?.Set(); } catch { }
            try { _activateEvent?.Dispose(); } catch { }
            _activateEvent = null;

            try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
            try { _singleInstanceMutex?.Dispose(); } catch { }
            _singleInstanceMutex = null;
        }
    }

    private static void AllowExistingInstanceForeground()
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            var candidates = Process.GetProcessesByName(current.ProcessName);
            var granted = false;
            try
            {
                foreach (var proc in candidates)
                {
                    if (proc.Id != current.Id && proc.SessionId == current.SessionId)
                    {
                        AllowSetForegroundWindow((uint)proc.Id);
                        granted = true;
                        break;
                    }
                }
            }
            finally
            {
                foreach (var proc in candidates)
                {
                    proc.Dispose();
                }
            }

            if (!granted)
            {
                AllowSetForegroundWindow(ASFW_ANY);
            }
        }
        catch
        {
            AllowSetForegroundWindow(ASFW_ANY);
        }
    }

    private static void SignalExistingInstance()
    {
        // Retry briefly in case the primary instance acquired the mutex milliseconds ago
        // and hasn't finished creating the named EventWaitHandle yet.
        for (int attempt = 0; attempt < 20; attempt++)
        {
            if (EventWaitHandle.TryOpenExisting(ActivateEventName, out var activateEvent))
            {
                using (activateEvent)
                {
                    activateEvent.Set();
                }
                return;
            }

            Thread.Sleep(50);
        }
    }

    private static void StartActivationListener(EventWaitHandle activateEvent)
    {
        var listenerThread = new Thread(() =>
        {
            while (!_isExiting)
            {
                try
                {
                    if (!activateEvent.WaitOne())
                        continue;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (AbandonedMutexException)
                {
                    continue;
                }

                if (_isExiting)
                    break;

                RequestWindowFocus();
            }
        })
        {
            IsBackground = true,
            Name = "InfiniteSky.SingleInstanceActivator"
        };

        listenerThread.Start();
    }

    private static void RequestWindowFocus()
    {
        var dispatcher = _uiDispatcherQueue;
        if (dispatcher == null)
            return;

        dispatcher.TryEnqueue(FocusExistingWindow);
    }

    private static void FocusExistingWindow()
    {
        try
        {
            var mauiWindow = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault();
            if (mauiWindow?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window winUiWindow)
                return;

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(winUiWindow);
            if (hwnd != IntPtr.Zero)
            {
                if (IsIconic(hwnd))
                {
                    // Restore minimized window to its previous normal or maximized state.
                    ShowWindow(hwnd, SW_RESTORE);
                }
                else if (!IsWindowVisible(hwnd))
                {
                    ShowWindow(hwnd, SW_SHOW);
                }

                try
                {
                    var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
                    Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId)?.MoveInZOrderAtTop();
                }
                catch { }

                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
            }

            winUiWindow.Activate();
        }
        catch { }
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
