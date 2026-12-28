namespace AgentCanvas

open Avalonia
open Avalonia.Controls
open Avalonia.Input
open Avalonia.Input.Platform
open Avalonia.Layout
open Avalonia.Media

module Dialogs =
    let text value =
        TextBlock(Text=value, TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center)

    let button label action =
        let b = Button(Content=label, Padding=Thickness(14.,9.), CornerRadius=CornerRadius(7.))
        b.Click.Add(fun _ -> action())
        b

    let panel (controls:Control list) =
        let p = StackPanel(Spacing=12.)
        controls |> List.iter p.Children.Add
        p

    let row (controls:Control list) =
        let p = StackPanel(Spacing=8., Orientation=Orientation.Horizontal)
        controls |> List.iter p.Children.Add
        p

    let window title =
        Window(Title=title, Width=420., MaxHeight=620., SizeToContent=SizeToContent.Height,
               CanResize=false, ShowInTaskbar=false, WindowStartupLocation=WindowStartupLocation.CenterOwner)

    let show (owner:Window) (dialog:Window) children =
        dialog.Content <- ScrollViewer(Content=panel children, Padding=Thickness 22.)
        dialog.ShowDialog owner |> ignore

    let prompt owner title initial submit =
        let dialog = window title
        let input = TextBox(Name="value",Text=initial, MaxLength=80)
        let confirm () =
            let value = input.Text.Trim()
            if value<>"" then
                dialog.Close()
                submit value
        let ok = button "确定" confirm
        ok.Name <- "confirm"
        ok.Classes.Add "accent"
        dialog.Opened.Add(fun _ -> input.Focus() |> ignore; input.SelectAll())
        input.KeyDown.Add(fun e ->
            if e.Key=Key.Enter then confirm()
            elif e.Key=Key.Escape then dialog.Close())
        show owner dialog [text title; input; row [button "取消" dialog.Close;ok]]

    let choices owner title (actions:(string*(unit -> unit)) list) =
        let dialog = window title
        let options =
            actions |> List.mapi (fun i (name,action) ->
                let b = button name (fun () -> dialog.Close(); action())
                b.Name <- $"documentAction_{i}"
                b.Background <- SolidColorBrush(Color.Parse "#F5F6FB")
                b.BorderBrush <- SolidColorBrush(Color.Parse "#E5E6EF")
                b.Content <- TextBlock(Text=name,TextTrimming=TextTrimming.CharacterEllipsis)
                Automation.AutomationProperties.SetName(b,name)
                b.HorizontalAlignment <- HorizontalAlignment.Stretch
                b :> Control)
        show owner dialog options

    let message owner title value =
        let dialog = window title
        show owner dialog [text value; button "确定" dialog.Close]

    let copyText (owner:Window) name value =
        let dialog = window name
        let input = TextBox(Name="copiedId",Text=value, IsReadOnly=true,TextWrapping=TextWrapping.Wrap)
        let status = text "正在复制…"
        let copy () =
            task {
                try
                    do! owner.Clipboard.SetTextAsync value
                    do! owner.Clipboard.FlushAsync()
                    status.Text <- "已复制到剪贴板"
                with _ ->
                    status.Text <- "剪贴板不可用，请手动复制"
                    input.Focus() |> ignore
                    input.SelectAll()
            } |> ignore
        let doneButton = button "完成" dialog.Close
        doneButton.Name <- "done"
        doneButton.Classes.Add "accent"
        show owner dialog [status; input; row [button "再次复制" copy; doneButton]]
        copy()

    let editText owner (initial:string) (finish:string option -> unit) =
        let dialog = window "编辑文字"
        let input = TextBox(Name="editor",Text=initial,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
                            MaxLength=4096,MinHeight=136.,MaxHeight=310.,FontSize=17.)
        let mutable result = None
        let confirm () =
            if not(System.String.IsNullOrWhiteSpace input.Text) then result <- Some input.Text
            dialog.Close()
        let ok = button "确定" confirm
        ok.Name <- "commitText"
        ok.Classes.Add "accent"
        dialog.Opened.Add(fun _ -> input.Focus() |> ignore; input.SelectAll())
        dialog.Closed.Add(fun _ -> finish result)
        // Normal Enter is left to the platform IME and the multiline text box.
        dialog.KeyDown.Add(fun e ->
            if e.Key=Key.Enter && e.KeyModifiers.HasFlag KeyModifiers.Control then confirm()
            elif e.Key=Key.Escape then dialog.Close())
        show owner dialog [
            text "输入文字"
            input
            text "Enter 换行，Ctrl + Enter 确定，Esc 取消"
            row [button "取消" dialog.Close;ok]
        ]

    let shortcuts owner =
        let d = window "快捷键与使用帮助"
        d.Width <- 505.
        let section label =
            TextBlock(Text=label, FontSize=16.,FontWeight=FontWeight.SemiBold,Foreground=SolidColorBrush(Color.Parse "#6345EC"))
        let close = button "知道了" d.Close
        close.Classes.Add "accent"
        show owner d [
            section "画图与批注"
            text "V  选择      H  平移      P  画笔      T  文字      F  适应内容"
            text "R  矩形      O  椭圆      A  箭头      M  高亮"
            text "N  连续编号      S  便签      G  网格      Esc  返回选择"
            section "调整对象"
            text "滚轮缩放，按住空格拖动画布。按 Shift 多选，Alt 点击切换重叠图形，Alt 拖动可暂停吸附。"
            text "双击改字或改单格。按住 Shift 等比缩放，搭配方向键每次移动 10。"
            text "Ctrl + G  组合      Ctrl + Shift + G  拆分      Delete  删除"
            text "Ctrl + D  复制一份      Ctrl + Z  撤销      Ctrl + Y  重做"
            section "给 Agent 看图"
            text "Ctrl + V 粘贴截图或画布 ID，Ctrl + C 预览并复制图片。点击画布名可通过 ID 打开。只读 ID 固定当前快照，可编辑 ID 会跟随原图。"
            text "普通色块遮盖仍可能保留底图，请先在其他工具中处理敏感信息。"
            close
        ]
