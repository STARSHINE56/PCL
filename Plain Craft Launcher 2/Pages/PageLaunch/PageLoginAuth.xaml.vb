Public Class PageLoginAuth
    Private IsFirstLoad As Boolean = True
    ''' <summary>
    ''' 刷新页面显示的所有信息。
    ''' </summary>
    Public Sub Reload(KeepInput As Boolean)
        '记住密码
        CheckRemember.Checked = Settings.Get(Of Boolean)("LoginRemember")
        If KeepInput AndAlso Not IsFirstLoad Then '避免第一次就以 KeepInput 的方式加载，导致文本框里没东西
            '保留输入，只刷新下拉框列表
            Dim Input As String = ComboName.Text
            ComboName.ItemsSource = If(Settings.Get(Of String)("LoginAuthEmail") = "", Nothing, Settings.Get(Of String)("LoginAuthEmail").Split("¨"))
            ComboName.Text = Input
        Else
            '不保留输入，刷新列表后自动选择第一项
            If Settings.Get(Of String)("LoginAuthEmail") = "" Then
                ComboName.ItemsSource = Nothing
            Else
                ComboName.ItemsSource = Settings.Get(Of String)("LoginAuthEmail").Split("¨")
                ComboName.Text = Settings.Get(Of String)("LoginAuthEmail").BeforeFirst("¨")
                If Settings.Get(Of Boolean)("LoginRemember") Then TextPass.Password = Settings.Get(Of String)("LoginAuthPass").BeforeFirst("¨").Trim
            End If
        End If
        IsFirstLoad = False
    End Sub
    ''' <summary>
    ''' 获取当前页面的登录信息。
    ''' </summary>
    Public Shared Function GetLoginData() As McLoginServer
        Dim RawServer As String = If(IsNothing(McInstanceSelected), Settings.Get(Of String)("CacheAuthServerServer"), Settings.Get(Of String)("VersionServerAuthServer", Instance:=McInstanceSelected))
        If String.IsNullOrWhiteSpace(RawServer) Then RawServer = Settings.Get(Of String)("CacheAuthServerServer")
        If String.IsNullOrWhiteSpace(RawServer) Then RawServer = PCLCS.YggdrasilConnectService.LittleSkinApiRoot
        Dim Server As String = RawServer.TrimEnd("/"c) & "/authserver"
        If FrmLoginAuth Is Nothing Then
            Return New McLoginServer(McLoginType.Auth) With {.Token = "Auth", .BaseUrl = Server, .UserName = "", .Password = "", .Description = "Authlib-Injector", .Type = McLoginType.Auth}
        Else
            Return New McLoginServer(McLoginType.Auth) With {.Token = "Auth", .BaseUrl = Server, .UserName = FrmLoginAuth.ComboName.Text.Replace("¨", "").Trim, .Password = FrmLoginAuth.TextPass.Password.Replace("¨", "").Trim, .Description = "Authlib-Injector", .Type = McLoginType.Auth}
        End If
    End Function
    ''' <summary>
    ''' 当前页面的登录信息是否有效。
    ''' </summary>
    Public Shared Function IsVaild(LoginData As McLoginServer) As String
        If Settings.Get(Of String)("CacheAuthAccess") <> "" Then Return ""
        If LoginData.UserName = "" Then Return "账号不能为空！"
        If LoginData.Password = "" Then Return "密码不能为空！"
        Return ""
    End Function
    Public Function IsVaild() As String
        Return IsVaild(GetLoginData())
    End Function

    '保存输入信息
    Private Sub ComboName_TextChanged(sender As Object, e As TextChangedEventArgs) Handles ComboName.TextChanged
        If sender.Text = "" Then TextPass.Password = ""
        If AniControlEnabled = 0 Then Settings.Set("CacheAuthAccess", "")  '迫使其不进行 Validate
    End Sub
    Private Sub TextPass_PasswordChanged(sender As Object, e As RoutedEventArgs) Handles TextPass.PasswordChanged
        If AniControlEnabled = 0 Then Settings.Set("CacheAuthAccess", "")
    End Sub
    Private Sub ComboName_SelectionChanged(sender As MyComboBox, e As SelectionChangedEventArgs) Handles ComboName.SelectionChanged
        If sender.SelectedIndex = -1 OrElse Not Settings.Get(Of Boolean)("LoginRemember") Then
            TextPass.Password = ""
        Else
            Dim parts = Settings.Get(Of String)("LoginAuthPass").ToString.Split("¨")
            TextPass.Password = If(sender.SelectedIndex < parts.Length, parts(sender.SelectedIndex).Trim, "")
        End If
    End Sub
    Private Sub CheckBoxChange(sender As MyCheckBox, e As Object) Handles CheckRemember.Change
        If AniControlEnabled = 0 Then Settings.Set(sender.Tag, sender.Checked)
    End Sub

    '链接处理
    Private Sub ComboName_TextChanged() Handles ComboName.TextChanged
        BtnLink.Content = If(ComboName.Text = "", "注册账号", "找回密码")
    End Sub
    Private Sub Btn_Click(sender As Object, e As EventArgs) Handles BtnLink.Click
        Dim RegUrl As String = If(McInstanceSelected IsNot Nothing, Settings.Get(Of String)("VersionServerAuthRegister", Instance:=McInstanceSelected), Settings.Get(Of String)("CacheAuthServerRegister"))
        If String.IsNullOrWhiteSpace(RegUrl) Then RegUrl = PCLCS.YggdrasilConnectService.LittleSkinRegisterUrl
        If BtnLink.Content = "注册账号" Then
            OpenWebsite(RegUrl)
        Else
            OpenWebsite(RegUrl.Replace("/auth/register", "/auth/forgot"))
        End If
    End Sub
    '切换注册按钮可见性
    Private Sub ReloadRegisterButton() Handles Me.Loaded
        Dim Address As String = If(McInstanceSelected IsNot Nothing, Settings.Get(Of String)("VersionServerAuthRegister", Instance:=McInstanceSelected), Settings.Get(Of String)("CacheAuthServerRegister"))
        BtnLink.Visibility = If(String.IsNullOrWhiteSpace(Address) OrElse String.IsNullOrEmpty(New ValidateHttp().Validate(Address)), Visibility.Visible, Visibility.Collapsed)
    End Sub

    '一键应用 LittleSkin 预设
    Private Sub BtnPresetLittleSkin_Click(sender As Object, e As EventArgs) Handles BtnPresetLittleSkin.Click
        Settings.Set("CacheAuthServerServer", PCLCS.YggdrasilConnectService.LittleSkinApiRoot)
        Settings.Set("CacheAuthServerRegister", PCLCS.YggdrasilConnectService.LittleSkinRegisterUrl)
        Settings.Set("CacheAuthServerName", PCLCS.YggdrasilConnectService.LittleSkinName)
        If McInstanceSelected IsNot Nothing Then
            Settings.Set("VersionServerAuthServer", PCLCS.YggdrasilConnectService.LittleSkinApiRoot, Instance:=McInstanceSelected)
            Settings.Set("VersionServerAuthRegister", PCLCS.YggdrasilConnectService.LittleSkinRegisterUrl, Instance:=McInstanceSelected)
            Settings.Set("VersionServerAuthName", PCLCS.YggdrasilConnectService.LittleSkinName, Instance:=McInstanceSelected)
        End If
        If FrmLaunchLeft IsNot Nothing Then FrmLaunchLeft.LabTypeOne.Text = PCLCS.YggdrasilConnectService.LittleSkinName
        BtnLink.Visibility = Visibility.Visible
        Hint("已一键配置为 LittleSkin 官方认证服务器！", HintType.Green)
    End Sub

    'Yggdrasil Connect 浏览器免密授权登录
    Private Async Sub BtnYggConnect_Click(sender As Object, e As EventArgs) Handles BtnYggConnect.Click
        Dim apiRoot As String = If(McInstanceSelected IsNot Nothing, Settings.Get(Of String)("VersionServerAuthServer", Instance:=McInstanceSelected), Settings.Get(Of String)("CacheAuthServerServer"))
        If String.IsNullOrWhiteSpace(apiRoot) Then apiRoot = Settings.Get(Of String)("CacheAuthServerServer")
        If String.IsNullOrWhiteSpace(apiRoot) Then
            BtnPresetLittleSkin_Click(sender, e)
            apiRoot = PCLCS.YggdrasilConnectService.LittleSkinApiRoot
        End If

        BtnYggConnect.IsEnabled = False
        Try
            Dim prog = New Progress(Of String)(Sub(m) Hint(m, HintType.Blue))
            Dim res = Await PCLCS.YggdrasilConnectService.LoginViaBrowserPkceAsync(apiRoot, prog)
            If res.Success Then
                Settings.Set("CacheAuthAccess", res.AccessToken)
                Settings.Set("CacheAuthClient", res.ClientToken)
                Settings.Set("CacheAuthUuid", res.SelectedProfileId)
                Settings.Set("CacheAuthName", res.SelectedProfileName)
                Settings.Set("CacheAuthUsername", res.UserDisplayEmail)
                Settings.Set("CacheAuthPass", "")
                Hint($"浏览器授权成功，欢迎回来：{res.SelectedProfileName}！", HintType.Green)
                FrmLaunchLeft?.RefreshPage(False, True)
            Else
                Hint(res.ErrorMessage, HintType.Red)
            End If
        Catch ex As OperationCanceledException
            Hint("已取消网页授权登录。", HintType.Blue)
        Catch ex As Exception
            Hint("网页授权登录失败：" & ex.Message, HintType.Red)
        Finally
            BtnYggConnect.IsEnabled = True
        End Try
    End Sub

End Class
