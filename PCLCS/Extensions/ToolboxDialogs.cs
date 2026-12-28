using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace PCLCS;

/// <summary>
/// 轻量原生 WPF 交互窗口集合：存档与数据包管理、截图库、Mod 升级兼容性预检、AI 崩溃分析结果展示。
/// </summary>
public static class ToolboxDialogs {

    public static void ShowWorldManager(Window? owner, string instanceName, string instanceIndiePath, string backupRootDir) {
        var win = CreateBaseWindow(owner, $"存档与数据包管理 - {instanceName}", 820, 520);
        var root = new DockPanel { Margin = new Thickness(16) };

        var topBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        var btnRefresh = MakeBtn("刷新列表");
        var btnRestore = MakeBtn("从备份恢复 (.zip)");
        var btnOpenSaves = MakeBtn("打开 saves 目录");
        topBar.Children.Add(btnRefresh);
        topBar.Children.Add(btnRestore);
        topBar.Children.Add(btnOpenSaves);
        DockPanel.SetDock(topBar, Dock.Top);
        root.Children.Add(topBar);

        var statusBar = new TextBlock { Margin = new Thickness(0, 8, 0, 0), Foreground = Brushes.DimGray };
        DockPanel.SetDock(statusBar, Dock.Bottom);
        root.Children.Add(statusBar);

        var listBox = new ListBox { BorderThickness = new Thickness(1), BorderBrush = Brushes.LightGray };
        root.Children.Add(listBox);

        void Reload() {
            listBox.Items.Clear();
            var worlds = WorldAndScreenshotService.ScanWorlds(instanceIndiePath);
            statusBar.Text = $"共找到 {worlds.Count} 个存档（总计 {WorldAndScreenshotService.FormatBytes(worlds.Sum(w => w.SizeBytes))}）";
            if (worlds.Count == 0) {
                listBox.Items.Add(new TextBlock { Text = "当前实例暂无存档。", Margin = new Thickness(12), Foreground = Brushes.Gray });
                return;
            }
            foreach (var w in worlds) {
                var card = new Border {
                    BorderBrush = new SolidColorBrush(Color.FromRgb(230, 230, 230)),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(8)
                };
                var row = new DockPanel();
                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var bSeed = MakeBtn("复制种子");
                bSeed.IsEnabled = !string.IsNullOrEmpty(w.SeedText);
                bSeed.Click += (_, _) => {
                    Clipboard.SetText(w.SeedText);
                    statusBar.Text = $"已复制存档「{w.WorldName}」种子：{w.SeedText}";
                };
                var bBackup = MakeBtn("一键备份");
                bBackup.Click += (_, _) => {
                    try {
                        string zip = WorldAndScreenshotService.BackupWorld(w, backupRootDir);
                        statusBar.Text = $"备份成功：{zip}";
                        MessageBox.Show(win, $"存档已备份至：\n{zip}", "备份完成", MessageBoxButton.OK, MessageBoxImage.Information);
                    } catch (Exception ex) {
                        MessageBox.Show(win, $"备份失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                };
                var bDp = MakeBtn($"数据包 ({w.DataPackCount})");
                bDp.Click += (_, _) => {
                    ShowDataPackManager(win, w);
                    Reload();
                };
                var bOpen = MakeBtn("打开");
                bOpen.Click += (_, _) => Process.Start("explorer.exe", w.FullPath);

                actions.Children.Add(bSeed);
                actions.Children.Add(bBackup);
                actions.Children.Add(bDp);
                actions.Children.Add(bOpen);
                DockPanel.SetDock(actions, Dock.Right);
                row.Children.Add(actions);

                var infoStack = new StackPanel();
                infoStack.Children.Add(new TextBlock {
                    Text = $"{w.WorldName}  [{w.GameMode}]  {(string.IsNullOrEmpty(w.VersionName) ? "" : $"MC {w.VersionName}")}",
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 14
                });
                infoStack.Children.Add(new TextBlock {
                    Text = $"目录：{w.FolderName} | 大小：{w.SizeDisplay} | 上次游玩：{w.LastPlayed:yyyy-MM-dd HH:mm}" +
                           (string.IsNullOrEmpty(w.SeedText) ? "" : $" | 种子：{w.SeedText}"),
                    Foreground = Brushes.Gray,
                    FontSize = 12,
                    Margin = new Thickness(0, 3, 0, 0)
                });
                row.Children.Add(infoStack);
                card.Child = row;
                listBox.Items.Add(card);
            }
        }

        btnRefresh.Click += (_, _) => Reload();
        btnOpenSaves.Click += (_, _) => {
            string s = Path.Combine(instanceIndiePath, "saves");
            Directory.CreateDirectory(s);
            Process.Start("explorer.exe", s);
        };
        btnRestore.Click += (_, _) => {
            var dlg = new OpenFileDialog {
                Title = "选择存档备份 (.zip)",
                Filter = "存档备份 (*.zip)|*.zip",
                InitialDirectory = Directory.Exists(backupRootDir) ? backupRootDir : ""
            };
            if (dlg.ShowDialog(win) == true) {
                try {
                    string target = WorldAndScreenshotService.RestoreWorldBackup(dlg.FileName, instanceIndiePath);
                    Reload();
                    statusBar.Text = $"已恢复备份至：{target}";
                    MessageBox.Show(win, $"存档备份已恢复至：\n{target}", "恢复成功", MessageBoxButton.OK, MessageBoxImage.Information);
                } catch (Exception ex) {
                    MessageBox.Show(win, $"恢复失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        };

        win.Content = root;
        Reload();
        win.ShowDialog();
    }

    private static void ShowDataPackManager(Window owner, WorldAndScreenshotService.WorldInfo world) {
        var win = CreateBaseWindow(owner, $"数据包管理 - {world.WorldName}", 600, 420);
        var root = new DockPanel { Margin = new Thickness(14) };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var btnOpen = MakeBtn("打开 datapacks 目录");
        btnOpen.Click += (_, _) => {
            string dp = Path.Combine(world.FullPath, "datapacks");
            Directory.CreateDirectory(dp);
            Process.Start("explorer.exe", dp);
        };
        top.Children.Add(btnOpen);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var listBox = new ListBox();
        root.Children.Add(listBox);

        void Reload() {
            listBox.Items.Clear();
            var dps = WorldAndScreenshotService.ListDataPacks(world.FullPath);
            if (dps.Count == 0) {
                listBox.Items.Add(new TextBlock { Text = "该存档暂无数据包。", Margin = new Thickness(10), Foreground = Brushes.Gray });
                return;
            }
            foreach (var dp in dps) {
                var row = new DockPanel { Margin = new Thickness(4) };
                var btnToggle = MakeBtn(dp.IsEnabled ? "禁用" : "启用");
                btnToggle.Click += (_, _) => {
                    try {
                        WorldAndScreenshotService.ToggleDataPack(dp);
                        Reload();
                    } catch (Exception ex) {
                        MessageBox.Show(win, $"切换失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                };
                DockPanel.SetDock(btnToggle, Dock.Right);
                row.Children.Add(btnToggle);
                row.Children.Add(new TextBlock {
                    Text = $"[{dp.StatusDisplay}] {dp.Name}",
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = dp.IsEnabled ? Brushes.Black : Brushes.Gray
                });
                listBox.Items.Add(row);
            }
        }

        win.Content = root;
        Reload();
        win.ShowDialog();
    }

    public static void ShowScreenshotManager(Window? owner, string instanceName, string instanceIndiePath) {
        var win = CreateBaseWindow(owner, $"截图库管理 - {instanceName}", 860, 560);
        var root = new DockPanel { Margin = new Thickness(16) };

        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        var btnRefresh = MakeBtn("刷新");
        var btnOpenDir = MakeBtn("打开 screenshots 目录");
        top.Children.Add(btnRefresh);
        top.Children.Add(btnOpenDir);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var status = new TextBlock { Margin = new Thickness(0, 8, 0, 0), Foreground = Brushes.DimGray };
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var wrap = new WrapPanel();
        scroll.Content = wrap;
        root.Children.Add(scroll);

        void Reload() {
            wrap.Children.Clear();
            var shots = WorldAndScreenshotService.ScanScreenshots(instanceIndiePath);
            status.Text = $"共 {shots.Count} 张截图（总计 {WorldAndScreenshotService.FormatBytes(shots.Sum(s => s.SizeBytes))}）";
            if (shots.Count == 0) {
                wrap.Children.Add(new TextBlock { Text = "当前实例暂无截图。", Margin = new Thickness(12), Foreground = Brushes.Gray });
                return;
            }
            foreach (var s in shots) {
                var card = new Border {
                    Width = 245,
                    Margin = new Thickness(6),
                    Padding = new Thickness(8),
                    BorderBrush = Brushes.LightGray,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Background = Brushes.White
                };
                var sp = new StackPanel();
                try {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 230;
                    bmp.UriSource = new Uri(s.FullPath);
                    bmp.EndInit();
                    bmp.Freeze();
                    sp.Children.Add(new Image { Source = bmp, Height = 128, Stretch = Stretch.UniformToFill });
                } catch {
                    sp.Children.Add(new TextBlock { Text = "[无法预览]", Height = 128, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center });
                }

                sp.Children.Add(new TextBlock {
                    Text = s.FileName,
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 6, 0, 2),
                    ToolTip = s.FileName
                });
                sp.Children.Add(new TextBlock {
                    Text = $"{s.CreatedTime:yyyy-MM-dd HH:mm} | {s.SizeDisplay}",
                    FontSize = 11,
                    Foreground = Brushes.Gray
                });

                var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                var bCopy = MakeBtn("复制图片");
                bCopy.Click += (_, _) => {
                    try {
                        var fullBmp = new BitmapImage();
                        fullBmp.BeginInit();
                        fullBmp.CacheOption = BitmapCacheOption.OnLoad;
                        fullBmp.UriSource = new Uri(s.FullPath);
                        fullBmp.EndInit();
                        fullBmp.Freeze();
                        Clipboard.SetImage(fullBmp);
                        status.Text = $"已复制截图到剪贴板：{s.FileName}";
                    } catch (Exception ex) {
                        status.Text = $"复制失败：{ex.Message}";
                    }
                };
                var bOpen = MakeBtn("查看");
                bOpen.Click += (_, _) => Process.Start(new ProcessStartInfo(s.FullPath) { UseShellExecute = true });
                var bDel = MakeBtn("删除");
                bDel.Click += (_, _) => {
                    if (MessageBox.Show(win, $"确定删除截图 {s.FileName} 吗？", "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes) {
                        try {
                            File.Delete(s.FullPath);
                            Reload();
                        } catch (Exception ex) {
                            MessageBox.Show(win, $"删除失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                    }
                };
                btns.Children.Add(bCopy);
                btns.Children.Add(bOpen);
                btns.Children.Add(bDel);
                sp.Children.Add(btns);
                card.Child = sp;
                wrap.Children.Add(card);
            }
        }

        btnRefresh.Click += (_, _) => Reload();
        btnOpenDir.Click += (_, _) => {
            string d = Path.Combine(instanceIndiePath, "screenshots");
            Directory.CreateDirectory(d);
            Process.Start("explorer.exe", d);
        };

        win.Content = root;
        Reload();
        win.ShowDialog();
    }

    public static void ShowModUpgradeDialog(Window? owner, string instanceName, string instanceIndiePath, string defaultMcVersion, string defaultLoader) {
        var win = CreateBaseWindow(owner, $"Mod 升级兼容性预检 - {instanceName}", 780, 520);
        var root = new DockPanel { Margin = new Thickness(16) };

        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        top.Children.Add(new TextBlock { Text = "目标 MC 版本：", VerticalAlignment = VerticalAlignment.Center });
        var tbVer = new TextBox { Width = 110, Text = defaultMcVersion, Margin = new Thickness(4, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center };
        top.Children.Add(tbVer);
        top.Children.Add(new TextBlock { Text = "目标加载器：", VerticalAlignment = VerticalAlignment.Center });
        var cbLoader = new ComboBox { Width = 120, Margin = new Thickness(4, 0, 12, 0) };
        foreach (string l in new[] { "fabric", "neoforge", "forge", "quilt" }) cbLoader.Items.Add(l);
        cbLoader.SelectedItem = string.IsNullOrWhiteSpace(defaultLoader) ? "fabric" : defaultLoader.ToLowerInvariant();
        if (cbLoader.SelectedIndex < 0) cbLoader.SelectedIndex = 0;
        top.Children.Add(cbLoader);

        var btnScan = MakeBtn("开始预检");
        var btnApply = MakeBtn("一键升级并禁用不兼容 Mod");
        btnApply.IsEnabled = false;
        top.Children.Add(btnScan);
        top.Children.Add(btnApply);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var status = new TextBlock { Text = "点击「开始预检」通过 Modrinth 哈希接口批量检测当前实例的 Mod 兼容性。", Margin = new Thickness(0, 8, 0, 0), Foreground = Brushes.DimGray };
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);

        var listBox = new ListBox();
        root.Children.Add(listBox);

        ModUpgradeChecker.ModUpgradeReport? lastReport = null;

        btnScan.Click += async (_, _) => {
            btnScan.IsEnabled = false;
            btnApply.IsEnabled = false;
            listBox.Items.Clear();
            try {
                var prog = new Progress<string>(msg => status.Text = msg);
                lastReport = await ModUpgradeChecker.CheckModsAsync(
                    instanceIndiePath,
                    tbVer.Text.Trim(),
                    cbLoader.SelectedItem?.ToString() ?? "fabric",
                    prog);
                status.Text = $"检测完成：可升级 {lastReport.UpgradableCount} | 已兼容 {lastReport.UpToDateCount} | 不兼容 {lastReport.IncompatibleCount} | 未识别 {lastReport.UnknownCount}";
                foreach (var item in lastReport.Items) {
                    var brush = item.Status switch {
                        ModUpgradeChecker.ModCompatStatus.Upgradable => Brushes.DarkGreen,
                        ModUpgradeChecker.ModCompatStatus.UpToDate => Brushes.SteelBlue,
                        ModUpgradeChecker.ModCompatStatus.Incompatible => Brushes.Firebrick,
                        _ => Brushes.Gray
                    };
                    listBox.Items.Add(new TextBlock {
                        Text = $"[{item.StatusText}]  {item.FileName}",
                        Foreground = brush,
                        Margin = new Thickness(4, 2, 4, 2)
                    });
                }
                btnApply.IsEnabled = lastReport.UpgradableCount > 0 || lastReport.IncompatibleCount > 0;
            } catch (Exception ex) {
                status.Text = $"预检失败：{ex.Message}";
            } finally {
                btnScan.IsEnabled = true;
            }
        };

        btnApply.Click += async (_, _) => {
            if (lastReport is null) return;
            if (MessageBox.Show(win,
                $"即将下载升级 {lastReport.UpgradableCount} 个 Mod，并将 {lastReport.IncompatibleCount} 个不兼容 Mod 重命名为 .disabled。\n是否继续？",
                "确认执行", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            btnScan.IsEnabled = false;
            btnApply.IsEnabled = false;
            try {
                var prog = new Progress<string>(msg => status.Text = msg);
                var (upgraded, disabled, errors) = await ModUpgradeChecker.ApplyUpgradePlanAsync(lastReport, true, true, prog);
                string summary = $"执行完成：已升级 {upgraded} 个，已禁用 {disabled} 个。";
                if (errors.Count > 0) summary += "\n部分异常：\n" + string.Join("\n", errors.Take(5));
                status.Text = summary;
                MessageBox.Show(win, summary, "Mod 升级处理完成", MessageBoxButton.OK, MessageBoxImage.Information);
            } catch (Exception ex) {
                MessageBox.Show(win, $"执行失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            } finally {
                btnScan.IsEnabled = true;
            }
        };

        win.Content = root;
        win.ShowDialog();
    }

    public static void ShowTextReportDialog(Window? owner, string title, string content) {
        var win = CreateBaseWindow(owner, title, 720, 480);
        var root = new DockPanel { Margin = new Thickness(14) };
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var btnCopy = MakeBtn("复制全文");
        btnCopy.Click += (_, _) => {
            Clipboard.SetText(content);
            btnCopy.Content = "已复制";
        };
        var btnClose = MakeBtn("关闭");
        btnClose.Click += (_, _) => win.Close();
        bottom.Children.Add(btnCopy);
        bottom.Children.Add(btnClose);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var tb = new TextBox {
            Text = content,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            FontSize = 13,
            Padding = new Thickness(8)
        };
        root.Children.Add(tb);
        win.Content = root;
        win.ShowDialog();
    }


    public static bool ShowLauncherImporterDialog(Window? owner, string mcFolder, string currentBaseDir) {
        bool importedAny = false;
        var win = CreateBaseWindow(owner, "多启动器实例导入与原版 PCL 互通", 780, 520);
        var root = new DockPanel { Margin = new Thickness(16) };

        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        var btnAutoScan = MakeBtn("自动扫描本机启动器");
        var btnPickFolder = MakeBtn("手动选择外部实例目录 (HMCL/MultiMC)");
        var btnImportMrpack = MakeBtn("导入 .mrpack 整合包");
        var btnSyncOfficial = MakeBtn("同步原版 PCL 目录");
        var btnInteropStatus = MakeBtn("检查原版互通状态");
        var btnBackupReg = MakeBtn("备份 PCL 注册表 (.reg)");
        var btnFullMigrate = MakeBtn("全盘自动迁移向导");
        top.Children.Add(btnAutoScan);
        top.Children.Add(btnPickFolder);
        top.Children.Add(btnImportMrpack);
        top.Children.Add(btnSyncOfficial);
        top.Children.Add(btnInteropStatus);
        top.Children.Add(btnBackupReg);
        top.Children.Add(btnFullMigrate);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var status = new TextBlock {
            Text = "本版本已默认共享原版 PCL 注册表数据（HKEY_CURRENT_USER\\Software\\PCL），与原版无缝互通。下方可将 Axolotl / Modrinth / Prism / MultiMC / HMCL 实例导入当前 PCL。",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = Brushes.DimGray
        };
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);

        var listBox = new ListBox();
        root.Children.Add(listBox);

        void RenderList(List<LauncherImporterService.ExternalInstance> items) {
            listBox.Items.Clear();
            if (items.Count == 0) {
                listBox.Items.Add(new TextBlock { Text = "未检测到外部启动器实例，可点击上方按钮手动选择目录或 .mrpack 文件。", Margin = new Thickness(10), Foreground = Brushes.Gray });
                return;
            }
            foreach (var item in items) {
                var row = new DockPanel { Margin = new Thickness(4) };
                var btnImp = MakeBtn("导入到当前 PCL");
                btnImp.Click += (_, _) => {
                    try {
                        string dest = LauncherImporterService.ImportInstanceToPcl(item, mcFolder);
                        importedAny = true;
                        status.Text = $"导入成功：{dest}";
                        MessageBox.Show(win, $"已导入实例「{item.Name}」至：\n{dest}\n\n若源实例不含启动器核心 json，请在 PCL「修改版本」补全对应 MC 与加载器版本。", "导入完成", MessageBoxButton.OK, MessageBoxImage.Information);
                    } catch (Exception ex) {
                        MessageBox.Show(win, $"导入失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                };
                DockPanel.SetDock(btnImp, Dock.Right);
                row.Children.Add(btnImp);

                var info = new StackPanel();
                info.Children.Add(new TextBlock { Text = item.DisplaySummary, FontWeight = FontWeights.SemiBold });
                info.Children.Add(new TextBlock { Text = item.SourceGameDir, FontSize = 11, Foreground = Brushes.Gray });
                row.Children.Add(info);
                listBox.Items.Add(row);
            }
        }

        btnAutoScan.Click += (_, _) => {
            var items = LauncherImporterService.AutoDiscoverInstances();
            RenderList(items);
            status.Text = $"自动扫描完成：发现 {items.Count} 个外部启动器实例。";
        };

        btnPickFolder.Click += (_, _) => {
            var dlg = new OpenFileDialog {
                Title = "进入目标实例目录或 .minecraft 目录并任选一个文件（或直接选 hmclversion.cfg / instance.cfg）",
                Filter = "所有文件 (*.*)|*.*",
                CheckFileExists = false,
                FileName = "选择此文件夹"
            };
            if (dlg.ShowDialog(win) == true) {
                string? dir = Path.GetDirectoryName(dlg.FileName);
                if (!string.IsNullOrEmpty(dir)) {
                    var items = LauncherImporterService.DiscoverFromFolder(dir!);
                    RenderList(items);
                    status.Text = $"从所选目录识别到 {items.Count} 个实例。";
                }
            }
        };

        btnImportMrpack.Click += (_, _) => {
            var dlg = new OpenFileDialog {
                Title = "选择 Modrinth 整合包 (.mrpack)",
                Filter = "Modrinth 整合包 (*.mrpack)|*.mrpack"
            };
            if (dlg.ShowDialog(win) == true) {
                try {
                    var (dest, summary) = LauncherImporterService.ImportMrpackFile(dlg.FileName, mcFolder);
                    importedAny = true;
                    status.Text = $"已导入 .mrpack 至：{dest}";
                    MessageBox.Show(win, summary, "整合包导入完成", MessageBoxButton.OK, MessageBoxImage.Information);
                } catch (Exception ex) {
                    MessageBox.Show(win, $"导入 .mrpack 失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        };

        btnSyncOfficial.Click += (_, _) => {
            string? detected = LauncherImporterService.AutoDetectOfficialPclDir(currentBaseDir);
            if (detected is not null) {
                var res = MessageBox.Show(
                    win,
                    $"已自动检测到原版 PCL 数据目录：\n{detected}\n\n是否立即将其中的 Setup.ini、Custom.xaml、Pictures、Musics 等同步到当前启动器目录？\n（选「否」可手动选择其它原版 PCL 目录）",
                    "自动发现原版 PCL 数据目录",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);
                if (res == MessageBoxResult.Cancel) return;
                if (res == MessageBoxResult.Yes) {
                    try {
                        string msg = LauncherImporterService.ImportOfficialPclFolderData(detected, currentBaseDir);
                        status.Text = msg;
                        MessageBox.Show(win, msg, "原版 PCL 数据互通", MessageBoxButton.OK, MessageBoxImage.Information);
                    } catch (Exception ex) {
                        MessageBox.Show(win, $"同步失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    return;
                }
            }
            var dlg = new OpenFileDialog {
                Title = "选择原版 Plain Craft Launcher 2.exe（用于复制其同目录 PCL 配置/背景/音乐）",
                Filter = "原版 PCL 可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*"
            };
            if (dlg.ShowDialog(win) == true) {
                try {
                    string msg = LauncherImporterService.ImportOfficialPclFolderData(dlg.FileName, currentBaseDir);
                    status.Text = msg;
                    MessageBox.Show(win, msg, "原版 PCL 数据互通", MessageBoxButton.OK, MessageBoxImage.Information);
                } catch (Exception ex) {
                    MessageBox.Show(win, $"同步失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        };

        btnInteropStatus.Click += (_, _) => {
            string report = LauncherImporterService.GetOfficialPclInteropSummary(currentBaseDir);
            ShowTextReportDialog(win, "原版 PCL 三大位置互通状态", report);
        };

        btnBackupReg.Click += (_, _) => {
            var dlg = new SaveFileDialog {
                Title = "导出原版 PCL 注册表备份（HKCU\\Software\\PCL）",
                Filter = "注册表文件 (*.reg)|*.reg",
                FileName = $"PCL_Registry_Backup_{DateTime.Now:yyyyMMdd_HHmmss}.reg"
            };
            if (dlg.ShowDialog(win) == true) {
                try {
                    string path = LauncherImporterService.ExportOfficialPclRegistryBackup(dlg.FileName);
                    status.Text = $"已备份注册表至：{path}";
                    MessageBox.Show(win, $"已成功导出 HKCU\\Software\\PCL 备份至：\n{path}", "注册表备份完成", MessageBoxButton.OK, MessageBoxImage.Information);
                } catch (Exception ex) {
                    MessageBox.Show(win, $"备份失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        };

        btnFullMigrate.Click += (_, _) => {
            var scan = AutoMigrationService.BroadScan(currentBaseDir);
            if (ShowAutoMigrationDialog(win, scan, currentBaseDir)) {
                importedAny = true;
                status.Text = "全盘自动迁移已完成！";
            }
        };

        win.Content = root;
        RenderList(LauncherImporterService.AutoDiscoverInstances());
        win.ShowDialog();
        return importedAny;
    }

    public static bool ShowAutoMigrationDialog(Window? owner, AutoMigrationService.ScanResult scan, string currentBaseDir) {
        bool migrated = false;
        var win = CreateBaseWindow(owner, "首次启动自动扫描与完整迁移向导", 780, 600);
        var root = new DockPanel { Margin = new Thickness(16) };

        var header = new TextBlock {
            Text = "已自动放宽路径扫描本机所有磁盘与用户目录，检测到以下原版 PCL2 数据位置（默认全选，点击「一键完成全部迁移」即可无缝接管）：",
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 10)
        };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var bottomBar = new StackPanel {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var btnRescan = MakeBtn("重新全盘扫描");
        var btnSkip = MakeBtn("跳过（不再自动弹出）");
        var btnRun = MakeBtn("一键完成全部迁移");
        btnRun.FontWeight = FontWeights.Bold;
        bottomBar.Children.Add(btnRescan);
        bottomBar.Children.Add(btnSkip);
        bottomBar.Children.Add(btnRun);
        DockPanel.SetDock(bottomBar, Dock.Bottom);
        root.Children.Add(bottomBar);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var body = new StackPanel();
        scroll.Content = body;
        root.Children.Add(scroll);

        var chkPclDir = new CheckBox { IsChecked = true, Margin = new Thickness(0, 4, 0, 4), FontWeight = FontWeights.SemiBold };
        var comboPclDir = new ComboBox { Margin = new Thickness(22, 0, 0, 6) };
        var txtPclDetail = new TextBlock { Margin = new Thickness(22, 0, 0, 10), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap };

        var chkAppData = new CheckBox { IsChecked = true, Margin = new Thickness(0, 4, 0, 4), FontWeight = FontWeights.SemiBold };
        var txtAppDataDetail = new TextBlock { Margin = new Thickness(22, 0, 0, 10), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap };

        var chkRegistryAndMc = new CheckBox { IsChecked = true, Margin = new Thickness(0, 4, 0, 4), FontWeight = FontWeights.SemiBold };
        var chkCleanDeadMc = new CheckBox { IsChecked = true, Content = "同时清理注册表中已不存在的失效游戏目录", Margin = new Thickness(22, 0, 0, 4) };
        var txtMcDetail = new TextBlock { Margin = new Thickness(22, 0, 0, 10), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap };

        var chkJava = new CheckBox { IsChecked = true, Margin = new Thickness(0, 4, 0, 4), FontWeight = FontWeights.SemiBold };
        var txtJavaDetail = new TextBlock { Margin = new Thickness(22, 0, 0, 10), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap };

        var txtAccountTip = new TextBlock {
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = Brushes.DarkSlateGray,
            TextWrapping = TextWrapping.Wrap,
            Text = "账号提示：由于微软 OAuth 刷新令牌与客户端 ID 绑定，迁移后请在主界面登录一次正版或 LittleSkin 账号；增强版账号独立存储于 HKCU\\Software\\PCL\\EnhancedAuth，之后与原版 PCL2 来回切换均不会互相掉线。"
        };

        body.Children.Add(chkPclDir);
        body.Children.Add(comboPclDir);
        body.Children.Add(txtPclDetail);
        body.Children.Add(chkAppData);
        body.Children.Add(txtAppDataDetail);
        body.Children.Add(chkRegistryAndMc);
        body.Children.Add(chkCleanDeadMc);
        body.Children.Add(txtMcDetail);
        body.Children.Add(chkJava);
        body.Children.Add(txtJavaDetail);
        body.Children.Add(txtAccountTip);

        AutoMigrationService.ScanResult currentScan = scan;

        void Populate(AutoMigrationService.ScanResult s) {
            currentScan = s;
            comboPclDir.Items.Clear();
            foreach (string d in s.OfficialPclDirs) comboPclDir.Items.Add(d);
            if (comboPclDir.Items.Count > 0) {
                comboPclDir.SelectedIndex = 0;
                comboPclDir.Visibility = Visibility.Visible;
                chkPclDir.Content = $"1. 原版 PCL 数据目录（发现 {s.OfficialPclDirs.Count} 处）";
                txtPclDetail.Text = "将同步 Setup.ini、Custom.xaml、Logo.png、Pictures、Musics、Help、JavaWrapper.jar、lib*.dll 到当前启动器目录。";
            } else {
                comboPclDir.Visibility = Visibility.Collapsed;
                chkPclDir.Content = "1. 原版 PCL 数据目录（当前目录已就绪或未发现额外 PCL 目录）";
                txtPclDetail.Text = $"当前启动器数据目录：{Path.Combine(currentBaseDir, "PCL")}";
            }

            chkAppData.Content = $"2. 用户级运行数据（%APPDATA%\\PCL，现有 {s.CurrentAppDataFileCount} 个文件）";
            txtAppDataDetail.Text = s.BackupAppDataPclDirs.Count > 0
                ? $"路径：{s.CurrentAppDataPclDir}；同时发现备份目录 {s.BackupAppDataPclDirs[0]}，将自动补全缺失运行库。"
                : $"路径：{s.CurrentAppDataPclDir}（将直接复用，包含 authlib-injector.jar / config.json / lib*.dll）。";

            chkRegistryAndMc.Content = $"3. 注册表与 Minecraft 游戏目录（发现 {s.McFolders.Count} 个有效目录）";
            var mcLines = new List<string> { s.RegistryLoginSummary };
            foreach (var mc in s.McFolders) mcLines.Add("  • " + mc.DisplayText);
            if (s.DeadRegisteredMcFolders.Count > 0) {
                mcLines.Add($"  • 检测到 {s.DeadRegisteredMcFolders.Count} 个已失效登记路径：{string.Join("，", s.DeadRegisteredMcFolders)}");
                chkCleanDeadMc.Visibility = Visibility.Visible;
            } else {
                chkCleanDeadMc.Visibility = Visibility.Collapsed;
            }
            if (s.FoundRegBackupFiles.Count > 0) {
                mcLines.Add($"  • 发现注册表备份文件：{s.FoundRegBackupFiles[0]}");
            }
            txtMcDetail.Text = string.Join(Environment.NewLine, mcLines);

            chkJava.Content = $"4. Java 运行环境（扫描到 {s.ValidJavaPaths.Count} 个有效 JDK/JRE）";
            var jLines = s.ValidJavaPaths.Take(8).Select(p => "  • " + p).ToList();
            if (s.ValidJavaPaths.Count > 8) jLines.Add($"  • ……共 {s.ValidJavaPaths.Count} 个");
            if (s.DeadJavaCount > 0) jLines.Add($"  • 将自动清理原注册表中 {s.DeadJavaCount} 条已失效的 Java 路径缓存");
            if (jLines.Count == 0) jLines.Add("  • 未检测到本地 Java，启动后可由 PCL 自动下载或扫描");
            txtJavaDetail.Text = string.Join(Environment.NewLine, jLines);
        }

        btnRescan.Click += (_, _) => {
            Populate(AutoMigrationService.BroadScan(currentBaseDir));
        };

        btnSkip.Click += (_, _) => {
            AutoMigrationService.MarkMigrationHandled(currentBaseDir);
            win.Close();
        };

        btnRun.Click += (_, _) => {
            try {
                var opts = new AutoMigrationService.MigrationOptions {
                    SyncPclDir = chkPclDir.IsChecked == true,
                    SelectedSourcePclDir = comboPclDir.SelectedItem as string,
                    SyncAppDataPcl = chkAppData.IsChecked == true,
                    SyncMcFoldersAndRegistry = chkRegistryAndMc.IsChecked == true,
                    CleanDeadMcFolders = chkCleanDeadMc.IsChecked == true,
                    SyncJavaPaths = chkJava.IsChecked == true
                };
                string report = AutoMigrationService.ExecuteMigration(currentScan, opts, currentBaseDir);
                migrated = true;
                MessageBox.Show(win, report, "自动迁移完成", MessageBoxButton.OK, MessageBoxImage.Information);
                win.Close();
            } catch (Exception ex) {
                MessageBox.Show(win, $"迁移过程出错：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };

        Populate(scan);
        win.Content = root;
        win.ShowDialog();
        return migrated;
    }

    private static Window CreateBaseWindow(Window? owner, string title, double width, double height) {
        return new Window {
            Title = title,
            Width = width,
            Height = height,
            WindowStartupLocation = owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Owner = owner,
            Background = new SolidColorBrush(Color.FromRgb(248, 249, 251))
        };
    }

    private static Button MakeBtn(string text) {
        return new Button {
            Content = text,
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 8, 0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
    }
}
