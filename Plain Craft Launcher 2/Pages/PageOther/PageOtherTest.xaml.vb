Public Class PageOtherTest

    Private _storageCts As CancellationTokenSource = Nothing
    Private _lastProbeSummary As DownloadDiagnosticsService.ProbeSummary = Nothing

    Private Sub PageOtherTest_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        TextAiBaseUrl.Text = Configs.AiApiBaseUrl.Get()
        TextAiApiKey.Text = Configs.AiApiKey.Get()
        TextAiModel.Text = Configs.AiModel.Get()
        CheckSyncServers.Checked = Configs.SyncServersEnabled.Get()
        CheckSyncOptions.Checked = Configs.SyncOptionsEnabled.Get()
        TextSyncKeys.Text = Configs.SyncOptionsKeys.Get()
        TextCfApiKey.Text = Configs.CurseForgeApiKey.Get()
    End Sub

#Region "快捷中心：多启动器导入、当前实例冲突预检、快照管理与 GitHub 更新"

    Private Sub BtnLauncherImport_Click(sender As Object, e As EventArgs) Handles BtnLauncherImport.Click
        If String.IsNullOrWhiteSpace(McFolderSelected) OrElse Not Directory.Exists(McFolderSelected) Then
            Hint("请先在版本选择页指定有效的 .minecraft 游戏文件夹！", HintType.Red)
            Return
        End If
        If ToolboxDialogs.ShowLauncherImporterDialog(FrmMain, McFolderSelected, Paths.Base) Then
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
            Hint("已刷新版本列表！", HintType.Green)
        End If
    End Sub

    Private Sub BtnQuickModDeps_Click(sender As Object, e As EventArgs) Handles BtnQuickModDeps.Click
        If McInstanceSelected Is Nothing Then
            Hint("请先在主界面选择一个 Minecraft 实例！", HintType.Red)
            Return
        End If
        Dim loaderHint As String = ""
        If (McInstanceSelected.Version.ModLoaders And ModLoaders.NeoForge) <> 0 Then
            loaderHint = "NeoForge"
        ElseIf (McInstanceSelected.Version.ModLoaders And ModLoaders.Forge) <> 0 Then
            loaderHint = "Forge"
        ElseIf (McInstanceSelected.Version.ModLoaders And ModLoaders.Fabric) <> 0 Then
            loaderHint = "Fabric"
        End If
        ToolboxDialogs.ShowModDependencyDialog(FrmMain, McInstanceSelected.Name, McInstanceSelected.PathIndie, loaderHint)
    End Sub

    Private Sub BtnQuickSnapshots_Click(sender As Object, e As EventArgs) Handles BtnQuickSnapshots.Click
        If McInstanceSelected Is Nothing Then
            Hint("请先在主界面选择一个 Minecraft 实例！", HintType.Red)
            Return
        End If
        ToolboxDialogs.ShowSnapshotManagerDialog(FrmMain, McInstanceSelected.Name, McInstanceSelected.PathIndie)
    End Sub

    Private Sub BtnCheckGithubUpdate_Click(sender As Object, e As EventArgs) Handles BtnCheckGithubUpdate.Click
        UpdateCheckByButton()
    End Sub

#End Region

#Region "AI 崩溃分析配置"

    Private Sub BtnAiSave_Click(sender As Object, e As EventArgs) Handles BtnAiSave.Click
        Configs.AiApiBaseUrl.Set(If(String.IsNullOrWhiteSpace(TextAiBaseUrl.Text), "https://api.openai.com/v1", TextAiBaseUrl.Text.Trim()))
        Configs.AiApiKey.Set(If(TextAiApiKey.Text, "").Trim())
        Configs.AiModel.Set(If(String.IsNullOrWhiteSpace(TextAiModel.Text), "gpt-4o-mini", TextAiModel.Text.Trim()))
        Hint("AI 崩溃分析配置已保存！", HintType.Green)
    End Sub

    Private Async Sub BtnAiTest_Click(sender As Object, e As EventArgs) Handles BtnAiTest.Click
        BtnAiSave_Click(sender, e)
        BtnAiTest.IsEnabled = False
        Hint("正在测试 AI 接口连通性……")
        Try
            Dim res = Await CrashAiAndLogShare.TestAiConnectionAsync(Configs.AiApiBaseUrl.Get(), Configs.AiApiKey.Get(), Configs.AiModel.Get())
            If res.Success Then
                Hint("AI 接口连接成功！", HintType.Green)
                MyMsgBox("模型返回：" & res.Content, "AI 连通性测试成功")
            Else
                Hint("AI 接口连接失败！", HintType.Red)
                MyMsgBox(res.Error, "AI 连通性测试失败", IsWarn:=True)
            End If
        Catch ex As Exception
            Hint("测试异常：" & ex.Message, HintType.Red)
        Finally
            BtnAiTest.IsEnabled = True
        End Try
    End Sub

#End Region

#Region "跨实例配置与服务器同步"

    Private Shared Function GetSyncDir() As String
        Return Path.Combine(Paths.Base, "PCL", "Sync")
    End Function

    Private Sub BtnSyncSave_Click(sender As Object, e As EventArgs) Handles BtnSyncSave.Click
        Configs.SyncServersEnabled.Set(CheckSyncServers.Checked)
        Configs.SyncOptionsEnabled.Set(CheckSyncOptions.Checked)
        Configs.SyncOptionsKeys.Set(If(String.IsNullOrWhiteSpace(TextSyncKeys.Text), InstanceSyncService.DefaultOptionKeys, TextSyncKeys.Text.Trim()))
        Hint("跨实例同步设置已保存！", HintType.Green)
    End Sub

    Private Sub BtnSyncSeed_Click(sender As Object, e As EventArgs) Handles BtnSyncSeed.Click
        If McInstanceSelected Is Nothing Then
            Hint("请先选择一个 Minecraft 实例！", HintType.Red)
            Return
        End If
        BtnSyncSave_Click(sender, e)
        Dim msg = InstanceSyncService.SeedFromInstance(McInstanceSelected.PathIndie, GetSyncDir(), Configs.SyncOptionsKeys.Get())
        Hint(msg, HintType.Green)
    End Sub

    Private Sub BtnSyncOpenDir_Click(sender As Object, e As EventArgs) Handles BtnSyncOpenDir.Click
        Dim dir = GetSyncDir()
        DirectoryUtils.Create(dir)
        OpenExplorer(dir)
    End Sub

#End Region

#Region "下载源测速、CurseForge 密钥配置与手动导包"

    Private Sub BtnCfKeySave_Click(sender As Object, e As EventArgs) Handles BtnCfKeySave.Click
        Dim key As String = If(TextCfApiKey.Text, "").Trim()
        Configs.CurseForgeApiKey.Set(key)
        RefreshCurseForgeApiKey()
        If String.IsNullOrEmpty(key) Then
            Hint("已清空自定义密钥，CurseForge 请求将自动优先走 MCIM 镜像源！", HintType.Green)
        Else
            Hint("CurseForge API Key 已保存并立即生效！", HintType.Green)
        End If
    End Sub

    Private Async Sub BtnMirrorProbe_Click(sender As Object, e As EventArgs) Handles BtnMirrorProbe.Click
        BtnMirrorProbe.IsEnabled = False
        BtnMirrorApply.IsEnabled = False
        LabProbeResult.Text = "正在并发测试各下载源延迟，请稍候……"
        Try
            Dim summary = Await DownloadDiagnosticsService.ProbeMirrorsAsync()
            _lastProbeSummary = summary
            Dim lines As New List(Of String)
            For Each r In summary.Results
                lines.Add($"• {r.Name}：{r.StatusText}")
            Next
            lines.Add("")
            lines.Add("推荐方案：" & summary.RecommendationText)
            LabProbeResult.Text = String.Join(vbCrLf, lines)
            BtnMirrorApply.IsEnabled = True
            Hint("下载源测速完成！", HintType.Green)
        Catch ex As Exception
            LabProbeResult.Text = "测速失败：" & ex.Message
            Hint("测速失败：" & ex.Message, HintType.Red)
        Finally
            BtnMirrorProbe.IsEnabled = True
        End Try
    End Sub

    Private Sub BtnMirrorApply_Click(sender As Object, e As EventArgs) Handles BtnMirrorApply.Click
        If _lastProbeSummary Is Nothing Then Return
        Settings.Set("ToolDownloadSource", _lastProbeSummary.RecommendedSourceIndex)
        Settings.Set("ToolDownloadVersion", _lastProbeSummary.RecommendedSourceIndex)
        Hint("已应用推荐下载源配置！", HintType.Green)
    End Sub

    Private Sub BtnCfManualImport_Click(sender As Object, e As EventArgs) Handles BtnCfManualImport.Click
        If McInstanceSelected Is Nothing Then
            Hint("请先选择一个 Minecraft 实例！", HintType.Red)
            Return
        End If
        Dim files = Dialogs.SelectFile("选择手动下载的 Mod / 资源包", True, filter:={({"jar", "zip"}, "Minecraft Mod/资源文件")})
        If files Is Nothing OrElse Not files.Any() Then Return
        Dim targetDir = Path.Combine(McInstanceSelected.PathIndie, "mods")
        Dim res = DownloadDiagnosticsService.ImportManualFiles(files, targetDir)
        Dim msg = $"已校验并导入 {res.Imported} 个文件到 {McInstanceSelected.Name}\mods。"
        If res.Skipped.Count > 0 Then msg &= vbCrLf & "跳过：" & String.Join("；", res.Skipped)
        Hint(msg, If(res.Imported > 0, HintType.Green, HintType.Blue))
    End Sub

    Private Sub BtnCfScanDownloads_Click(sender As Object, e As EventArgs) Handles BtnCfScanDownloads.Click
        If McInstanceSelected Is Nothing Then
            Hint("请先选择一个 Minecraft 实例！", HintType.Red)
            Return
        End If
        Dim recent = DownloadDiagnosticsService.FindRecentDownloadedJars(30)
        If recent.Count = 0 Then
            Hint("系统「下载」目录最近 30 分钟内未发现 .jar 文件。", HintType.Blue)
            Return
        End If
        Dim names = String.Join(vbCrLf & "• ", recent.Select(Function(p) Path.GetFileName(p)))
        If MyMsgBox($"在系统「下载」目录发现 {recent.Count} 个近期 .jar 文件，是否全部校验并导入到实例「{McInstanceSelected.Name}」的 mods 目录？" & vbCrLf & vbCrLf & "• " & names,
                    "导入手动下载的 Mod", "立即导入", "取消") <> 1 Then Return
        Dim res = DownloadDiagnosticsService.ImportManualFiles(recent, Path.Combine(McInstanceSelected.PathIndie, "mods"))
        Hint($"已成功导入 {res.Imported} 个 Mod！", HintType.Green)
    End Sub

#End Region

#Region "存储空间分析与一键清理"

    Private Async Sub BtnStorageScan_Click(sender As Object, e As EventArgs) Handles BtnStorageScan.Click
        If String.IsNullOrWhiteSpace(McFolderSelected) OrElse Not Directory.Exists(McFolderSelected) Then
            Hint("未找到有效的 .minecraft 文件夹！", HintType.Red)
            Return
        End If
        _storageCts?.Cancel()
        _storageCts = New CancellationTokenSource()
        BtnStorageScan.IsEnabled = False
        BtnStorageCancel.IsEnabled = True
        LabStorageSummary.Text = "正在扫描目录占用，请稍候……"
        Try
            Dim prog = New Progress(Of String)(Sub(m) LabStorageSummary.Text = m)
            Dim report = Await StorageAnalyzerService.AnalyzeAsync(McFolderSelected, PathTemp, prog, _storageCts.Token)
            Dim sb As New StringBuilder()
            sb.AppendLine($"扫描完成：总计占用 {report.TotalDisplay}，可安全清理约 {report.CleanableDisplay}。")
            sb.AppendLine("")
            For Each entry In report.Entries.Take(12)
                sb.AppendLine($"• [{entry.Category}] {entry.Name}：{entry.SizeDisplay}（{entry.FileCount} 个文件）")
            Next
            If report.Entries.Count > 12 Then
                sb.AppendLine($"……另有 {report.Entries.Count - 12} 项较小目录。")
            End If
            LabStorageSummary.Text = sb.ToString().TrimEnd()
            Hint("存储空间扫描完成！", HintType.Green)
        Catch ex As OperationCanceledException
            LabStorageSummary.Text = "已取消存储扫描。"
            Hint("已取消扫描。", HintType.Blue)
        Catch ex As Exception
            LabStorageSummary.Text = "扫描失败：" & ex.Message
            Hint("扫描失败：" & ex.Message, HintType.Red)
        Finally
            BtnStorageScan.IsEnabled = True
            BtnStorageCancel.IsEnabled = False
        End Try
    End Sub

    Private Sub BtnStorageCancel_Click(sender As Object, e As EventArgs) Handles BtnStorageCancel.Click
        _storageCts?.Cancel()
    End Sub

    Private Async Sub BtnStorageClean_Click(sender As Object, e As EventArgs) Handles BtnStorageClean.Click
        If MyMsgBox("将安全清理以下内容：" & vbCrLf &
                    "• 各实例与全局的过期压缩日志（*.log.gz）" & vbCrLf &
                    "• 超过 14 天的历史崩溃报告（crash-reports）" & vbCrLf &
                    "• PCL 临时下载与缓存文件" & vbCrLf & vbCrLf &
                    "不会删除任何存档、Mod、资源包、光影或截图。是否继续？", "确认安全清理", "开始清理", "取消") <> 1 Then Return
        BtnStorageClean.IsEnabled = False
        Try
            Dim res = Await StorageAnalyzerService.CleanSafeGarbageAsync(McFolderSelected, PathTemp)
            Dim msg = $"清理完成：共清理 {res.DeletedFiles} 个文件，释放空间 {WorldAndScreenshotService.FormatBytes(res.FreedBytes)}。"
            LabStorageSummary.Text = msg
            Hint(msg, HintType.Green)
        Catch ex As Exception
            Hint("清理失败：" & ex.Message, HintType.Red)
        Finally
            BtnStorageClean.IsEnabled = True
        End Try
    End Sub

#End Region

#Region "保留上游公开静态接口兼容"

    Public Shared Sub StartCustomDownload(Url As String, FileName As String, Optional Folder As String = Nothing)
        Hint("请前往「更多 → 百宝箱」使用下载诊断与手动导入工具。")
    End Sub
    Public Shared Sub Jrrp()
        Hint("今日运势：祝你挖矿必出钻石，开服永不崩溃！")
    End Sub
    Public Shared Sub RubbishClear()
        Task.Run(Async Function()
                     Dim res = Await StorageAnalyzerService.CleanSafeGarbageAsync(McFolderSelected, PathTemp)
                     Hint($"已安全清理 {res.DeletedFiles} 个缓存/旧日志文件，释放 {WorldAndScreenshotService.FormatBytes(res.FreedBytes)}！", HintType.Green)
                 End Function)
    End Sub
    Public Shared Sub MemoryOptimize(ShowHint As Boolean)
        GC.Collect()
        GC.WaitForPendingFinalizers()
        If ShowHint Then Hint("已执行启动器内存回收！", HintType.Green)
    End Sub
    Public Shared Sub MemoryOptimizeInternal(ShowHint As Boolean)
        MemoryOptimize(ShowHint)
    End Sub
    Public Shared Function GetRandomCave() As String
        Return "你可以在「更多 → 百宝箱」配置 AI 崩溃分析、大整合包冲突预检与配置快照。"
    End Function
    Public Shared Function GetRandomHint() As String
        Return "在版本总览页可直接运行 Mod 依赖与冲突预检、创建轻量快照或管理存档与截图。"
    End Function
    Public Shared Function GetRandomPresetHint() As String
        Return GetRandomHint()
    End Function

#End Region

End Class
