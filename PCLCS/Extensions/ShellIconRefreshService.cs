using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace PCLCS;

/// <summary>
/// 强制刷新 Windows 资源管理器、桌面快捷方式 (.lnk) 与任务栏图标缓存服务：
/// 解决覆盖更新或同名替换 EXE 后 Windows 仍显示旧图标缓存（iconcache_*.db）的问题。
/// </summary>
public static class ShellIconRefreshService {

    private const int SHCNE_UPDATEITEM = 0x00002000;
    private const int SHCNE_UPDATEDIR = 0x00001000;
    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;
    private const uint SHCNF_PATHW = 0x0005;
    private const uint SHCNF_FLUSHNOWAIT = 0x2000;

    private const uint WM_SETICON = 0x0080;
    private static readonly IntPtr ICON_SMALL = new(0);
    private static readonly IntPtr ICON_BIG = new(1);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, string? dwItem1, IntPtr dwItem2);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    private static Icon? _cachedAppIcon;

    /// <summary>
    /// 强制把当前进程主窗口的 Win32 大/小图标句柄设为新 EXE 的内嵌图标，确保任务栏与 Alt+Tab 立即生效。
    /// </summary>
    public static void ApplyWindowTaskbarIcon(IntPtr hwnd, string currentExePath) {
        try {
            if (hwnd == IntPtr.Zero || !File.Exists(currentExePath)) return;
            _cachedAppIcon ??= Icon.ExtractAssociatedIcon(currentExePath);
            if (_cachedAppIcon is not null) {
                SendMessage(hwnd, WM_SETICON, ICON_BIG, _cachedAppIcon.Handle);
                SendMessage(hwnd, WM_SETICON, ICON_SMALL, _cachedAppIcon.Handle);
            }
        } catch { }
    }

    /// <summary>
    /// 刷新当前 EXE、指向当前 EXE 的桌面/开始菜单快捷方式图标与名称，并通知 Windows Shell 刷新图标缓存。
    /// </summary>
    public static void RefreshShellAndDesktopIcons(string currentExePath, bool forceIe4uinit = false, string? migratedFromExePath = null) {
        try {
            if (string.IsNullOrWhiteSpace(currentExePath) || !File.Exists(currentExePath)) return;
            string fullExe = Path.GetFullPath(currentExePath);
            string? exeDir = Path.GetDirectoryName(fullExe);

            // 1. 扫描桌面与开始菜单中指向本 EXE 的快捷方式 (.lnk)，刷新其 IconLocation（若旧快捷方式名为 PCL/Plain Craft/STARSHINE Launcher 则同步更名为 SHL）
            string[] shortcutFolders = {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs)
            };
            foreach (string folder in shortcutFolders) {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;
                RefreshShortcutsInFolder(folder, fullExe, string.IsNullOrWhiteSpace(migratedFromExePath) ? null : Path.GetFullPath(migratedFromExePath!));
            }

            // 2. 通知 Explorer 更新当前 EXE 及其所在目录与桌面
            SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSHNOWAIT, fullExe, IntPtr.Zero);
            if (!string.IsNullOrEmpty(exeDir)) {
                SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW | SHCNF_FLUSHNOWAIT, exeDir, IntPtr.Zero);
            }
            string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (!string.IsNullOrEmpty(desktopDir) && Directory.Exists(desktopDir)) {
                SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW | SHCNF_FLUSHNOWAIT, desktopDir, IntPtr.Zero);
            }
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST | SHCNF_FLUSHNOWAIT, IntPtr.Zero, IntPtr.Zero);

            // 3. 调用系统内置 ie4uinit.exe 触发 Windows 10/11 桌面图标缓存重载（每个版本首次启动或覆盖更新后触发一次）
            string markerDir = Path.Combine(exeDir ?? AppDomain.CurrentDomain.BaseDirectory, "PCL");
            string markerFile = Path.Combine(markerDir, ".shl_icon_refreshed_" + GitHubUpdateService.CurrentEnhancedVersion);
            if (forceIe4uinit || !File.Exists(markerFile)) {
                Directory.CreateDirectory(markerDir);
                File.WriteAllText(markerFile, DateTime.Now.ToString("O"));
                TryRunIe4uinit();
            }
        } catch { }
    }

    private static void RefreshShortcutsInFolder(string folder, string fullExe, string? migratedFromFullExe) {
        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return;
        object? shell = Activator.CreateInstance(shellType);
        if (shell is null) return;

        foreach (string lnkPath in Directory.GetFiles(folder, "*.lnk")) {
            try {
                object? shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { lnkPath });
                if (shortcut is null) continue;
                Type scType = shortcut.GetType();
                string? target = scType.InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null) as string;
                if (string.IsNullOrWhiteSpace(target)) continue;

                string fullTarget = Path.GetFullPath(target!);
                bool matchesCurrent = string.Equals(fullTarget, fullExe, StringComparison.OrdinalIgnoreCase);
                bool matchesMigrated = !string.IsNullOrEmpty(migratedFromFullExe) &&
                                       string.Equals(fullTarget, migratedFromFullExe, StringComparison.OrdinalIgnoreCase);
                if (!matchesCurrent && !matchesMigrated) {
                    continue;
                }

                // 该快捷方式指向当前（或刚更名迁移前的）SHL，同步 TargetPath、图标位置与描述
                if (matchesMigrated) {
                    scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { fullExe });
                }
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { fullExe + ",0" });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "SHL" });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);

                string finalLnkPath = lnkPath;
                string baseName = Path.GetFileNameWithoutExtension(lnkPath);
                if (baseName.IndexOf("Plain Craft", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    baseName.IndexOf("Plain.Craft", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    baseName.IndexOf("STARSHINE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    baseName.Equals("PCL", StringComparison.OrdinalIgnoreCase) ||
                    baseName.Equals("PCL2", StringComparison.OrdinalIgnoreCase)) {
                    string renamedPath = Path.Combine(folder, "SHL.lnk");
                    if (!File.Exists(renamedPath)) {
                        File.Move(lnkPath, renamedPath);
                        finalLnkPath = renamedPath;
                    }
                }

                File.SetLastWriteTimeUtc(finalLnkPath, DateTime.UtcNow);
                SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSHNOWAIT, finalLnkPath, IntPtr.Zero);
            } catch { }
        }
    }

    private static void TryRunIe4uinit() {
        try {
            string sys32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string ie4 = Path.Combine(sys32, "ie4uinit.exe");
            if (!File.Exists(ie4)) return;
            Process.Start(new ProcessStartInfo {
                FileName = ie4,
                Arguments = "-show",
                UseShellExecute = false,
                CreateNoWindow = true
            });
        } catch { }
    }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

        /// <summary>
        /// 为主窗口启用 Windows 11 原生圆角、沉浸式深色模式与 Mica 材质，在 Windows 10 上自动静默降级。
        /// </summary>
        public static bool ApplyNativeWindowBackdrop(IntPtr hwnd, bool isDark, bool reduceTransparency)
        {
            if (hwnd == IntPtr.Zero) return false;
            bool micaApplied = false;
            try
            {
                int darkVal = isDark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, 20, ref darkVal, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(hwnd, 19, ref darkVal, sizeof(int));
                }
            }
            catch { }
            try
            {
                // DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2
                int cornerPref = 2;
                DwmSetWindowAttribute(hwnd, 33, ref cornerPref, sizeof(int));
            }
            catch { }
            try
            {
                // Windows 11 22H2+ (Build >= 22621) DWMWA_SYSTEMBACKDROP_TYPE = 38: 2 = Mica, 1 = None
                if (Environment.OSVersion.Version.Build >= 22621)
                {
                    int backdrop = reduceTransparency ? 1 : 2;
                    if (DwmSetWindowAttribute(hwnd, 38, ref backdrop, sizeof(int)) == 0 && !reduceTransparency)
                    {
                        micaApplied = true;
                    }
                }
            }
            catch { }
            return micaApplied;
        }

}
