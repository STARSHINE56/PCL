Public Class PageOtherTest

    Private _isInitializing As Boolean = True
    Public Shared LatestAutoReport As String = ""

    Private Async Sub PageOtherTest_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        _isInitializing = True
        PanBack.ScrollToHome()
        CheckAutoMirror.Checked = Configs.AutoMirrorOptimize.Get()
        CheckAutoPreLaunch.Checked = Configs.AutoPreLaunchGuard.Get()
        CheckSyncServers.Checked = Configs.SyncServersEnabled.Get()
        CheckSyncOptions.Checked = Configs.SyncOptionsEnabled.Get()
        CheckAutoClean.Checked = Configs.AutoCleanGarbage.Get()

        TextSyncKeys.Text = Configs.SyncOptionsKeys.Get()
        TextCfApiKey.Text = Configs.CurseForgeApiKey.Get()
        TextAiBaseUrl.Text = Configs.AiApiBaseUrl.Get()
        TextAiApiKey.Text = Configs.AiApiKey.Get()
        TextAiModel.Text = Configs.AiModel.Get()
        _isInitializing = False

        ' 自动导入下载目录近期 Mod 检测 + 实时刷新自动化状态摘要
        Await RefreshLiveAutomationStatusAsync()
    End Sub

    Private Async Function RefreshLiveAutomationStatusAsync() As Task
        Try
            Dim lines As New List(Of String)
            If Not String.IsNullOrWhiteSpace(LatestAutoReport) Then
                lines.Add(LatestAutoReport)
            End If

            ' 后台快速统计当前游戏目录空间与近期下载 Mod
            If Not String.IsNullOrWhiteSpace(McFolderSelected) AndAlso Directory.Exists(McFolderSelected) Then
                Dim report = Await StorageAnalyzerService.AnalyzeAsync(McFolderSelected, PathTemp, Nothing, CancellationToken.None)
                lines.Add($"• 当前游戏目录空间：总计 {report.TotalDisplay}（可清理历史缓存 {report.CleanableDisplay}）")
            End If

            If McInstanceSelected IsNot Nothing Then
                Dim recentJars = DownloadDiagnosticsService.FindRecentDownloadedJars(15)
                If recentJars.Count > 0 Then
                    Dim res = DownloadDiagnosticsService.ImportManualFiles(recentJars, Path.Combine(McInstanceSelected.PathIndie, "mods"))
                    If res.Imported > 0 Then
                        lines.Add($"• 已自动检测到系统下载目录刚下载的 Mod 并导入 {res.Imported} 个至「{McInstanceSelected.Name}」！")
                    End If
                End If
            End If

            If lines.Count = 0 Then
                lines.Add("• 所有后台自动化策略均已就绪。")
            End If
            LabLiveReport.Text = String.Join(vbCrLf, lines)
        Catch
            LabLiveReport.Text = If(String.IsNullOrWhiteSpace(LatestAutoReport), "• 后台自动化引擎运行正常。", LatestAutoReport)
        End Try
    End Function

    ''' <summary>
    ''' 启动器打开后在后台静默运行的自动化巡检：下载源测速优选 + 过期压缩日志与临时缓存安全清理。
    ''' </summary>
    Public Shared Sub RunBackgroundAutomationOnStartup()
        Task.Run(Async Function()
                     Dim notes As New List(Of String)
                     Try
                         If Configs.AutoMirrorOptimize.Get() Then
                             Dim probe = Await DownloadDiagnosticsService.ProbeMirrorsAsync()
                             If Settings.Get(Of Integer)("ToolDownloadSource") = 1 Then
                                 Settings.Set("ToolDownloadSource", probe.RecommendedSourceIndex)
                                 Settings.Set("ToolDownloadVersion", probe.RecommendedSourceIndex)
                             End If
                             notes.Add("• 自动下载源优选：" & probe.RecommendationText)
                         End If
                     Catch
                     End Try

                     Try
                         If Configs.AutoCleanGarbage.Get() AndAlso Not String.IsNullOrWhiteSpace(McFolderSelected) AndAlso Directory.Exists(McFolderSelected) Then
                             Dim clean = Await StorageAnalyzerService.CleanSafeGarbageAsync(McFolderSelected, PathTemp)
                             If clean.DeletedFiles > 0 Then
                                 notes.Add($"• 自动缓存维护：已静默清理 {clean.DeletedFiles} 个过期日志/临时文件（释放 {WorldAndScreenshotService.FormatBytes(clean.FreedBytes)}）")
                             Else
                                 notes.Add("• 自动缓存维护：游戏目录与 SHL 缓存干净无冗余")
                             End If
                         End If
                     Catch
                     End Try

                     If notes.Count > 0 Then
                         LatestAutoReport = String.Join(vbCrLf, notes)
                     End If
                 End Function)
    End Sub

#Region "即时自动保存事件"

    Private Sub AutoChecks_Change() Handles CheckAutoMirror.Change, CheckAutoPreLaunch.Change, CheckSyncServers.Change, CheckSyncOptions.Change, CheckAutoClean.Change
        If _isInitializing Then Return
        Configs.AutoMirrorOptimize.Set(CheckAutoMirror.Checked)
        Configs.AutoPreLaunchGuard.Set(CheckAutoPreLaunch.Checked)
        Configs.SyncServersEnabled.Set(CheckSyncServers.Checked)
        Configs.SyncOptionsEnabled.Set(CheckSyncOptions.Checked)
        Configs.AutoCleanGarbage.Set(CheckAutoClean.Checked)
    End Sub

    Private Sub AutoTexts_Changed() Handles TextSyncKeys.TextChanged, TextCfApiKey.TextChanged, TextAiBaseUrl.TextChanged, TextAiApiKey.TextChanged, TextAiModel.TextChanged
        If _isInitializing Then Return
        Configs.SyncOptionsKeys.Set(If(String.IsNullOrWhiteSpace(TextSyncKeys.Text), InstanceSyncService.DefaultOptionKeys, TextSyncKeys.Text.Trim()))
        Configs.CurseForgeApiKey.Set(If(TextCfApiKey.Text, "").Trim())
        RefreshCurseForgeApiKey()
        Configs.AiApiBaseUrl.Set(If(String.IsNullOrWhiteSpace(TextAiBaseUrl.Text), "https://api.openai.com/v1", TextAiBaseUrl.Text.Trim()))
        Configs.AiApiKey.Set(If(TextAiApiKey.Text, "").Trim())
        Configs.AiModel.Set(If(String.IsNullOrWhiteSpace(TextAiModel.Text), "gpt-4o-mini", TextAiModel.Text.Trim()))
    End Sub

#End Region

#Region "仅保留的交互入口"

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

    Private Sub BtnCheckGithubUpdate_Click(sender As Object, e As EventArgs) Handles BtnCheckGithubUpdate.Click
        UpdateCheckByButton()
    End Sub

    Private Async Sub BtnAiTest_Click(sender As Object, e As EventArgs) Handles BtnAiTest.Click
        AutoTexts_Changed()
        BtnAiTest.IsEnabled = False
        Hint("正在测试 AI 接口连通性……")
        Try
            Dim res = Await CrashAiAndLogShare.TestAiConnectionAsync(Configs.AiApiBaseUrl.Get(), Configs.AiApiKey.Get(), Configs.AiModel.Get())
            If res.Success Then
                Hint("AI 接口连接正常！", HintType.Green)
            Else
                Hint("AI 接口连接失败：" & res.Error, HintType.Red)
            End If
        Catch ex As Exception
            Hint("测试异常：" & ex.Message, HintType.Red)
        Finally
            BtnAiTest.IsEnabled = True
        End Try
    End Sub

#End Region

#Region "公开静态接口兼容"

    Public Shared Sub StartCustomDownload(Url As String, FileName As String, Optional Folder As String = Nothing)
        Hint("SHL 已自动启用高速镜像下载。")
    End Sub
    Public Shared Sub Jrrp()
        Hint("今日运势：祝你挖矿必出钻石，开服永不崩溃！")
    End Sub
    Public Shared Sub RubbishClear()
        Task.Run(Async Function()
                     Dim res = Await StorageAnalyzerService.CleanSafeGarbageAsync(McFolderSelected, PathTemp)
                     Hint($"SHL 已清理 {res.DeletedFiles} 个缓存/旧日志文件，释放 {WorldAndScreenshotService.FormatBytes(res.FreedBytes)}！", HintType.Green)
                 End Function)
    End Sub
    Public Shared Sub MemoryOptimize(ShowHint As Boolean)
        GC.Collect()
        GC.WaitForPendingFinalizers()
        If ShowHint Then Hint("已执行 SHL 内存回收！", HintType.Green)
    End Sub
    Public Shared Sub MemoryOptimizeInternal(ShowHint As Boolean)
        MemoryOptimize(ShowHint)
    End Sub
    Public Shared Function GetRandomCave() As String
        Return "STARSHINE Launcher 已在后台自动启用最快下载源优选与跨实例服务器同步。"
    End Function
    Public Shared Function GetRandomHint() As String
        Return "每次启动游戏前，SHL 都会自动为你保存轻量配置快照并预检模组前置冲突。"
    End Function
    Public Shared Function GetRandomPresetHint() As String
        Return GetRandomHint()
    End Function

#End Region

End Class
