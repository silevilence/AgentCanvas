namespace AgentCanvas

open Avalonia
open Avalonia.Automation
open Avalonia.Controls
open Avalonia.Layout
open Avalonia.Media

module Sharing =
    open Dialogs

    let private muted label =
        TextBlock(Text=label,Foreground=Draw.brush "#626981",TextWrapping=TextWrapping.Wrap,FontSize=13.)

    let private action name icon label hint invoke =
        let b = button label invoke
        b.Name <- name
        b.HorizontalAlignment <- HorizontalAlignment.Stretch
        b.Background <- Draw.brush "#F7F7FC"
        b.BorderBrush <- Draw.brush "#E2E3ED"
        b.Padding <- Thickness(15.,12.)
        b.CornerRadius <- CornerRadius 10.
        let details = panel [
            TextBlock(Text=label,FontWeight=FontWeight.SemiBold,FontSize=15.,Foreground=Draw.brush "#25283C")
            muted hint
        ]
        details.Spacing <- 4.
        let items = row [Glyph(icon,"#6345EC",23.);details]
        items.Spacing <- 14.
        b.Content <- items
        AutomationProperties.SetName(b,label)
        AutomationProperties.SetHelpText(b,hint)
        b

    let private manage (owner:Window) (grants:unit -> Access array) revoke =
        let d = window "管理授权"
        let rows = panel []
        let rec refresh () =
            rows.Children.Clear()
            let list = grants()
            if list.Length=0 then rows.Children.Add(muted "这张画布没有有效的授权。")
            list |> Array.iteri (fun i a ->
                let suffix = a.Token.Substring(a.Token.Length-6)
                let kind = if a.Editable then "可编辑 · 跟随原图" else $"只读 · 版本 {a.Version}"
                let label = $"{kind}   …{suffix}"
                let confirm () =
                    let question = window "撤销这份授权？"
                    let cancel = button "取消" question.Close
                    cancel.Name <- "cancel"
                    let remove = button "确认撤销" (fun () ->
                        question.Close()
                        try
                            revoke a.Token
                            refresh()
                        with :? Microsoft.Data.Sqlite.SqliteException -> message d "撤销失败" "请检查本机存储。")
                    remove.Name <- "confirmRevoke"
                    remove.Classes.Add "accent"
                    show d question [text label;muted "此 ID 将失效。已交付的图片和独立副本仍会保留。";row [cancel;remove]]
                let remove = button "撤销" confirm
                remove.Name <- $"revoke_{i}"
                DockPanel.SetDock(remove,Dock.Right)
                let line = DockPanel()
                line.Children.Add remove
                line.Children.Add(text label)
                rows.Children.Add line)
        refresh()
        show owner d [
            muted "按签发时间从新到旧排列。每项仅显示 ID 末六位。"
            rows
            button "完成" d.Close
        ]

    let showOptions (owner:Window) (grants:unit -> Access array) revoke copy =
        let d = window "复制画布 ID"
        d.Width <- 440.
        let choose f () = d.Close(); f()
        let count = (grants()).Length
        show owner d [
            action "shareRead" "eye" "复制只读 ID" "固定当前快照，之后的修改不可见。" (choose (copy false))
            action "shareEdit" "pen" "复制可编辑 ID" "始终跟随最新内容，允许修改原图。" (choose (copy true))
            action "manageGrants" "lock" "管理授权" $"查看或撤销这张图的授权，当前有效 {count} 份。" (choose (fun () -> manage owner grants revoke))
            muted "仅在本机使用。分享前请检查底图和被遮住的内容，普通色块无法彻底遮密。"
        ]
