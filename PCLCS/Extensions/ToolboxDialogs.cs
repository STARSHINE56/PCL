using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace PCLCS;

/// <summary>
/// 跟随 PCL 动态主题色（ColorBrush1~8）的现代化原生 WPF 交互窗口集合：
/// 涵盖存档与数据包、截图画廊、Mod 升级预检、Mod 依赖与冲突预检、轻量配置快照与模组清单导出、
/// 多启动器导入（含 .mrpack 全量并发拉取）、全盘迁移向导及 GitHub 自动更新。
/// </summary>
public static class ToolboxDialogs {

    private sealed class ThemePalette {
        public Brush TextDark { get; init; } = new SolidColorBrush(Color.FromRgb(42, 48, 60));
        public Brush AccentDark { get; init; } = new SolidColorBrush(Color.FromRgb(11, 91, 203));
        public Brush Accent { get; init; } = new SolidColorBrush(Color.FromRgb(19, 112, 243));
        public Brush AccentHover { get; init; } = new SolidColorBrush(Color.FromRgb(72, 144, 245));
        public Brush BorderSoft { get; init; } = new SolidColorBrush(Color.FromRgb(213, 230, 253));
        public Brush SurfaceSoft { get; init; } = new SolidColorBrush(Color.FromRgb(234, 242, 254));
        public Brush PageBg { get; init; } = new SolidColorBrush(Color.FromRgb(245, 248, 253));
        public Brush HeaderGradient { get; init; } = new LinearGradientBrush(
            Color.FromRgb(11, 91, 203), Color.FromRgb(42, 128, 245), new Point(0, 0), new Point(1, 0));
    }

    private static ThemePalette GetPalette() {
        try {
            var res = Application.Current?.Resources;
            if (res is not null) {
                var c1 = res["ColorBrush1"] as SolidColorBrush;
                var c2 = res["ColorBrush2"] as SolidColorBrush;
                var c3 = res["ColorBrush3"] as SolidColorBrush;
                var c4 = res["ColorBrush4"] as SolidColorBrush;
                var c6 = res["ColorBrush6"] as SolidColorBrush;
                var c7 = res["ColorBrush7"] as SolidColorBrush;
                var c8 = res["ColorBrush8"] as SolidColorBrush;
                if (c2 is not null && c3 is not null) {
                    var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
                    grad.GradientStops.Add(new GradientStop(c2.Color, 0.0));
                    grad.GradientStops.Add(new GradientStop(c3.Color, 0.55));
                    grad.GradientStops.Add(new GradientStop((c4 ?? c3).Color, 1.0));
                    grad.Freeze();
                    return new ThemePalette {
                        TextDark = c1 ?? new SolidColorBrush(Color.FromRgb(42, 48, 60)),
                        AccentDark = c2,
                        Accent = c3,
                        AccentHover = c4 ?? c3,
                        BorderSoft = c6 ?? new SolidColorBrush(Color.FromRgb(215, 225, 240)),
                        SurfaceSoft = c7 ?? new SolidColorBrush(Color.FromRgb(236, 242, 252)),
                        PageBg = c8 ?? new SolidColorBrush(Color.FromRgb(246, 248, 252)),
                        HeaderGradient = grad
                    };
                }
            }
        } catch { }
        return new ThemePalette();
    }

    // ==================== 1. 存档与数据包管理器 ====================

    public static void ShowWorldManager(Window? owner, string instanceName, string instanceIndiePath, string backupRootDir) {
        var pal = GetPalette();
        var (win, bodyHost, statusBar) = CreateThemedShell(
            owner, pal,
            $"存档与数据包管理 · {instanceName}",
            "解析 level.dat 元数据与世界种子，支持一键备份/恢复及数据包启用切换",
            860, 560);

        var root = new DockPanel();
        var topBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        var btnRefresh = MakeBtn("刷新列表", pal, isPrimary: true);
        var btnRestore = MakeBtn("从备份恢复 (.zip)", pal);
        var btnOpenSaves = MakeBtn("打开 saves 文件夹", pal);
        var tbSearch = MakeSearchBox("搜索存档名或文件夹……", pal, 210);
        topBar.Children.Add(btnRefresh);
        topBar.Children.Add(btnRestore);
        topBar.Children.Add(btnOpenSaves);
        topBar.Children.Add(tbSearch);
        DockPanel.SetDock(topBar, Dock.Top);
        root.Children.Add(topBar);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var listStack = new StackPanel();
        scroll.Content = listStack;
        root.Children.Add(scroll);

        List<WorldAndScreenshotService.WorldInfo> cachedWorlds = new();

        void RenderFiltered() {
            listStack.Children.Clear();
            string kw = (tbSearch.Text ?? "").Trim();
            var filtered = string.IsNullOrEmpty(kw)
                ? cachedWorlds
                : cachedWorlds.Where(w =>
                    w.WorldName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    w.FolderName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            if (filtered.Count == 0) {
                listStack.Children.Add(MakeEmptyCard(cachedWorlds.Count == 0 ? "当前实例暂无任何存档。" : "没有匹配搜索关键词的存档。", pal));
                return;
            }

            foreach (var w in filtered) {
                var card = MakeItemCard(pal);
                var row = new DockPanel();
                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                var bSeed = MakeBtn("复制种子", pal);
                bSeed.IsEnabled = !string.IsNullOrEmpty(w.SeedText);
                bSeed.Click += (_, _) => {
                    Clipboard.SetText(w.SeedText);
                    statusBar.Text = $"已复制存档「{w.WorldName}」种子：{w.SeedText}";
                };

                var bBackup = MakeBtn("一键备份", pal, isPrimary: true);
                bBackup.Click += (_, _) => {
                    try {
                        string zip = WorldAndScreenshotService.BackupWorld(w, backupRootDir);
                        statusBar.Text = $"备份成功：{zip}";
                        MessageBox.Show(win, $"存档已安全备份至：\n{zip}", "备份完成", MessageBoxButton.OK, MessageBoxImage.Information);
                    } catch (Exception ex) {
                        MessageBox.Show(win, $"备份失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                };

                var bDp = MakeBtn($"数据包 ({w.DataPackCount})", pal);
                bDp.Click += (_, _) => {
                    ShowDataPackManager(win, w, pal);
                    Reload();
                };

                var bOpen = MakeBtn("目录", pal);
                bOpen.Click += (_, _) => Process.Start("explorer.exe", w.FullPath);

                actions.Children.Add(bSeed);
                actions.Children.Add(bBackup);
                actions.Children.Add(bDp);
                actions.Children.Add(bOpen);
                DockPanel.SetDock(actions, Dock.Right);
                row.Children.Add(actions);

                var infoStack = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                var titleRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                titleRow.Children.Add(new TextBlock {
                    Text = w.WorldName,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 14,
                    Foreground = pal.TextDark,
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                titleRow.Children.Add(MakeBadge(w.GameMode, pal.SurfaceSoft, pal.AccentDark));
                if (!string.IsNullOrEmpty(w.VersionName)) {
                    titleRow.Children.Add(MakeBadge("MC " + w.VersionName, pal.SurfaceSoft, pal.TextDark));
                }
                infoStack.Children.Add(titleRow);

                infoStack.Children.Add(new TextBlock {
                    Text = $"文件夹：{w.FolderName}  ·  体积：{w.SizeDisplay}  ·  上次游玩：{w.LastPlayed:yyyy-MM-dd HH:mm}" +
                           (string.IsNullOrEmpty(w.SeedText) ? "" : $"  ·  种子：{w.SeedText}"),
                    Foreground = Brushes.DimGray,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 5, 0, 0)
                });
                row.Children.Add(infoStack);
                card.Child = row;
                listStack.Children.Add(card);
            }
        }

        void Reload() {
            cachedWorlds = WorldAndScreenshotService.ScanWorlds(instanceIndiePath);
            statusBar.Text = $"共找到 {cachedWorlds.Count} 个存档（总占用 {WorldAndScreenshotService.FormatBytes(cachedWorlds.Sum(w => w.SizeBytes))}）";
            RenderFiltered();
        }

        tbSearch.TextChanged += (_, _) => RenderFiltered();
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

        bodyHost.Child = root;
        Reload();
        win.ShowDialog();
    }

    private static void ShowDataPackManager(Window owner, WorldAndScreenshotService.WorldInfo world, ThemePalette pal) {
        var (win, bodyHost, statusBar) = CreateThemedShell(
            owner, pal,
            $"数据包管理 · {world.WorldName}",
            "一键启用或禁用存档内的自定义数据包（.zip 或文件夹）",
            640, 450);

        var root = new DockPanel();
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        var btnOpen = MakeBtn("打开 datapacks 文件夹", pal, isPrimary: true);
        btnOpen.Click += (_, _) => {
            string dp = Path.Combine(world.FullPath, "datapacks");
            Directory.CreateDirectory(dp);
            Process.Start("explorer.exe", dp);
        };
        top.Children.Add(btnOpen);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var listStack = new StackPanel();
        scroll.Content = listStack;
        root.Children.Add(scroll);

        void Reload() {
            listStack.Children.Clear();
            var dps = WorldAndScreenshotService.ListDataPacks(world.FullPath);
            statusBar.Text = $"共 {dps.Count} 个数据包（启用 {dps.Count(d => d.IsEnabled)} 个）";
            if (dps.Count == 0) {
                listStack.Children.Add(MakeEmptyCard("该存档暂未安装数据包。", pal));
                return;
            }
            foreach (var dp in dps) {
                var card = MakeItemCard(pal);
                var row = new DockPanel();
                var btnToggle = MakeBtn(dp.IsEnabled ? "禁用" : "启用", pal, isPrimary: !dp.IsEnabled);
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

                var left = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(MakeBadge(
                    dp.StatusDisplay,
                    dp.IsEnabled ? new SolidColorBrush(Color.FromRgb(223, 246, 231)) : new SolidColorBrush(Color.FromRgb(238, 240, 244)),
                    dp.IsEnabled ? new SolidColorBrush(Color.FromRgb(22, 121, 63)) : Brushes.DimGray));
                left.Children.Add(new TextBlock {
                    Text = dp.Name,
                    FontWeight = FontWeights.Medium,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = dp.IsEnabled ? pal.TextDark : Brushes.Gray
                });
                row.Children.Add(left);
                card.Child = row;
                listStack.Children.Add(card);
            }
        }

        bodyHost.Child = root;
        Reload();
        win.ShowDialog();
    }

    // ==================== 2. 实例截图画廊 ====================

    public static void ShowScreenshotManager(Window? owner, string instanceName, string instanceIndiePath) {
        var pal = GetPalette();
        var (win, bodyHost, status) = CreateThemedShell(
            owner, pal,
            $"截图画廊 · {instanceName}",
            "缩略图快速预览游戏截图，支持一键复制原图到剪贴板、全屏查看或清理",
            900, 600);

        var root = new DockPanel();
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        var btnRefresh = MakeBtn("刷新画廊", pal, isPrimary: true);
        var btnOpenDir = MakeBtn("打开 screenshots 文件夹", pal);
        top.Children.Add(btnRefresh);
        top.Children.Add(btnOpenDir);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var wrap = new WrapPanel();
        scroll.Content = wrap;
        root.Children.Add(scroll);

        void Reload() {
            wrap.Children.Clear();
            var shots = WorldAndScreenshotService.ScanScreenshots(instanceIndiePath);
            status.Text = $"共 {shots.Count} 张截图（总占用 {WorldAndScreenshotService.FormatBytes(shots.Sum(s => s.SizeBytes))}）";
            if (shots.Count == 0) {
                wrap.Children.Add(MakeEmptyCard("当前实例暂无截图，在游戏中按下 F2 即可截图。", pal));
                return;
            }
            foreach (var s in shots) {
                var card = new Border {
                    Width = 260,
                    Margin = new Thickness(0, 0, 12, 12),
                    Padding = new Thickness(10),
                    BorderBrush = pal.BorderSoft,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Background = Brushes.White
                };
                var sp = new StackPanel();
                var imgBorder = new Border {
                    CornerRadius = new CornerRadius(6),
                    ClipToBounds = true,
                    Background = pal.SurfaceSoft,
                    Height = 140
                };
                try {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 250;
                    bmp.UriSource = new Uri(s.FullPath);
                    bmp.EndInit();
                    bmp.Freeze();
                    imgBorder.Child = new Image { Source = bmp, Height = 140, Stretch = Stretch.UniformToFill, Cursor = Cursors.Hand };
                    imgBorder.MouseLeftButtonUp += (_, _) => Process.Start(new ProcessStartInfo(s.FullPath) { UseShellExecute = true });
                } catch {
                    imgBorder.Child = new TextBlock { Text = "[无法预览]", VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brushes.Gray };
                }
                sp.Children.Add(imgBorder);

                sp.Children.Add(new TextBlock {
                    Text = s.FileName,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = pal.TextDark,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 8, 0, 2),
                    ToolTip = s.FileName
                });
                sp.Children.Add(new TextBlock {
                    Text = $"{s.CreatedTime:yyyy-MM-dd HH:mm}  ·  {s.SizeDisplay}",
                    FontSize = 11,
                    Foreground = Brushes.DimGray
                });

                var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
                var bCopy = MakeBtn("复制原图", pal, isPrimary: true);
                bCopy.Click += (_, _) => {
                    try {
                        var fullBmp = new BitmapImage();
                        fullBmp.BeginInit();
                        fullBmp.CacheOption = BitmapCacheOption.OnLoad;
                        fullBmp.UriSource = new Uri(s.FullPath);
                        fullBmp.EndInit();
                        fullBmp.Freeze();
                        Clipboard.SetImage(fullBmp);
                        status.Text = $"已复制高清原图到剪贴板：{s.FileName}";
                    } catch (Exception ex) {
                        status.Text = $"复制失败：{ex.Message}";
                    }
                };
                var bOpen = MakeBtn("查看", pal);
                bOpen.Click += (_, _) => Process.Start(new ProcessStartInfo(s.FullPath) { UseShellExecute = true });
                var bDel = MakeBtn("删除", pal, isDanger: true);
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

        bodyHost.Child = root;
        Reload();
        win.ShowDialog();
    }

    // ==================== 3. Mod 升级兼容性预检 ====================

    public static void ShowModUpgradeDialog(Window? owner, string instanceName, string instanceIndiePath, string defaultMcVersion, string defaultLoader) {
        var pal = GetPalette();
        var (win, bodyHost, status) = CreateThemedShell(
            owner, pal,
            $"Mod 跨版本升级预检 · {instanceName}",
            "通过 Modrinth SHA1 批量哈希比对检测目标 MC 版本兼容性，支持一键拉取新版并禁用不兼容旧模组",
            840, 560);

        var root = new DockPanel();
        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 12), VerticalAlignment = VerticalAlignment.Center };
        top.Children.Add(new TextBlock { Text = "目标 MC 版本：", VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Medium, Foreground = pal.TextDark });
        var tbVer = new TextBox {
            Width = 110, Text = defaultMcVersion, Margin = new Thickness(6, 0, 14, 0),
            Padding = new Thickness(8, 5, 8, 5), BorderBrush = pal.BorderSoft, VerticalContentAlignment = VerticalAlignment.Center
        };
        top.Children.Add(tbVer);

        top.Children.Add(new TextBlock { Text = "目标加载器：", VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Medium, Foreground = pal.TextDark });
        var cbLoader = new ComboBox { Width = 120, Margin = new Thickness(6, 0, 14, 0), Padding = new Thickness(8, 4, 8, 4) };
        foreach (string l in new[] { "fabric", "neoforge", "forge", "quilt" }) cbLoader.Items.Add(l);
        cbLoader.SelectedItem = string.IsNullOrWhiteSpace(defaultLoader) ? "fabric" : defaultLoader.ToLowerInvariant();
        if (cbLoader.SelectedIndex < 0) cbLoader.SelectedIndex = 0;
        top.Children.Add(cbLoader);

        var btnScan = MakeBtn("开始批量预检", pal, isPrimary: true);
        var btnApply = MakeBtn("一键升级并禁用不兼容 Mod", pal);
        btnApply.IsEnabled = false;
        top.Children.Add(btnScan);
        top.Children.Add(btnApply);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        status.Text = "点击「开始批量预检」即可通过 Modrinth 接口快速评估当前实例全部模组。";

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var listStack = new StackPanel();
        scroll.Content = listStack;
        root.Children.Add(scroll);

        ModUpgradeChecker.ModUpgradeReport? lastReport = null;

        btnScan.Click += async (_, _) => {
            btnScan.IsEnabled = false;
            btnApply.IsEnabled = false;
            listStack.Children.Clear();
            try {
                var prog = new Progress<string>(msg => status.Text = msg);
                lastReport = await ModUpgradeChecker.CheckModsAsync(
                    instanceIndiePath,
                    tbVer.Text.Trim(),
                    cbLoader.SelectedItem?.ToString() ?? "fabric",
                    prog);
                status.Text = $"预检完成：可升级 {lastReport.UpgradableCount}  ·  已兼容 {lastReport.UpToDateCount}  ·  不兼容 {lastReport.IncompatibleCount}  ·  非 Modrinth/未知 {lastReport.UnknownCount}";
                if (lastReport.Items.Count == 0) {
                    listStack.Children.Add(MakeEmptyCard("当前实例 mods 目录中没有检测到已启用的 .jar 模组。", pal));
                }
                foreach (var item in lastReport.Items) {
                    var (bg, fg) = item.Status switch {
                        ModUpgradeChecker.ModCompatStatus.Upgradable => (Color.FromRgb(223, 246, 231), Color.FromRgb(20, 118, 60)),
                        ModUpgradeChecker.ModCompatStatus.UpToDate => (Color.FromRgb(228, 240, 255), Color.FromRgb(18, 92, 198)),
                        ModUpgradeChecker.ModCompatStatus.Incompatible => (Color.FromRgb(254, 232, 232), Color.FromRgb(185, 35, 35)),
                        _ => (Color.FromRgb(240, 242, 245), Color.FromRgb(105, 112, 125))
                    };
                    var card = MakeItemCard(pal);
                    var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                    row.Children.Add(MakeBadge(item.StatusText, new SolidColorBrush(bg), new SolidColorBrush(fg)));
                    row.Children.Add(new TextBlock {
                        Text = item.FileName,
                        FontWeight = FontWeights.Medium,
                        Foreground = pal.TextDark,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    card.Child = row;
                    listStack.Children.Add(card);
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
                $"即将下载升级 {lastReport.UpgradableCount} 个模组，并将 {lastReport.IncompatibleCount} 个不兼容模组安全重命名为 .disabled。\n是否继续？",
                "确认执行升级计划", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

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

        bodyHost.Child = root;
        win.ShowDialog();
    }

    // ==================== 4. 大整合包模组依赖与冲突预检（新增） ====================

    public static void ShowModDependencyDialog(Window? owner, string instanceName, string instanceIndiePath, string defaultLoader) {
        var pal = GetPalette();
        var (win, bodyHost, status) = CreateThemedShell(
            owner, pal,
            $"模组依赖与冲突预检 · {instanceName}",
            "并行解析 Fabric / Quilt / Forge / NeoForge 清单及 Jar-in-Jar 内嵌依赖，启动前秒级定位缺失前置、重复安装与冲突",
            880, 580);

        var root = new DockPanel();
        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 12), VerticalAlignment = VerticalAlignment.Center };
        var btnRescan = MakeBtn("重新扫描诊断", pal, isPrimary: true);
        var btnExportMd = MakeBtn("复制 Markdown 模组清单", pal);
        var btnOpenMods = MakeBtn("打开 mods 文件夹", pal);
        var tbFilter = MakeSearchBox("筛选问题或模组名……", pal, 220);
        top.Children.Add(btnRescan);
        top.Children.Add(btnExportMd);
        top.Children.Add(btnOpenMods);
        top.Children.Add(tbFilter);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var listStack = new StackPanel();
        scroll.Content = listStack;
        root.Children.Add(scroll);

        ModDependencyChecker.ScanSummary? currentSummary = null;

        void Render() {
            listStack.Children.Clear();
            if (currentSummary is null) return;
            string kw = (tbFilter.Text ?? "").Trim();

            // 顶部统计横幅
            var kpiCard = new Border {
                Background = pal.SurfaceSoft,
                BorderBrush = pal.BorderSoft,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 10)
            };
            kpiCard.Child = new TextBlock {
                Text = $"已启用模组：{currentSummary.EnabledCount} 个  ·  已禁用：{currentSummary.DisabledCount} 个  ·  识别内嵌依赖：{currentSummary.EmbeddedProvidedCount} 项  ·  发现潜在问题：{currentSummary.Issues.Count} 项",
                FontWeight = FontWeights.SemiBold,
                Foreground = pal.AccentDark
            };
            listStack.Children.Add(kpiCard);

            var issues = string.IsNullOrEmpty(kw)
                ? currentSummary.Issues
                : currentSummary.Issues.Where(i =>
                    i.Title.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    i.Detail.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            if (issues.Count == 0) {
                string okMsg = currentSummary.Issues.Count == 0
                    ? "未检测到重复模组、缺失必需前置或显式冲突，当前实例模组依赖关系健康！"
                    : "没有匹配当前筛选条件的问题。";
                listStack.Children.Add(MakeEmptyCard(okMsg, pal));
                return;
            }

            foreach (var issue in issues) {
                var isErr = issue.Severity == ModDependencyChecker.IssueSeverity.Error;
                var badgeBg = isErr
                    ? new SolidColorBrush(Color.FromRgb(254, 230, 230))
                    : new SolidColorBrush(Color.FromRgb(255, 244, 219));
                var badgeFg = isErr
                    ? new SolidColorBrush(Color.FromRgb(185, 32, 32))
                    : new SolidColorBrush(Color.FromRgb(168, 98, 8));

                var card = MakeItemCard(pal);
                var row = new DockPanel();

                if (!string.IsNullOrEmpty(issue.SuggestedDisableFilePath) && File.Exists(issue.SuggestedDisableFilePath)) {
                    var btnDis = MakeBtn("禁用该文件", pal, isDanger: isErr);
                    btnDis.VerticalAlignment = VerticalAlignment.Center;
                    btnDis.Click += (_, _) => {
                        try {
                            string src = issue.SuggestedDisableFilePath!;
                            string dst = src.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) ? src : src + ".disabled";
                            if (!File.Exists(dst)) File.Move(src, dst);
                            status.Text = $"已禁用：{Path.GetFileName(src)}";
                            _ = RunScanAsync();
                        } catch (Exception ex) {
                            MessageBox.Show(win, $"禁用失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                    };
                    DockPanel.SetDock(btnDis, Dock.Right);
                    row.Children.Add(btnDis);
                }

                var info = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                var titleWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                titleWrap.Children.Add(MakeBadge(issue.BadgeText, badgeBg, badgeFg));
                titleWrap.Children.Add(new TextBlock {
                    Text = issue.Title,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = pal.TextDark,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center
                });
                info.Children.Add(titleWrap);
                info.Children.Add(new TextBlock {
                    Text = issue.Detail,
                    Foreground = Brushes.DimGray,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 0)
                });
                row.Children.Add(info);
                card.Child = row;
                listStack.Children.Add(card);
            }
        }

        async Task RunScanAsync() {
            btnRescan.IsEnabled = false;
            status.Text = "正在并行解析 mods 目录中的所有模组与内嵌 Jar-in-Jar 依赖……";
            try {
                currentSummary = await ModDependencyChecker.AnalyzeModsAsync(instanceIndiePath, defaultLoader);
                status.Text = $"诊断完成：共扫描 {currentSummary.AllMods.Count} 个模组文件，发现 {currentSummary.Issues.Count} 项问题。";
                Render();
            } catch (Exception ex) {
                status.Text = $"扫描异常：{ex.Message}";
            } finally {
                btnRescan.IsEnabled = true;
            }
        }

        tbFilter.TextChanged += (_, _) => Render();
        btnRescan.Click += async (_, _) => await RunScanAsync();
        btnOpenMods.Click += (_, _) => {
            string m = Path.Combine(instanceIndiePath, "mods");
            Directory.CreateDirectory(m);
            Process.Start("explorer.exe", m);
        };
        btnExportMd.Click += (_, _) => {
            if (currentSummary is null) return;
            string md = InstanceSnapshotService.BuildModListExportText(instanceName, currentSummary.AllMods, asMarkdown: true);
            Clipboard.SetText(md);
            status.Text = $"已将 {currentSummary.AllMods.Count} 个模组的 Markdown 清单复制到剪贴板！";
        };

        bodyHost.Child = root;
        win.Loaded += async (_, _) => await RunScanAsync();
        win.ShowDialog();
    }

    // ==================== 5. 配置与模组状态轻量快照及模组清单导出（新增） ====================

    public static void ShowSnapshotManagerDialog(Window? owner, string instanceName, string instanceIndiePath) {
        var pal = GetPalette();
        var (win, bodyHost, status) = CreateThemedShell(
            owner, pal,
            $"轻量配置快照与模组清单 · {instanceName}",
            "秒级备份 config / kubejs / options.txt 与全部模组启用状态（不重复拷贝大型存档），改崩配置或加错模组后一键回滚",
            860, 560);

        var root = new DockPanel();
        var topBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12), VerticalAlignment = VerticalAlignment.Center };
        var tbNote = MakeSearchBox("输入快照备注（如：加机械动力附属前）……", pal, 240);
        var btnCreate = MakeBtn("立即创建轻量快照", pal, isPrimary: true);
        var btnExportFile = MakeBtn("导出模组清单 (.md)", pal);
        var btnOpenSnapDir = MakeBtn("打开快照目录", pal);
        topBar.Children.Add(tbNote);
        topBar.Children.Add(btnCreate);
        topBar.Children.Add(btnExportFile);
        topBar.Children.Add(btnOpenSnapDir);
        DockPanel.SetDock(topBar, Dock.Top);
        root.Children.Add(topBar);

        var chkDisableNew = new CheckBox {
            IsChecked = true,
            Content = "回滚快照时，自动将快照之后新增的模组设为禁用（.jar.disabled）",
            Foreground = pal.TextDark,
            Margin = new Thickness(0, 0, 0, 10)
        };
        DockPanel.SetDock(chkDisableNew, Dock.Top);
        root.Children.Add(chkDisableNew);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var listStack = new StackPanel();
        scroll.Content = listStack;
        root.Children.Add(scroll);

        void Reload() {
            listStack.Children.Clear();
            var snaps = InstanceSnapshotService.ListSnapshots(instanceIndiePath);
            status.Text = $"当前实例共有 {snaps.Count} 个配置快照（总占用 {WorldAndScreenshotService.FormatBytes(snaps.Sum(s => s.SizeBytes))}）";
            if (snaps.Count == 0) {
                listStack.Children.Add(MakeEmptyCard("暂无快照。在修改整合包配置或增删模组前点击上方「立即创建轻量快照」，即可随时一键回滚。", pal));
                return;
            }
            foreach (var snap in snaps) {
                var card = MakeItemCard(pal);
                var row = new DockPanel();
                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                var bRestore = MakeBtn("一键回滚", pal, isPrimary: true);
                bRestore.Click += (_, _) => {
                    if (MessageBox.Show(win,
                        $"确定回滚到快照「{snap.DisplayTitle}」吗？\n将还原 config / options.txt 等配置，并同步模组启用状态（不会影响游戏存档 saves）。",
                        "确认回滚快照", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    try {
                        string msg = InstanceSnapshotService.RestoreSnapshot(instanceIndiePath, snap.ZipPath, chkDisableNew.IsChecked == true);
                        status.Text = msg;
                        MessageBox.Show(win, msg, "回滚完成", MessageBoxButton.OK, MessageBoxImage.Information);
                    } catch (Exception ex) {
                        MessageBox.Show(win, $"回滚失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                };

                var bDel = MakeBtn("删除", pal, isDanger: true);
                bDel.Click += (_, _) => {
                    if (MessageBox.Show(win, $"确定删除快照 {snap.FileName} 吗？", "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes) {
                        try { File.Delete(snap.ZipPath); Reload(); } catch { }
                    }
                };

                actions.Children.Add(bRestore);
                actions.Children.Add(bDel);
                DockPanel.SetDock(actions, Dock.Right);
                row.Children.Add(actions);

                var info = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                info.Children.Add(new TextBlock { Text = snap.DisplayTitle, FontWeight = FontWeights.SemiBold, FontSize = 13.5, Foreground = pal.TextDark });
                info.Children.Add(new TextBlock { Text = snap.DisplaySubtitle, Foreground = Brushes.DimGray, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });
                row.Children.Add(info);
                card.Child = row;
                listStack.Children.Add(card);
            }
        }

        btnCreate.Click += (_, _) => {
            try {
                string note = tbNote.Tag as string == "placeholder" ? "" : tbNote.Text.Trim();
                var snap = InstanceSnapshotService.CreateSnapshot(instanceIndiePath, note);
                tbNote.Text = "";
                Reload();
                status.Text = $"已创建轻量快照：{snap.FileName}（{WorldAndScreenshotService.FormatBytes(snap.SizeBytes)}）";
            } catch (Exception ex) {
                MessageBox.Show(win, $"创建快照失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };

        btnOpenSnapDir.Click += (_, _) => {
            string d = InstanceSnapshotService.GetSnapshotFolder(instanceIndiePath);
            Directory.CreateDirectory(d);
            Process.Start("explorer.exe", d);
        };

        btnExportFile.Click += async (_, _) => {
            var dlg = new SaveFileDialog {
                Title = "导出当前实例模组清单",
                Filter = "Markdown 表格 (*.md)|*.md|纯文本清单 (*.txt)|*.txt",
                FileName = $"{instanceName}_模组清单_{DateTime.Now:yyyyMMdd}.md"
            };
            if (dlg.ShowDialog(win) == true) {
                try {
                    status.Text = "正在解析模组元数据并生成清单……";
                    var scan = await ModDependencyChecker.AnalyzeModsAsync(instanceIndiePath);
                    bool asMd = dlg.FileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
                    string content = InstanceSnapshotService.BuildModListExportText(instanceName, scan.AllMods, asMd);
                    File.WriteAllText(dlg.FileName, content, new System.Text.UTF8Encoding(false));
                    Clipboard.SetText(content);
                    status.Text = $"已导出模组清单至 {dlg.FileName}（并已同步复制到剪贴板）！";
                } catch (Exception ex) {
                    MessageBox.Show(win, $"导出失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        };

        bodyHost.Child = root;
        Reload();
        win.ShowDialog();
    }

    // ==================== 6. GitHub 自动检查更新与一键自替换（新增） ====================

    public static void ShowGitHubUpdateDialog(Window? owner, string currentExePath, string tempDir) {
        var pal = GetPalette();
        var (win, bodyHost, status) = CreateThemedShell(
            owner, pal,
            "检查启动器更新 · STARSHINE56/PCL",
            $"当前增强版版本：v{GitHubUpdateService.CurrentEnhancedVersion}  ·  自动对接 GitHub Releases 并支持下载校验后平滑自替换重启",
            720, 500);

        var root = new DockPanel();
        var bottom = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var btnRecheck = MakeBtn("重新检查", pal);
        var btnOpenWeb = MakeBtn("打开 GitHub Release 页", pal);
        var btnUpdateNow = MakeBtn("立即下载并重启更新", pal, isPrimary: true);
        btnUpdateNow.IsEnabled = false;
        bottom.Children.Add(btnRecheck);
        bottom.Children.Add(btnOpenWeb);
        bottom.Children.Add(btnUpdateNow);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var card = new Border {
            Background = Brushes.White,
            BorderBrush = pal.BorderSoft,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16)
        };
        var tbNotes = new TextBox {
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            FontSize = 13,
            Foreground = pal.TextDark,
            Text = "正在连接 GitHub 检查最新版本，请稍候……"
        };
        card.Child = tbNotes;
        root.Children.Add(card);

        GitHubUpdateService.ReleaseCheckResult? latestRes = null;

        async Task DoCheckAsync() {
            btnRecheck.IsEnabled = false;
            btnUpdateNow.IsEnabled = false;
            status.Text = "正在请求 GitHub Releases 接口……";
            latestRes = await GitHubUpdateService.CheckLatestReleaseAsync();
            btnRecheck.IsEnabled = true;

            if (!latestRes.Success) {
                status.Text = "检查更新失败：" + latestRes.ErrorMessage;
                tbNotes.Text = $"无法连接到 GitHub Releases：{latestRes.ErrorMessage}\n\n你也可以点击下方「打开 GitHub Release 页」在浏览器查看。";
                return;
            }

            string header = latestRes.HasUpdate
                ? $"发现新版本：{latestRes.LatestTag}（当前：v{latestRes.CurrentVersion}）"
                : $"当前已是最新版本（v{latestRes.CurrentVersion}，远端最新 Release：{latestRes.LatestTag}）";
            status.Text = header;

            string sizeInfo = latestRes.AssetSize > 0 ? $"安装包大小：{WorldAndScreenshotService.FormatBytes(latestRes.AssetSize)}\n" : "";
            tbNotes.Text = $"【{header}】\n标题：{latestRes.ReleaseTitle}\n{sizeInfo}\n{latestRes.ReleaseNotes}";
            btnUpdateNow.IsEnabled = !string.IsNullOrEmpty(latestRes.AssetDownloadUrl) && latestRes.HasUpdate;
            if (!latestRes.HasUpdate && !string.IsNullOrEmpty(latestRes.AssetDownloadUrl)) {
                btnUpdateNow.Content = "重新下载并覆盖当前版本";
                btnUpdateNow.IsEnabled = true;
            } else {
                btnUpdateNow.Content = "立即下载并重启更新";
            }
        }

        btnRecheck.Click += async (_, _) => await DoCheckAsync();
        btnOpenWeb.Click += (_, _) => {
            string url = latestRes?.HtmlUrl;
            if (string.IsNullOrWhiteSpace(url)) url = $"https://github.com/{GitHubUpdateService.RepoOwnerAndName}/releases";
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        };

        btnUpdateNow.Click += async (_, _) => {
            if (latestRes is null || string.IsNullOrEmpty(latestRes.AssetDownloadUrl)) return;
            btnUpdateNow.IsEnabled = false;
            btnRecheck.IsEnabled = false;
            try {
                var prog = new Progress<string>(m => status.Text = m);
                string newExe = await GitHubUpdateService.DownloadUpdateBinaryAsync(latestRes.AssetDownloadUrl, tempDir, prog);
                GitHubUpdateService.LaunchSelfReplaceAndExit(currentExePath, newExe);
            } catch (Exception ex) {
                status.Text = "更新失败：" + ex.Message;
                MessageBox.Show(win, $"自动更新下载失败：{ex.Message}", "更新错误", MessageBoxButton.OK, MessageBoxImage.Error);
                btnUpdateNow.IsEnabled = true;
                btnRecheck.IsEnabled = true;
            }
        };

        bodyHost.Child = root;
        win.Loaded += async (_, _) => await DoCheckAsync();
        win.ShowDialog();
    }

    // ==================== 7. 通用文本报告查看器（AI 崩溃诊断等） ====================

    public static void ShowTextReportDialog(Window? owner, string title, string content) {
        var pal = GetPalette();
        var (win, bodyHost, status) = CreateThemedShell(
            owner, pal,
            title,
            "支持一键复制完整诊断内容以便存档或分享",
            760, 520);

        var root = new DockPanel();
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var btnCopy = MakeBtn("复制全文", pal, isPrimary: true);
        btnCopy.Click += (_, _) => {
            Clipboard.SetText(content);
            status.Text = "报告全文已复制到剪贴板！";
            btnCopy.Content = "已复制";
        };
        var btnClose = MakeBtn("关闭窗口", pal);
        btnClose.Click += (_, _) => win.Close();
        bottom.Children.Add(btnCopy);
        bottom.Children.Add(btnClose);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var card = new Border {
            Background = Brushes.White,
            BorderBrush = pal.BorderSoft,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14)
        };
        var tb = new TextBox {
            Text = content,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            FontSize = 13,
            Foreground = pal.TextDark
        };
        card.Child = tb;
        root.Children.Add(card);

        status.Text = $"共 {content?.Length ?? 0} 个字符";
        bodyHost.Child = root;
        win.ShowDialog();
    }

    // ==================== 8. 多启动器实例导入与原版 PCL 互通（含 .mrpack 全量并发拉取） ====================

    public static bool ShowLauncherImporterDialog(Window? owner, string mcFolder, string currentBaseDir) {
        bool importedAny = false;
        var pal = GetPalette();
        var (win, bodyHost, status) = CreateThemedShell(
            owner, pal,
            "多启动器实例导入与原版 PCL 互通中心",
            "与原版 PCL 共享注册表与游戏目录；支持一键导入 Axolotl / Modrinth / Prism / MultiMC / HMCL 实例及全量并发拉取 .mrpack 整合包",
            880, 580);

        var root = new DockPanel();
        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        var btnAutoScan = MakeBtn("自动扫描外部启动器", pal, isPrimary: true);
        var btnPickFolder = MakeBtn("手动选择外部目录", pal);
        var btnImportMrpack = MakeBtn("导入 .mrpack（含远程模组下载）", pal, isPrimary: true);
        var btnSyncOfficial = MakeBtn("增量同步原版 PCL 目录", pal);
        var btnInteropStatus = MakeBtn("检查互通状态", pal);
        var btnBackupReg = MakeBtn("备份注册表 (.reg)", pal);
        var btnFullMigrate = MakeBtn("全盘自动迁移向导", pal);
        top.Children.Add(btnAutoScan);
        top.Children.Add(btnPickFolder);
        top.Children.Add(btnImportMrpack);
        top.Children.Add(btnSyncOfficial);
        top.Children.Add(btnInteropStatus);
        top.Children.Add(btnBackupReg);
        top.Children.Add(btnFullMigrate);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        status.Text = "已默认共享 HKEY_CURRENT_USER\\Software\\PCL 全局设置与游戏目录；账号独立保存于 EnhancedAuth 互不顶号。";

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var listStack = new StackPanel();
        scroll.Content = listStack;
        root.Children.Add(scroll);

        void RenderList(List<LauncherImporterService.ExternalInstance> items) {
            listStack.Children.Clear();
            if (items.Count == 0) {
                listStack.Children.Add(MakeEmptyCard("未在默认位置检测到其他启动器实例。可点击上方「手动选择外部目录」或「导入 .mrpack」整合包。", pal));
                return;
            }
            foreach (var item in items) {
                var card = MakeItemCard(pal);
                var row = new DockPanel();
                var btnImp = MakeBtn("导入到当前 PCL", pal, isPrimary: true);
                btnImp.VerticalAlignment = VerticalAlignment.Center;
                btnImp.Click += (_, _) => {
                    try {
                        string dest = LauncherImporterService.ImportInstanceToPcl(item, mcFolder);
                        importedAny = true;
                        status.Text = $"导入成功（已启用增量同步）：{dest}";
                        MessageBox.Show(win, $"已导入实例「{item.Name}」至：\n{dest}\n\n若源实例不含启动器核心 json，请在 PCL「修改版本/下载」补全对应 MC 与加载器核心。", "导入完成", MessageBoxButton.OK, MessageBoxImage.Information);
                    } catch (Exception ex) {
                        MessageBox.Show(win, $"导入失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                };
                DockPanel.SetDock(btnImp, Dock.Right);
                row.Children.Add(btnImp);

                var info = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                var titleWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                titleWrap.Children.Add(MakeBadge(item.LauncherType, pal.SurfaceSoft, pal.AccentDark));
                titleWrap.Children.Add(new TextBlock { Text = item.Name, FontWeight = FontWeights.SemiBold, FontSize = 13.5, Foreground = pal.TextDark, VerticalAlignment = VerticalAlignment.Center });
                if (!string.IsNullOrEmpty(item.McVersionHint)) {
                    titleWrap.Children.Add(MakeBadge($"{item.McVersionHint} {item.LoaderHint}".Trim(), pal.SurfaceSoft, pal.TextDark));
                }
                info.Children.Add(titleWrap);
                info.Children.Add(new TextBlock { Text = item.SourceGameDir, FontSize = 11.5, Foreground = Brushes.DimGray, Margin = new Thickness(0, 4, 0, 0) });
                row.Children.Add(info);
                card.Child = row;
                listStack.Children.Add(card);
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

        btnImportMrpack.Click += async (_, _) => {
            var dlg = new OpenFileDialog {
                Title = "选择 Modrinth 整合包 (.mrpack)",
                Filter = "Modrinth 整合包 (*.mrpack)|*.mrpack"
            };
            if (dlg.ShowDialog(win) == true) {
                btnImportMrpack.IsEnabled = false;
                try {
                    var prog = new Progress<string>(m => status.Text = m);
                    var (dest, summary) = await LauncherImporterService.ImportMrpackFileAsync(dlg.FileName, mcFolder, downloadRemoteMods: true, progress: prog);
                    importedAny = true;
                    status.Text = $"已全量导入 .mrpack 至：{dest}";
                    MessageBox.Show(win, summary, "整合包全量导入完成", MessageBoxButton.OK, MessageBoxImage.Information);
                } catch (Exception ex) {
                    status.Text = $"导入 .mrpack 失败：{ex.Message}";
                    MessageBox.Show(win, $"导入 .mrpack 失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                } finally {
                    btnImportMrpack.IsEnabled = true;
                }
            }
        };

        btnSyncOfficial.Click += (_, _) => {
            string? detected = LauncherImporterService.AutoDetectOfficialPclDir(currentBaseDir);
            if (detected is not null) {
                var res = MessageBox.Show(
                    win,
                    $"已自动检测到原版 PCL 数据目录：\n{detected}\n\n是否立即增量同步其中的 Setup.ini、Custom.xaml、Pictures、Musics？（未变化的大文件将自动跳过）\n（选「否」可手动指定其它目录）",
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
                Title = "选择原版 Plain Craft Launcher 2.exe（用于增量同步其同目录 PCL 配置/背景/音乐）",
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

        bodyHost.Child = root;
        RenderList(LauncherImporterService.AutoDiscoverInstances());
        win.ShowDialog();
        return importedAny;
    }

    // ==================== 9. 全盘自动迁移向导 ====================

    public static bool ShowAutoMigrationDialog(Window? owner, AutoMigrationService.ScanResult scan, string currentBaseDir) {
        bool migrated = false;
        var pal = GetPalette();
        var (win, bodyHost, status) = CreateThemedShell(
            owner, pal,
            "全盘放宽扫描与完整迁移向导",
            "自动扫描所有本地磁盘中的原版 PCL 目录、%APPDATA%\\PCL、注册表、.minecraft 与 JDK/JRE（已启用未变更文件增量跳过）",
            820, 620);

        var root = new DockPanel();
        var bottomBar = new StackPanel {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var btnRescan = MakeBtn("重新全盘扫描", pal);
        var btnSkip = MakeBtn("关闭", pal);
        var btnRun = MakeBtn("一键执行增量迁移", pal, isPrimary: true);
        bottomBar.Children.Add(btnRescan);
        bottomBar.Children.Add(btnSkip);
        bottomBar.Children.Add(btnRun);
        DockPanel.SetDock(bottomBar, Dock.Bottom);
        root.Children.Add(bottomBar);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var body = new StackPanel();
        scroll.Content = body;
        root.Children.Add(scroll);

        var chkPclDir = new CheckBox { IsChecked = true, FontWeight = FontWeights.SemiBold, Foreground = pal.TextDark };
        var comboPclDir = new ComboBox { Margin = new Thickness(22, 6, 0, 6), Padding = new Thickness(6, 4, 6, 4) };
        var txtPclDetail = new TextBlock { Margin = new Thickness(22, 2, 0, 0), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        body.Children.Add(WrapInSectionCard(pal, chkPclDir, comboPclDir, txtPclDetail));

        var chkAppData = new CheckBox { IsChecked = true, FontWeight = FontWeights.SemiBold, Foreground = pal.TextDark };
        var txtAppDataDetail = new TextBlock { Margin = new Thickness(22, 4, 0, 0), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        body.Children.Add(WrapInSectionCard(pal, chkAppData, txtAppDataDetail));

        var chkRegistryAndMc = new CheckBox { IsChecked = true, FontWeight = FontWeights.SemiBold, Foreground = pal.TextDark };
        var chkCleanDeadMc = new CheckBox { IsChecked = true, Content = "自动清理注册表中已不存在的失效游戏目录", Margin = new Thickness(22, 6, 0, 4), Foreground = pal.TextDark };
        var txtMcDetail = new TextBlock { Margin = new Thickness(22, 2, 0, 0), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        body.Children.Add(WrapInSectionCard(pal, chkRegistryAndMc, chkCleanDeadMc, txtMcDetail));

        var chkJava = new CheckBox { IsChecked = true, FontWeight = FontWeights.SemiBold, Foreground = pal.TextDark };
        var txtJavaDetail = new TextBlock { Margin = new Thickness(22, 4, 0, 0), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        body.Children.Add(WrapInSectionCard(pal, chkJava, txtJavaDetail));

        AutoMigrationService.ScanResult currentScan = scan;

        void Populate(AutoMigrationService.ScanResult s) {
            currentScan = s;
            comboPclDir.Items.Clear();
            foreach (string d in s.OfficialPclDirs) comboPclDir.Items.Add(d);
            if (comboPclDir.Items.Count > 0) {
                comboPclDir.SelectedIndex = 0;
                comboPclDir.Visibility = Visibility.Visible;
                chkPclDir.Content = $"1. 原版 PCL 数据目录（发现 {s.OfficialPclDirs.Count} 处）";
                txtPclDetail.Text = "增量同步 Setup.ini、Custom.xaml、Logo.png、Pictures、Musics、Help、JavaWrapper.jar、lib*.dll（大小与修改时间未变的文件自动跳过）。";
            } else {
                comboPclDir.Visibility = Visibility.Collapsed;
                chkPclDir.Content = "1. 原版 PCL 数据目录（当前目录已就绪）";
                txtPclDetail.Text = $"当前启动器数据目录：{Path.Combine(currentBaseDir, "PCL")}";
            }

            chkAppData.Content = $"2. 用户级运行数据（%APPDATA%\\PCL，现有 {s.CurrentAppDataFileCount} 个文件）";
            txtAppDataDetail.Text = s.BackupAppDataPclDirs.Count > 0
                ? $"路径：{s.CurrentAppDataPclDir}；同时发现备份目录 {s.BackupAppDataPclDirs[0]}，将自动补全缺失运行库。"
                : $"路径：{s.CurrentAppDataPclDir}（直接共享复用 authlib-injector.jar / config.json / lib*.dll）。";

            chkRegistryAndMc.Content = $"3. 注册表与 Minecraft 游戏目录（发现 {s.McFolders.Count} 个有效目录）";
            var mcLines = new List<string> { s.RegistryLoginSummary };
            foreach (var mc in s.McFolders) mcLines.Add("• " + mc.DisplayText);
            if (s.DeadRegisteredMcFolders.Count > 0) {
                mcLines.Add($"• 检测到 {s.DeadRegisteredMcFolders.Count} 个已失效登记路径：{string.Join("，", s.DeadRegisteredMcFolders)}");
                chkCleanDeadMc.Visibility = Visibility.Visible;
            } else {
                chkCleanDeadMc.Visibility = Visibility.Collapsed;
            }
            if (s.FoundRegBackupFiles.Count > 0) mcLines.Add($"• 发现注册表备份文件：{s.FoundRegBackupFiles[0]}");
            txtMcDetail.Text = string.Join(Environment.NewLine, mcLines);

            chkJava.Content = $"4. Java 运行环境（扫描到 {s.ValidJavaPaths.Count} 个有效 JDK/JRE）";
            var jLines = s.ValidJavaPaths.Take(8).Select(p => "• " + p).ToList();
            if (s.ValidJavaPaths.Count > 8) jLines.Add($"• ……共 {s.ValidJavaPaths.Count} 个");
            if (s.DeadJavaCount > 0) jLines.Add($"• 将清理原注册表中 {s.DeadJavaCount} 条已失效的 Java 缓存");
            if (jLines.Count == 0) jLines.Add("• 未检测到本地 Java，启动后可由 PCL 自动下载或扫描");
            txtJavaDetail.Text = string.Join(Environment.NewLine, jLines);
            status.Text = $"扫描就绪：{s.McFolders.Count} 个游戏目录，{s.ValidJavaPaths.Count} 个有效 Java 环境。";
        }

        btnRescan.Click += (_, _) => Populate(AutoMigrationService.BroadScan(currentBaseDir));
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
        bodyHost.Child = root;
        win.ShowDialog();
        return migrated;
    }

    // ==================== 主题化 UI 组件构建辅助方法 ====================

    private static (Window Win, Border BodyHost, TextBlock StatusText) CreateThemedShell(
        Window? owner, ThemePalette pal, string title, string subtitle, double width, double height) {

        var win = new Window {
            Title = title,
            Width = width,
            Height = height,
            MinWidth = 560,
            MinHeight = 400,
            WindowStartupLocation = owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Owner = owner,
            Background = pal.PageBg,
            FontFamily = new FontFamily("Microsoft YaHei UI")
        };

        var outer = new DockPanel();

        // 顶部跟随 PCL 主题渐变的标题横幅
        var header = new Border {
            Background = pal.HeaderGradient,
            Padding = new Thickness(20, 14, 20, 14)
        };
        var headerStack = new StackPanel();
        headerStack.Children.Add(new TextBlock {
            Text = title,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White
        });
        if (!string.IsNullOrWhiteSpace(subtitle)) {
            headerStack.Children.Add(new TextBlock {
                Text = subtitle,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            });
        }
        header.Child = headerStack;
        DockPanel.SetDock(header, Dock.Top);
        outer.Children.Add(header);

        // 底部状态栏
        var footer = new Border {
            Background = Brushes.White,
            BorderBrush = pal.BorderSoft,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(18, 8, 18, 8)
        };
        var statusText = new TextBlock {
            Text = "就绪",
            FontSize = 12,
            Foreground = pal.TextDark,
            TextWrapping = TextWrapping.Wrap
        };
        footer.Child = statusText;
        DockPanel.SetDock(footer, Dock.Bottom);
        outer.Children.Add(footer);

        // 主体容器
        var bodyHost = new Border { Padding = new Thickness(18, 14, 18, 14) };
        outer.Children.Add(bodyHost);

        win.Content = outer;
        return (win, bodyHost, statusText);
    }

    private static Border MakeItemCard(ThemePalette pal) {
        return new Border {
            Background = Brushes.White,
            BorderBrush = pal.BorderSoft,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 8)
        };
    }

    private static Border WrapInSectionCard(ThemePalette pal, params UIElement[] children) {
        var card = MakeItemCard(pal);
        var sp = new StackPanel();
        foreach (var c in children) sp.Children.Add(c);
        card.Child = sp;
        return card;
    }

    private static Border MakeEmptyCard(string message, ThemePalette pal) {
        var card = new Border {
            Background = Brushes.White,
            BorderBrush = pal.BorderSoft,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(24)
        };
        card.Child = new TextBlock {
            Text = message,
            Foreground = Brushes.DimGray,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        return card;
    }

    private static Border MakeBadge(string text, Brush bg, Brush fg) {
        return new Border {
            Background = bg,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock {
                Text = text,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = fg
            }
        };
    }

    private static TextBox MakeSearchBox(string placeholder, ThemePalette pal, double width) {
        var tb = new TextBox {
            Width = width,
            Padding = new Thickness(9, 5, 9, 5),
            Margin = new Thickness(0, 0, 8, 4),
            BorderBrush = pal.BorderSoft,
            BorderThickness = new Thickness(1),
            Background = Brushes.White,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = placeholder
        };
        return tb;
    }

    private static Button MakeBtn(string text, ThemePalette pal, bool isPrimary = false, bool isDanger = false) {
        Brush normalBg = isDanger
            ? new SolidColorBrush(Color.FromRgb(254, 235, 235))
            : (isPrimary ? pal.Accent : Brushes.White);
        Brush hoverBg = isDanger
            ? new SolidColorBrush(Color.FromRgb(252, 212, 212))
            : (isPrimary ? pal.AccentHover : pal.SurfaceSoft);
        Brush fg = isDanger
            ? new SolidColorBrush(Color.FromRgb(185, 28, 28))
            : (isPrimary ? Brushes.White : pal.TextDark);
        Brush border = isDanger
            ? new SolidColorBrush(Color.FromRgb(245, 190, 190))
            : (isPrimary ? pal.AccentDark : pal.BorderSoft);

        var template = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.Name = "BtnBorder";
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        contentFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        contentFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(contentFactory);
        template.VisualTree = borderFactory;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty, hoverBg));
        template.Triggers.Add(hoverTrigger);

        var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.48));
        template.Triggers.Add(disabledTrigger);

        return new Button {
            Content = text,
            Template = template,
            Background = normalBg,
            Foreground = fg,
            BorderBrush = border,
            FontWeight = isPrimary ? FontWeights.SemiBold : FontWeights.Normal,
            FontSize = 12.5,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 8, 4),
            Cursor = Cursors.Hand
        };
    }
}
