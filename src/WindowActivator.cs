using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GamepadLauncherStarter
{
    public static class WindowActivator
    {
        private const int SW_SHOW = 5;
        private const int SW_MINIMIZE = 6;
        private const int SW_RESTORE = 9;
        private const int GWL_EXSTYLE = -20;
        private const long WS_EX_TOOLWINDOW = 0x00000080;
        private const uint GW_OWNER = 4;

        public static bool ShowAppWindow(AppEntry app)
        {
            if (app == null)
                return false;

            try
            {
                if (string.Equals(app.Id, AppCatalog.SteamId, StringComparison.OrdinalIgnoreCase))
                {
                    if (TryStartUri("steam://open/main"))
                    {
                        Logger.Info("Steam: отправлен запрос на показ главного окна (для URI подтверждение активности недоступно).");
                        return true;
                    }
                    Logger.Warn("Steam: не удалось отправить запрос на показ окна.");
                }

                string primary = LauncherService.ResolveProcessName(app);
                string[] names = BuildProcessNames(app, primary);
                IntPtr handle = FindBestWindow(names, true);
                if (handle != IntPtr.Zero)
                {
                    Logger.Info("Попытка показа окна: " + app.Name);
                    if (RestoreAndActivate(handle))
                    {
                        Logger.Info("Окно показано: " + app.Name);
                        return true;
                    }
                    Logger.Warn("Не удалось показать окно: " + app.Name + " (не подтверждено, что окно стало активным).");
                }
                else
                {
                    Logger.Info("Видимое окно не найдено: " + app.Name);
                }

                if (TryRestoreByRelaunch(app))
                    return true;

                Logger.Warn("Не удалось показать окно: " + app.Name);
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error("Ошибка при показе окна приложения " + app.Name, ex);
                return false;
            }
        }

        private static bool TryRestoreByRelaunch(AppEntry app)
        {
            bool isEpic = string.Equals(app.Id, AppCatalog.EpicId, StringComparison.OrdinalIgnoreCase);
            if (!app.BuiltIn && !isEpic)
                return false;

            if (!string.IsNullOrEmpty(app.ExecutablePath) && System.IO.File.Exists(app.ExecutablePath))
            {
                try
                {
                    ProcessStartInfo info = new ProcessStartInfo();
                    info.FileName = app.ExecutablePath;
                    info.Arguments = app.Arguments ?? "";
                    info.UseShellExecute = true;
                    Process.Start(info);
                    Logger.Info(app.Name + ": выполнен повторный запуск для восстановления окна.");
                    return true;
                }
                catch (Exception ex)
                {
                    Logger.Warn(app.Name + ": не удалось выполнить повторный запуск: " + ex.Message);
                }
            }

            if (isEpic)
            {
                if (TryStartUri("com.epicgames.launcher://apps"))
                {
                    Logger.Info("Epic Games: отправлен запрос com.epicgames.launcher://apps для восстановления окна.");
                    return true;
                }
                Logger.Warn("Epic Games: не удалось отправить URI для восстановления окна.");
            }

            return false;
        }

        public static bool ProcessHasVisibleWindow(int processId)
        {
            bool found = false;
            EnumWindowsProc callback = delegate(IntPtr handle, IntPtr parameter)
            {
                try
                {
                    uint pid;
                    GetWindowThreadProcessId(handle, out pid);
                    if ((int)pid != processId)
                        return true;
                    long extendedStyle = GetWindowLong(handle, GWL_EXSTYLE);
                    if ((extendedStyle & WS_EX_TOOLWINDOW) != 0)
                        return true;
                    if (GetWindow(handle, GW_OWNER) != IntPtr.Zero)
                        return true;
                    if (GetWindowTextLength(handle) <= 0)
                        return true;
                    if (!IsWindowVisible(handle))
                        return true;
                    RECT rectangle;
                    GetWindowRect(handle, out rectangle);
                    if (rectangle.Right - rectangle.Left <= 0 || rectangle.Bottom - rectangle.Top <= 0)
                        return true;
                    found = true;
                    return false;
                }
                catch
                {
                    return true;
                }
            };

            try
            {
                EnumWindows(callback, IntPtr.Zero);
                GC.KeepAlive(callback);
            }
            catch
            {
            }
            return found;
        }

        public static void ScheduleMinimize(string processName, int timeoutMs)
        {
            if (string.IsNullOrEmpty(processName))
                return;

            string[] names = SplitNames(processName);
            DateTime started = DateTime.UtcNow;
            Timer timer = null;
            timer = new Timer(delegate(object state)
            {
                try
                {
                    if ((DateTime.UtcNow - started).TotalMilliseconds > timeoutMs)
                    {
                        if (timer != null)
                            timer.Dispose();
                        return;
                    }

                    IntPtr handle = FindBestWindow(names, true);
                    if (handle != IntPtr.Zero && IsWindowVisible(handle) && !IsIconic(handle))
                    {
                        ShowWindow(handle, SW_MINIMIZE);
                        Logger.Info("Окно свёрнуто после запуска: " + processName);
                        if (timer != null)
                            timer.Dispose();
                    }
                }
                catch
                {
                    if (timer != null)
                        timer.Dispose();
                }
            }, null, 800, 500);
        }

        private static bool TryStartUri(string uri)
        {
            try
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = uri;
                info.UseShellExecute = true;
                Process.Start(info);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warn("Не удалось открыть URI " + uri + ": " + ex.Message);
                return false;
            }
        }

        private static string[] BuildProcessNames(AppEntry app, string primary)
        {
            List<string> names = new List<string>();
            AddName(names, primary);

            if (app != null)
            {
                if (string.Equals(app.Id, AppCatalog.SteamId, StringComparison.OrdinalIgnoreCase))
                {
                    AddName(names, "steam");
                    AddName(names, "steamwebhelper");
                }
                else if (string.Equals(app.Id, AppCatalog.EpicId, StringComparison.OrdinalIgnoreCase))
                {
                    AddName(names, "EpicGamesLauncher");
                }
                else if (string.Equals(app.Id, AppCatalog.DiscordId, StringComparison.OrdinalIgnoreCase))
                {
                    AddName(names, "Discord");
                    AddName(names, "DiscordPTB");
                }
            }

            if (!string.IsNullOrEmpty(app.ProcessName))
            {
                foreach (string name in SplitNames(app.ProcessName))
                    AddName(names, name);
            }

            return names.ToArray();
        }

        private static void AddName(List<string> names, string name)
        {
            if (string.IsNullOrEmpty(name))
                return;
            string cleaned = name.Trim();
            if (cleaned.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                cleaned = cleaned.Substring(0, cleaned.Length - 4);
            if (cleaned.Length == 0)
                return;
            foreach (string existing in names)
            {
                if (string.Equals(existing, cleaned, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            names.Add(cleaned);
        }

        private static string[] SplitNames(string value)
        {
            if (string.IsNullOrEmpty(value))
                return new string[0];
            string[] parts = value.Split(new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> result = new List<string>();
            foreach (string part in parts)
            {
                string trimmed = part.Trim();
                if (trimmed.Length > 0)
                    result.Add(trimmed);
            }
            return result.ToArray();
        }

        private static IntPtr FindBestWindow(string[] processNames, bool requireVisible)
        {
            if (processNames == null || processNames.Length == 0)
                return IntPtr.Zero;

            HashSet<int> processIds = new HashSet<int>();
            foreach (string name in processNames)
            {
                try
                {
                    Process[] processes = Process.GetProcessesByName(name);
                    foreach (Process process in processes)
                    {
                        try
                        {
                            processIds.Add(process.Id);
                        }
                        finally
                        {
                            process.Dispose();
                        }
                    }
                }
                catch
                {
                }
            }

            if (processIds.Count == 0)
                return IntPtr.Zero;

            IntPtr bestHandle = IntPtr.Zero;
            long bestScore = long.MinValue;

            EnumWindowsProc callback = delegate(IntPtr handle, IntPtr parameter)
            {
                try
                {
                    if (handle == IntPtr.Zero)
                        return true;

                    uint processId;
                    GetWindowThreadProcessId(handle, out processId);
                    if (!processIds.Contains((int)processId))
                        return true;

                    long extendedStyle = GetWindowLong(handle, GWL_EXSTYLE);
                    if ((extendedStyle & WS_EX_TOOLWINDOW) != 0)
                        return true;

                    if (GetWindow(handle, GW_OWNER) != IntPtr.Zero)
                        return true;

                    int titleLength = GetWindowTextLength(handle);
                    if (titleLength <= 0)
                        return true;

                    RECT rectangle;
                    GetWindowRect(handle, out rectangle);
                    long width = Math.Max(0, rectangle.Right - rectangle.Left);
                    long height = Math.Max(0, rectangle.Bottom - rectangle.Top);
                    if (width <= 0 || height <= 0)
                        return true;

                    bool visible = IsWindowVisible(handle);
                    if (requireVisible && !visible)
                        return true;
                    bool iconic = IsIconic(handle);

                    long score = width * height + 10000;
                    if (!iconic)
                        score += 100000;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestHandle = handle;
                    }
                }
                catch
                {
                }
                return true;
            };

            try
            {
                EnumWindows(callback, IntPtr.Zero);
                GC.KeepAlive(callback);
            }
            catch
            {
            }

            return bestHandle;
        }

        private static bool RestoreAndActivate(IntPtr handle)
        {
            try
            {
                if (IsIconic(handle))
                    ShowWindow(handle, SW_RESTORE);
                else
                    ShowWindow(handle, SW_SHOW);

                IntPtr foreground = GetForegroundWindow();
                uint foregroundThread = 0;
                uint currentThread = GetCurrentThreadId();
                if (foreground != IntPtr.Zero)
                {
                    uint foregroundProcessId;
                    foregroundThread = GetWindowThreadProcessId(foreground, out foregroundProcessId);
                }

                bool attached = false;
                if (foregroundThread != 0 && foregroundThread != currentThread)
                    attached = AttachThreadInput(foregroundThread, currentThread, true);

                try
                {
                    BringWindowToTop(handle);
                    SetForegroundWindow(handle);
                    SwitchToThisWindow(handle, true);
                    SetForegroundWindow(handle);
                }
                finally
                {
                    if (attached)
                        AttachThreadInput(foregroundThread, currentThread, false);
                }

                if (!IsWindowVisible(handle))
                    return false;

                IntPtr active = GetForegroundWindow();
                if (active == IntPtr.Zero)
                    return false;
                if (active == handle)
                    return true;

                uint activePid;
                uint targetPid;
                GetWindowThreadProcessId(active, out activePid);
                GetWindowThreadProcessId(handle, out targetPid);
                return activePid != 0 && activePid == targetPid;
            }
            catch (Exception ex)
            {
                Logger.Warn("Не удалось активировать окно: " + ex.Message);
                return false;
            }
        }

        private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr handle, int command);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern void SwitchToThisWindow(IntPtr handle, bool unknown);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr handle, int index);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr handle, out RECT rectangle);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr handle, uint command);

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint attach, uint attachTo, bool doAttach);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
    }
}
