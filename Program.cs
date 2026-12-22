using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace BeijingTimeOverlay;

internal static class Program
{
    internal const int OpenSettingsMenuMessage = 0x8001;
    private const uint MenuRequestTimeout = 5000;

    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\BeijingTimeOverlay", out var createdNew);
        if (!createdNew)
        {
            if (OpenExistingSettingsMenu())
            {
                return;
            }

            // A previous process can keep the mutex while failing before it
            // creates a form. Continue with a recovery instance instead of
            // trapping the user behind an "already running" dialog.
        }

        try
        {
            ApplicationConfiguration.Initialize();
            var settings = SettingsStore.Load();
            if (StartupManager.EnsureRegistered(settings))
            {
                SettingsStore.Save(settings);
            }

            // Run without a main form: the overlay's window can be destroyed
            // with its taskbar owner when Explorer restarts, and the form
            // rebuilds itself instead of ending the message loop.
            using var clock = new ClockForm(settings, SettingsStore.Save);
            clock.Show();
            Application.Run();
        }
        catch (Exception exception)
        {
            var logPath = Path.Combine(Path.GetTempPath(), "BeijingTimeOverlay-startup-error.txt");
            try
            {
                File.WriteAllText(logPath, exception.ToString());
            }
            catch
            {
                // Preserve the visible error even if the diagnostic log cannot be written.
            }

            MessageBox.Show(
                $"北京时间浮窗启动失败。\n\n诊断日志：{logPath}\n\n{exception.Message}",
                "北京时间浮窗",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private static bool OpenExistingSettingsMenu()
    {
        // At sign-in the running instance can hold the mutex for a moment
        // before its window exists, or be rebuilding the window.
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var handle = FindClockWindow();
            if (handle != IntPtr.Zero)
            {
                // The user just started this process, so it may hand over the
                // right to take the foreground, which the menu needs in order
                // to close when the user clicks elsewhere.
                GetWindowThreadProcessId(handle, out var processId);
                AllowSetForegroundWindow(processId);

                // Toggling click-through replaces the window, and a posted
                // message would be lost with the old one. Send instead, and
                // look the window up again only if it was destroyed.
                if (SendMessageTimeout(handle, OpenSettingsMenuMessage, IntPtr.Zero, IntPtr.Zero,
                        0, MenuRequestTimeout, out _) != IntPtr.Zero || IsWindow(handle))
                {
                    return true;
                }
            }

            Thread.Sleep(100);
        }

        return false;
    }

    private static IntPtr FindClockWindow()
    {
        // An Explorer folder can carry the same title, so also require a
        // WinForms window class. Hidden clock windows are found as well.
        var window = IntPtr.Zero;
        while ((window = FindWindowEx(IntPtr.Zero, window, null, "北京时间")) != IntPtr.Zero)
        {
            var className = new StringBuilder(256);
            if (GetClassName(window, className, className.Capacity) > 0 &&
                className.ToString().StartsWith("WindowsForms", StringComparison.Ordinal))
            {
                return window;
            }
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(
        IntPtr window,
        int message,
        IntPtr wParam,
        IntPtr lParam,
        uint flags,
        uint timeout,
        out IntPtr result);
}
