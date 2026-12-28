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
        let input = TextBox(Text=initial, MaxLength=80)
        let confirm () =
            let value = input.Text.Trim()
            if value<>"" then
                dialog.Close()
                submit value
        let ok = button "确定" confirm
        ok.Classes.Add "accent"
        dialog.Opened.Add(fun _ -> input.Focus() |> ignore; input.SelectAll())
        input.KeyDown.Add(fun e ->
            if e.Key=Key.Enter then confirm()
            elif e.Key=Key.Escape then dialog.Close())
        show owner dialog [text title; input; row [button "取消" dialog.Close;ok]]

    let choices owner title (actions:(string*(unit -> unit)) list) =
        let dialog = window title
        let options =
            actions |> List.map (fun (name,action) ->
                let b = button name (fun () -> dialog.Close(); action())
                b.HorizontalAlignment <- HorizontalAlignment.Stretch
                b :> Control)
        show owner dialog options

    let message owner title value =
        let dialog = window title
        show owner dialog [text value; button "确定" dialog.Close]

    let copyText (owner:Window) name value =
        let dialog = window name
        let input = TextBox(Text=value, IsReadOnly=true)
        let status = text "正在复制…"
        let copy () =
            task {
                try
                    do! owner.Clipboard.SetTextAsync value
                    status.Text <- "已复制到剪贴板"
                with _ ->
                    status.Text <- "剪贴板不可用，请手动复制"
                    input.Focus() |> ignore
                    input.SelectAll()
            } |> ignore
        show owner dialog [status; input; row [button "再次复制" copy; button "完成" dialog.Close]]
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
