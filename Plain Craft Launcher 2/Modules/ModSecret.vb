'由于包含加解密等安全信息，本文件中的部分代码已被删除

Friend Module ModSecret

    '标注 PCL 的不同分支，仅用于替换标记
    Public Const VersionBranchMain As String = "OpenSource"
    '在开源版的注册表与常规版的注册表隔离，以防数据冲突
    Public Const RegFolder As String = "PCL"
    '用于微软登录的 ClientId
    Public OAuthClientId As String = If(String.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PCL_MS_CLIENT_ID")), "c36a9fb6-4f2a-41ff-90bd-ae7cc92031eb", Environment.GetEnvironmentVariable("PCL_MS_CLIENT_ID").Trim())
    'CurseForge API Key
    Public CurseForgeAPIKey As String = ResolveCurseForgeApiKey()
    Public Function ResolveCurseForgeApiKey() As String
        Try
            Dim saved As String = PCLCS.Configs.CurseForgeApiKey.Get()
            If Not String.IsNullOrWhiteSpace(saved) Then Return saved.Trim()
        Catch
        End Try
        Dim envKey As String = Environment.GetEnvironmentVariable("PCL_CURSEFORGE_API_KEY")
        Return If(String.IsNullOrWhiteSpace(envKey), "", envKey.Trim())
    End Function
    Public Sub RefreshCurseForgeApiKey()
        CurseForgeAPIKey = ResolveCurseForgeApiKey()
    End Sub
    '用于匿名数据收集的腾讯云日志服务上报 URL，形如 https://{region}.cls.tencentcs.com/track?topic_id={topic_id}
    Public Const ClsBaseUrl As String = ""

#Region "网络鉴权"

    Public Const RestrictMcDownload As Boolean = False
    Friend Function SecretCdnSign(UrlWithMark As String) As String
        If Not UrlWithMark.EndsWithF("{CDN}") Then Return UrlWithMark
        Return UrlWithMark.Replace("{CDN}", "").Replace(" ", "%20")
    End Function
    ''' <summary>
    ''' 设置 Headers 的 UA、Referer。
    ''' </summary>
    Friend Sub SecretHeadersSign(Url As String, ByRef Req As HttpRequestMessage, Optional SimulateBrowserHeaders As Boolean = False)
        If Not Req.Headers.UserAgent.Any Then
            If Url.Contains("baidupcs.com") OrElse Url.Contains("baidu.com") Then
                Req.Headers.Add("User-Agent", "LogStatistic")  '#4951
            ElseIf SimulateBrowserHeaders Then
                Req.Headers.Add("User-Agent", $"PCL2/{VersionBaseName}.{CInt(BuildType)} Mozilla/5.0 AppleWebKit/537.36 Chrome/63.0.3239.132 Safari/537.36")
            Else
                Req.Headers.Add("User-Agent", $"PCL2/{VersionBaseName}.{CInt(BuildType)}")
            End If
        End If
        If Not SimulateBrowserHeaders Then Req.Headers.Add("Referer", $"http://{VersionCode}.open.pcl2.server/")
        If (Url.Contains("api.curseforge.com") OrElse Url.Contains("forgecdn.net")) AndAlso Not String.IsNullOrWhiteSpace(CurseForgeAPIKey) Then Req.Headers.Add("x-api-key", CurseForgeAPIKey)
    End Sub

#End Region

#Region "主题"

    Public Color1 As New MyColor(52, 61, 74)
    Public Color2 As New MyColor(11, 91, 203)
    Public Color3 As New MyColor(19, 112, 243)
    Public Color4 As New MyColor(72, 144, 245)
    Public Color5 As New MyColor(150, 192, 249)
    Public Color6 As New MyColor(213, 230, 253)
    Public Color7 As New MyColor(222, 236, 253)
    Public Color8 As New MyColor(234, 242, 254)
    Public ColorBg0 As New MyColor(150, 192, 249)
    Public ColorBg1 As New MyColor(190, Color7)
    Public ColorGray1 As New MyColor(64, 64, 64)
    Public ColorGray2 As New MyColor(115, 115, 115)
    Public ColorGray3 As New MyColor(140, 140, 140)
    Public ColorGray4 As New MyColor(166, 166, 166)
    Public ColorGray5 As New MyColor(204, 204, 204)
    Public ColorGray6 As New MyColor(235, 235, 235)
    Public ColorGray7 As New MyColor(240, 240, 240)
    Public ColorGray8 As New MyColor(245, 245, 245)
    Public ColorSemiTransparent As New MyColor(1, Color8)

    Public ThemeNow As Integer = -1
    Public ColorHue As Integer = 210, ColorSat As Integer = 85, ColorLightAdjust As Integer = 0, ColorHueTopbarDelta As OneOf(Of Integer, Integer()) = 0
    Public ThemeDontClick As Integer = 0

    Public Sub ThemeRefresh(Optional NewTheme As Integer = -1)
        Try
            If ThemeNow = NewTheme AndAlso NewTheme >= 0 AndAlso NewTheme <> 14 Then Return
            If NewTheme >= 0 Then ThemeNow = NewTheme

            Select Case ThemeNow
                Case 0 '龙猫蓝
                    ColorHue = 210 : ColorSat = 85 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                Case 1 '甜柠青
                    ColorHue = 185 : ColorSat = 80 : ColorLightAdjust = -4 : ColorHueTopbarDelta = 10
                Case 2 '小草绿
                    ColorHue = 125 : ColorSat = 55 : ColorLightAdjust = -4 : ColorHueTopbarDelta = 12
                Case 3 '菠萝黄
                    ColorHue = 46 : ColorSat = 85 : ColorLightAdjust = -6 : ColorHueTopbarDelta = 12
                Case 4 '橡木棕
                    ColorHue = 28 : ColorSat = 55 : ColorLightAdjust = -4 : ColorHueTopbarDelta = 8
                Case 5 '玄素黑
                    ColorHue = 210 : ColorSat = 5 : ColorLightAdjust = -10 : ColorHueTopbarDelta = 0
                Case 6 '铁杆粉
                    ColorHue = 340 : ColorSat = 80 : ColorLightAdjust = 4 : ColorHueTopbarDelta = 15
                Case 7 '神秘紫
                    ColorHue = 270 : ColorSat = 70 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 15
                Case 8 '秋仪金
                    ColorHue = 42 : ColorSat = 85 : ColorLightAdjust = -4 : ColorHueTopbarDelta = 18
                Case 9 '活跃橙
                    ColorHue = 22 : ColorSat = 88 : ColorLightAdjust = -2 : ColorHueTopbarDelta = 15
                Case 10 '跳票红
                    ColorHue = 2 : ColorSat = 80 : ColorLightAdjust = -2 : ColorHueTopbarDelta = 12
                Case 11 '极客蓝
                    ColorHue = 225 : ColorSat = 88 : ColorLightAdjust = -6 : ColorHueTopbarDelta = 25
                Case 12 '滑稽彩
                    ColorHue = 48 : ColorSat = 90 : ColorLightAdjust = -5 : ColorHueTopbarDelta = New Integer() {-35, 0, 35}
                Case 13 '欧皇彩
                    ColorHue = 38 : ColorSat = 90 : ColorLightAdjust = -4 : ColorHueTopbarDelta = New Integer() {-25, 0, 45}
                Case 14 '自定义
                    ColorHue = Settings.Get(Of Integer)("UiLauncherHue")
                    ColorSat = Settings.Get(Of Integer)("UiLauncherSat")
                    ColorLightAdjust = Settings.Get(Of Integer)("UiLauncherLight") - 20
                    ColorHueTopbarDelta = Settings.Get(Of Integer)("UiLauncherDelta") - 90
                Case Else
                    ColorHue = 210 : ColorSat = 85 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
            End Select

            Color1 = New MyColor().FromHSL2(ColorHue, ColorSat * 0.2, 25 + ColorLightAdjust * 0.3)
            Color2 = New MyColor().FromHSL2(ColorHue, ColorSat, 45 + ColorLightAdjust)
            Color3 = New MyColor().FromHSL2(ColorHue, ColorSat, 55 + ColorLightAdjust)
            Color4 = New MyColor().FromHSL2(ColorHue, ColorSat, 65 + ColorLightAdjust)
            Color5 = New MyColor().FromHSL2(ColorHue, ColorSat, 80 + ColorLightAdjust * 0.4)
            Color6 = New MyColor().FromHSL2(ColorHue, ColorSat, 91 + ColorLightAdjust * 0.1)
            Color7 = New MyColor().FromHSL2(ColorHue, ColorSat, 95)
            Color8 = New MyColor().FromHSL2(ColorHue, ColorSat, 97)
            ColorBg0 = Color4 * 0.4 + Color5 * 0.4 + ColorGray4 * 0.2
            ColorBg1 = New MyColor(190, Color7)

            ColorSemiTransparent = New MyColor(1, Color8)
            Application.Current.Resources("ColorBrush1") = New SolidColorBrush(Color1)
            Application.Current.Resources("ColorBrush2") = New SolidColorBrush(Color2)
            Application.Current.Resources("ColorBrush3") = New SolidColorBrush(Color3)
            Application.Current.Resources("ColorBrush4") = New SolidColorBrush(Color4)
            Application.Current.Resources("ColorBrush5") = New SolidColorBrush(Color5)
            Application.Current.Resources("ColorBrush6") = New SolidColorBrush(Color6)
            Application.Current.Resources("ColorBrush7") = New SolidColorBrush(Color7)
            Application.Current.Resources("ColorBrush8") = New SolidColorBrush(Color8)
            Application.Current.Resources("ColorBrushBg0") = New SolidColorBrush(ColorBg0)
            Application.Current.Resources("ColorBrushBg1") = New SolidColorBrush(ColorBg1)
            Application.Current.Resources("ColorObject1") = CType(Color1, Color)
            Application.Current.Resources("ColorObject2") = CType(Color2, Color)
            Application.Current.Resources("ColorObject3") = CType(Color3, Color)
            Application.Current.Resources("ColorObject4") = CType(Color4, Color)
            Application.Current.Resources("ColorObject5") = CType(Color5, Color)
            Application.Current.Resources("ColorObject6") = CType(Color6, Color)
            Application.Current.Resources("ColorObject7") = CType(Color7, Color)
            Application.Current.Resources("ColorObject8") = CType(Color8, Color)
            Application.Current.Resources("ColorObjectBg0") = CType(ColorBg0, Color)
            Application.Current.Resources("ColorObjectBg1") = CType(ColorBg1, Color)
            ThemeRefreshMain()
        Catch ex As Exception
            Logger.Error(ex, "刷新主题颜色失败", LogBehavior.Toast)
        End Try
    End Sub
    Public Sub ThemeRefreshMain()
        RunInUi(
        Sub()
            If Not FrmMain.IsLoaded Then Return
            '顶部条背景
            Dim Brush = New LinearGradientBrush With {.EndPoint = New Point(1, 0), .StartPoint = New Point(0, 0)}
            Dim Deltas = ColorHueTopbarDelta.Switch(Function(d) New Integer() {-d, 0, d}, Function(d) d)
            Brush.GradientStops.Add(New GradientStop With {.Offset = 0, .Color = New MyColor().FromHSL2(ColorHue + Deltas(0), ColorSat, 48 + ColorLightAdjust)})
            Brush.GradientStops.Add(New GradientStop With {.Offset = 0.5, .Color = New MyColor().FromHSL2(ColorHue + Deltas(1), ColorSat, 54 + ColorLightAdjust)})
            Brush.GradientStops.Add(New GradientStop With {.Offset = 1, .Color = New MyColor().FromHSL2(ColorHue + Deltas(2), ColorSat, 48 + ColorLightAdjust)})
            FrmMain.PanTitle.Background = Brush
            FrmMain.PanTitle.Background.Freeze()
            '主页面背景
            If Settings.Get(Of Boolean)("UiBackgroundColorful") Then
                Brush = New LinearGradientBrush With {.EndPoint = New Point(0.1, 1), .StartPoint = New Point(0.9, 0)}
                Brush.GradientStops.Add(New GradientStop With {.Offset = -0.1, .Color = New MyColor().FromHSL2(ColorHue - 15, ColorSat * 0.8, 91)})
                Brush.GradientStops.Add(New GradientStop With {.Offset = 0.4, .Color = New MyColor().FromHSL2(ColorHue, ColorSat * 0.8, 91)})
                Brush.GradientStops.Add(New GradientStop With {.Offset = 1.1, .Color = New MyColor().FromHSL2(ColorHue + 15, ColorSat * 0.8, 91)})
                FrmMain.PanForm.Background = Brush
            Else
                FrmMain.PanForm.Background = New MyColor(245, 245, 245)
            End If
            FrmMain.PanForm.Background.Freeze()
        End Sub)
    End Sub
    Friend Sub ThemeCheckAll(EffectSetup As Boolean)
        If Not EffectSetup OrElse FrmSetupUI Is Nothing Then Return
        RunInUi(Sub()
                    FrmSetupUI.PanLauncherHide.Visibility = Visibility.Collapsed
                    For Each ctrl In FrmSetupUI.PanLauncherTheme.Children
                        If TypeOf ctrl Is MyRadioBox Then
                            Dim rb = CType(ctrl, MyRadioBox)
                            If rb.Name = "RadioLauncherTheme5Gray" Then
                                rb.Visibility = Visibility.Collapsed
                            Else
                                rb.IsEnabled = True
                                rb.Opacity = 1
                            End If
                        End If
                    Next
                    FrmSetupUI.LabLauncherTheme5Unlock.Visibility = Visibility.Collapsed
                    FrmSetupUI.LabLauncherTheme8Copy.Visibility = Visibility.Collapsed
                    FrmSetupUI.LabLauncherTheme9Copy.Visibility = Visibility.Collapsed
                    FrmSetupUI.LabLauncherTheme11Click.Visibility = Visibility.Collapsed
                End Sub)
    End Sub
    Friend Function ThemeCheckOne(Id As Integer) As Boolean
        Return True
    End Function
    Friend Function ThemeUnlock(Id As Integer, Optional ShowDoubleHint As Boolean = True, Optional UnlockHint As String = Nothing) As Boolean
        Return False
    End Function

#End Region

#Region "更新（全内置通知与内联进度，零独立弹窗）"

    Private _isUpdateBusy As Boolean = False
    Private _pendingUpdateRelease As PCLCS.GitHubUpdateService.ReleaseCheckResult = Nothing

    Private Sub SetInlineUpdateButtonText(sysText As String, boxText As String, Optional bannerText As String = Nothing)
        RunInUi(Sub()
                    If FrmSetupSystem IsNot Nothing AndAlso FrmSetupSystem.BtnSystemUpdate IsNot Nothing Then
                        FrmSetupSystem.BtnSystemUpdate.Text = sysText
                    End If
                    If FrmOtherTest IsNot Nothing Then
                        If FrmOtherTest.BtnCheckGithubUpdate IsNot Nothing Then
                            FrmOtherTest.BtnCheckGithubUpdate.Text = boxText
                        End If
                        If Not String.IsNullOrEmpty(bannerText) AndAlso FrmOtherTest.HintAutoStatus IsNot Nothing Then
                            FrmOtherTest.HintAutoStatus.Text = bannerText
                        End If
                    End If
                End Sub)
    End Sub

    Friend Sub UpdateCheckByButton()
        If _isUpdateBusy Then
            Hint("正在后台处理 SHL 更新任务，请稍候……", HintType.Blue)
            Return
        End If

        ' 若已检测到待安装新版本，再次点击直接后台静默下载并平滑重启
        If _pendingUpdateRelease IsNot Nothing AndAlso _pendingUpdateRelease.HasUpdate AndAlso Not String.IsNullOrEmpty(_pendingUpdateRelease.AssetDownloadUrl) Then
            Task.Run(Async Function()
                         Await DownloadAndRestartInlineAsync(_pendingUpdateRelease)
                     End Function)
            Return
        End If

        _isUpdateBusy = True
        Hint("正在检查 SHL 更新……", HintType.Blue)
        SetInlineUpdateButtonText("检查中…", "检查中…")

        Task.Run(Async Function()
                     Try
                         Dim res = Await PCLCS.GitHubUpdateService.CheckLatestReleaseAsync()
                         If Not res.Success Then
                             _isUpdateBusy = False
                             SetInlineUpdateButtonText("检查更新", "检查 SHL 更新")
                             Hint("检查更新失败：" & res.ErrorMessage, HintType.Red)
                             Return
                         End If

                         If Not res.HasUpdate Then
                             _pendingUpdateRelease = Nothing
                             _isUpdateBusy = False
                             SetInlineUpdateButtonText("检查更新", "检查 SHL 更新",
                                 $"STARSHINE Launcher (SHL) v{res.CurrentVersion} · 当前已是最新版本（远端最新：{res.LatestTag}）。")
                             Hint($"当前已是最新版本（SHL v{res.CurrentVersion}）！", HintType.Green)
                             Return
                         End If

                         _pendingUpdateRelease = res
                         If Settings.Get(Of Integer)("SystemSystemUpdate") = 0 Then
                             _isUpdateBusy = False
                             Await DownloadAndRestartInlineAsync(res)
                         Else
                             _isUpdateBusy = False
                             SetInlineUpdateButtonText($"更新至 {res.LatestTag}", $"立即更新 {res.LatestTag}",
                                 $"发现新版本 {res.LatestTag}（{res.ReleaseTitle}）· 再次点击下方更新按钮即可后台下载并自动重启。")
                             Hint($"发现新版本 {res.LatestTag}！再次点击更新按钮即可后台下载并自动重启。", HintType.Green)
                         End If
                     Catch ex As Exception
                         _isUpdateBusy = False
                         SetInlineUpdateButtonText("检查更新", "检查 SHL 更新")
                         Hint("检查更新出错：" & ex.Message, HintType.Red)
                     End Try
                 End Function)
    End Sub

    Private Async Function DownloadAndRestartInlineAsync(res As PCLCS.GitHubUpdateService.ReleaseCheckResult) As Task
        If _isUpdateBusy Then Return
        _isUpdateBusy = True
        Hint($"发现新版本 {res.LatestTag}，正在后台下载更新包……", HintType.Blue)
        SetInlineUpdateButtonText("下载中…", "下载中…", $"正在后台下载 SHL {res.LatestTag} 更新包，完成后将自动平滑重启……")
        Try
            Dim lastPctBucket As Integer = -1
            Dim prog As New Progress(Of String)(
                Sub(msg As String)
                    Dim m = System.Text.RegularExpressions.Regex.Match(msg, "(\d+(?:\.\d+)?)%")
                    If m.Success Then
                        Dim pctVal As Double = Val(m.Groups(1).Value)
                        Dim shortTxt As String = $"下载中 {Math.Round(pctVal)}%"
                        SetInlineUpdateButtonText(shortTxt, shortTxt)
                        Dim bucket As Integer = CInt(Math.Floor(pctVal / 50.0))
                        If bucket > lastPctBucket AndAlso bucket > 0 AndAlso bucket < 2 Then
                            lastPctBucket = bucket
                            Hint($"正在后台下载 SHL {res.LatestTag}（{Math.Round(pctVal)}%）……", HintType.Blue, Log:=False)
                        End If
                    End If
                End Sub)
            Dim newExe As String = Await PCLCS.GitHubUpdateService.DownloadUpdateBinaryAsync(res.AssetDownloadUrl, PathTemp, prog)
            Hint($"SHL {res.LatestTag} 下载校验完成，正在自动替换并重启！", HintType.Green)
            Thread.Sleep(400)
            PCLCS.GitHubUpdateService.LaunchSelfReplaceAndExit(PathExe, newExe)
        Catch ex As Exception
            _isUpdateBusy = False
            SetInlineUpdateButtonText($"重试更新 {res.LatestTag}", $"重试更新 {res.LatestTag}")
            Hint("自动更新下载失败：" & ex.Message, HintType.Red)
        End Try
    End Function

    Friend Sub CheckUpdateSilentlyOnStartup()
        If Settings.Get(Of Integer)("SystemSystemUpdate") >= 3 Then Return
        Task.Run(Async Function()
                     Try
                         Await Task.Delay(2500)
                         If _isUpdateBusy Then Return
                         Dim res = Await PCLCS.GitHubUpdateService.CheckLatestReleaseAsync()
                         If res.Success AndAlso res.HasUpdate Then
                             _pendingUpdateRelease = res
                             SetInlineUpdateButtonText($"更新至 {res.LatestTag}", $"立即更新 {res.LatestTag}",
                                 $"发现新版本 {res.LatestTag}（{res.ReleaseTitle}）· 点击下方「立即更新 {res.LatestTag}」即可后台下载并自动重启。")
                             Hint($"发现 SHL 新版本 {res.LatestTag}，可在设置或百宝箱点击按钮一键后台更新！", HintType.Green)
                         End If
                     Catch
                     End Try
                 End Function)
    End Sub

    Friend IsUpdateWaitingRestart As Boolean = False
    Public Sub UpdateRestart(TriggerRestartAndByEnd As Boolean)
    End Sub
    Public Sub UpdateReplace(ProcessId As Integer, OldFileName As String, NewFileName As String, TriggerRestart As Boolean)
        PCLCS.GitHubUpdateService.ExecuteUpdateReplace(ProcessId, OldFileName, NewFileName, TriggerRestart)
    End Sub

    Friend Sub DownloadLatestPCL(Optional LoaderToSyncProgress As LoaderBase = Nothing)
    End Sub

#End Region

#Region "联网配置"

    Public ServerConfig As JObject

    Public ServerLoader As New LoaderTask(Of Integer, Integer)("SHL 自动更新检查", Sub() CheckUpdateSilentlyOnStartup(), Priority:=ThreadPriority.BelowNormal) With
        {.ReloadTimeout = 1000 * 60 * 60}

#End Region

#Region "赞助等级"

    Public ReadOnly Property CurrentRank As DonationRank
        Get
            Return DonationRank.None
        End Get
    End Property

    Public Sub InputPotatoCode(IsUpdating As Boolean)
    End Sub
    Friend Sub GeneratePotatoCode()
    End Sub

    ''' <summary>
    ''' 获取设备识别码。
    ''' </summary>
    Friend Function GetIdentify() As String
        Try
            Dim RegId As String = CStr(RegistryUtils.TryRead($"HKEY_CURRENT_USER\Software\{RegFolder}", "Identify", ""))
            If Not String.IsNullOrWhiteSpace(RegId) Then Return RegId.Trim()
        Catch
        End Try
        Return "0000-0000-0000-0000"
    End Function

#End Region

End Module
