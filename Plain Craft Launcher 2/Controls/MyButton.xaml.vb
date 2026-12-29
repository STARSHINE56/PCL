Imports System.Windows.Markup

<ContentProperty("Inlines")>
Public Class MyButton

    '声明
    Public Event Click(sender As Object, e As MouseButtonEventArgs) '自定义事件

    '自定义属性
    Public Uuid As Integer = GetUuid()
    Public ReadOnly Property Inlines As InlineCollection
        Get
            Return LabText.Inlines
        End Get
    End Property
    Public Property Text As String
        Get
            Return GetValue(TextProperty)
        End Get
        Set(value As String)
            SetValue(TextProperty, value)
        End Set
    End Property '显示文本
    Public Shared ReadOnly TextProperty As DependencyProperty = DependencyProperty.Register("Text", GetType(String), GetType(MyButton), New PropertyMetadata(New PropertyChangedCallback(
    Sub(sender As DependencyObject, e As DependencyPropertyChangedEventArgs)
        If sender IsNot Nothing Then CType(sender, MyButton).LabText.Text = e.NewValue
    End Sub)))
    Public Property TextPadding As Thickness
        Get
            Return LabText.Padding
        End Get
        Set(value As Thickness)
            LabText.Padding = value
        End Set
    End Property
    Private _ColorType As ColorState = ColorState.Normal  '配色方案
    Public Property ColorType As ColorState
        Get
            Return _ColorType
        End Get
        Set(value As ColorState)
            _ColorType = value
            RefreshColor()
        End Set
    End Property
    Public Enum ColorState
        Normal = 0
        Highlight = 1
        Red = 2
        Primary = 3
    End Enum
    '属性穿透
    Public Shared Shadows ReadOnly PaddingProperty As DependencyProperty = DependencyProperty.Register("Padding", GetType(Thickness), GetType(MyButton), New PropertyMetadata(New PropertyChangedCallback(
        Sub(sender As MyButton, e As DependencyPropertyChangedEventArgs) If sender IsNot Nothing Then sender.PanFore.Padding = e.NewValue)))
    Public Overloads Property Padding As Thickness
        Get
            Return PanFore.Padding
        End Get
        Set(value As Thickness)
            PanFore.Padding = value
        End Set
    End Property
    Public Property RealRenderTransform As Transform
        Get
            Return PanFore.RenderTransform
        End Get
        Set(value As Transform)
            PanFore.RenderTransform = value
        End Set
    End Property

    '自定义事件
    Private Const AnimationColorIn As Integer = 100
    Private Const AnimationColorOut As Integer = 200
    Private Sub RefreshColor(Optional obj = Nothing, Optional e = Nothing) Handles Me.MouseEnter, Me.MouseLeave, Me.Loaded, Me.IsEnabledChanged
        Try
            If IsLoaded AndAlso AniControlEnabled = 0 Then '防止默认属性变更触发动画

                If IsEnabled Then
                    Select Case ColorType
                        Case ColorState.Primary
                            If IsMouseOver Then
                                AniStart({
                                    AaColor(PanFore, Border.BorderBrushProperty, "ColorBrush2", AnimationColorIn),
                                    AaColor(PanFore, BackgroundProperty, "ColorBrush2", AnimationColorIn),
                                    AaColor(LabText, TextBlock.ForegroundProperty, "ColorBrushWhite", AnimationColorIn)
                                }, "MyButton Color " & Uuid)
                            Else
                                AniStart({
                                    AaColor(PanFore, Border.BorderBrushProperty, "ColorBrush3", AnimationColorOut),
                                    AaColor(PanFore, BackgroundProperty, "ColorBrush3", AnimationColorOut),
                                    AaColor(LabText, TextBlock.ForegroundProperty, "ColorBrushWhite", AnimationColorOut)
                                }, "MyButton Color " & Uuid)
                            End If
                        Case ColorState.Normal
                            If IsMouseOver Then
                                AniStart({
                                    AaColor(PanFore, Border.BorderBrushProperty, "ColorBrush3", AnimationColorIn),
                                    AaColor(LabText, TextBlock.ForegroundProperty, "ColorBrush3", AnimationColorIn)
                                }, "MyButton Color " & Uuid)
                            Else
                                AniStart({
                                    AaColor(PanFore, Border.BorderBrushProperty, "ColorBrushCardBorder", AnimationColorOut),
                                    AaColor(LabText, TextBlock.ForegroundProperty, "ColorBrush1", AnimationColorOut)
                                }, "MyButton Color " & Uuid)
                            End If
                        Case ColorState.Highlight
                            If IsMouseOver Then
                                AniStart({
                                    AaColor(PanFore, Border.BorderBrushProperty, "ColorBrush3", AnimationColorIn),
                                    AaColor(LabText, TextBlock.ForegroundProperty, "ColorBrush3", AnimationColorIn)
                                }, "MyButton Color " & Uuid)
                            Else
                                AniStart({
                                    AaColor(PanFore, Border.BorderBrushProperty, "ColorBrush2", AnimationColorOut),
                                    AaColor(LabText, TextBlock.ForegroundProperty, "ColorBrush2", AnimationColorOut)
                                }, "MyButton Color " & Uuid)
                            End If
                        Case ColorState.Red
                            If IsMouseOver Then
                                AniStart({
                                    AaColor(PanFore, Border.BorderBrushProperty, "ColorBrushRedLight", AnimationColorIn),
                                    AaColor(LabText, TextBlock.ForegroundProperty, "ColorBrushRedLight", AnimationColorIn)
                                }, "MyButton Color " & Uuid)
                            Else
                                AniStart({
                                    AaColor(PanFore, Border.BorderBrushProperty, "ColorBrushRedDark", AnimationColorOut),
                                    AaColor(LabText, TextBlock.ForegroundProperty, "ColorBrushRedDark", AnimationColorOut)
                                }, "MyButton Color " & Uuid)
                            End If
                    End Select
                Else
                    If ColorType = ColorState.Primary Then
                        AniStart({
                            AaColor(PanFore, Border.BorderBrushProperty, "ColorBrushGray5", AnimationColorOut),
                            AaColor(PanFore, BackgroundProperty, "ColorBrushGray6", AnimationColorOut),
                            AaColor(LabText, TextBlock.ForegroundProperty, "ColorBrushGray3", AnimationColorOut)
                        }, "MyButton Color " & Uuid)
                    Else
                        AniStart({
                            AaColor(PanFore, Border.BorderBrushProperty, ColorGray4 - PanFore.BorderBrush, AnimationColorOut),
                            AaColor(LabText, TextBlock.ForegroundProperty, "ColorBrushGray4", AnimationColorOut)
                        }, "MyButton Color " & Uuid)
                    End If
                End If
            Else

                AniStop("MyButton Color " & Uuid)
                If IsEnabled Then
                    Select Case ColorType
                        Case ColorState.Primary
                            PanFore.SetResourceReference(Border.BorderBrushProperty, If(IsMouseOver, "ColorBrush2", "ColorBrush3"))
                            PanFore.SetResourceReference(BackgroundProperty, If(IsMouseOver, "ColorBrush2", "ColorBrush3"))
                            LabText.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushWhite")
                        Case ColorState.Normal
                            PanFore.SetResourceReference(Border.BorderBrushProperty, If(IsMouseOver, "ColorBrush3", "ColorBrushCardBorder"))
                            LabText.SetResourceReference(TextBlock.ForegroundProperty, If(IsMouseOver, "ColorBrush3", "ColorBrush1"))
                        Case ColorState.Highlight
                            PanFore.SetResourceReference(Border.BorderBrushProperty, If(IsMouseOver, "ColorBrush3", "ColorBrush2"))
                            LabText.SetResourceReference(TextBlock.ForegroundProperty, If(IsMouseOver, "ColorBrush3", "ColorBrush2"))
                        Case ColorState.Red
                            PanFore.SetResourceReference(Border.BorderBrushProperty, If(IsMouseOver, "ColorBrushRedLight", "ColorBrushRedDark"))
                            LabText.SetResourceReference(TextBlock.ForegroundProperty, If(IsMouseOver, "ColorBrushRedLight", "ColorBrushRedDark"))
                    End Select
                Else
                    If ColorType = ColorState.Primary Then
                        PanFore.SetResourceReference(Border.BorderBrushProperty, "ColorBrushGray5")
                        PanFore.SetResourceReference(BackgroundProperty, "ColorBrushGray6")
                        LabText.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray3")
                    Else
                        PanFore.BorderBrush = ColorGray4
                        LabText.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray4")
                    End If
                End If

            End If
        Catch ex As Exception
            Logger.Warn(ex, "刷新按钮颜色出错")
        End Try
    End Sub

    '鼠标点击判定（务必放在点击事件之后，以使得 Button_MouseUp 先于 Button_MouseLeave 执行）
    Private IsMouseDown As Boolean = False
    Private Sub Button_MouseUp(sender As Object, e As MouseButtonEventArgs) Handles Me.MouseLeftButtonUp
        If Not IsMouseDown Then Return
        Logger.Info($"按下按钮：{Text}")
        RaiseEvent Click(sender, e)
        RaiseCustomEvent() '自定义事件
    End Sub
    Private Sub Button_MouseDown(sender As Object, e As MouseButtonEventArgs) Handles Me.MouseLeftButtonDown
        IsMouseDown = True
        Focus()
        AniStart({
                 AaScaleTransform(PanFore, 0.955 - CType(PanFore.RenderTransform, ScaleTransform).ScaleX, 80,, New AniEaseOutFluent(AniEasePower.ExtraStrong)),
                 AaScaleTransform(PanFore, -0.01, 700,, New AniEaseOutFluent(AniEasePower.Middle))
                 }, "MyButton Scale " & Uuid)
    End Sub
    Private Sub Button_MouseEnter() Handles Me.MouseEnter
        If _ColorType = ColorState.Primary Then Return
        AniStart(AaColor(PanFore, BackgroundProperty, If(_ColorType = ColorState.Red, "ColorBrushRedBack", "ColorBrush7"), AnimationColorIn), "MyButton Background " & Uuid)
    End Sub
    Private Sub Button_MouseUp() Handles Me.MouseLeftButtonUp
        If Not IsMouseDown Then Return
        IsMouseDown = False
        AniStart({
               AaScaleTransform(PanFore, 1 - CType(PanFore.RenderTransform, ScaleTransform).ScaleX, 300, 10, New AniEaseOutFluent(AniEasePower.Middle))
           }, "MyButton Scale " & Uuid)
    End Sub
    Private Sub Button_MouseLeave() Handles Me.MouseLeave
        If _ColorType <> ColorState.Primary Then
            AniStart(AaColor(PanFore, BackgroundProperty, "ColorBrushHalfWhite", AnimationColorOut), "MyButton Background " & Uuid)
        End If
        If Not IsMouseDown Then Return
        IsMouseDown = False
        AniStart(AaScaleTransform(PanFore, 1 - CType(PanFore.RenderTransform, ScaleTransform).ScaleX, 800,, New AniEaseOutFluent(AniEasePower.Strong)), "MyButton Scale " & Uuid)
    End Sub

End Class
