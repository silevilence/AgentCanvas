namespace AgentCanvas

open System
open System.Globalization
open Avalonia
open Avalonia.Controls
open Avalonia.Media

module Arrange =
    type Action = Front | Back | Position of Rect

    let reorder front (selected:Item -> bool) (items:Item array) =
        let background,objects = items |> Array.partition _.Background
        let moved,rest = objects |> Array.partition selected
        if front then Array.concat [background;rest;moved] else Array.concat [background;moved;rest]

    let show owner (selection:Item array) finish =
        let d = Dialogs.window "图层与位置"
        let mutable result = None
        let complete value =
            result <- Some value
            d.Close()
        d.Closed.Add(fun _ -> finish result)
        let named name label action =
            let control = Dialogs.button label action
            control.Name <- name
            control
        let canReorder = selection |> Array.exists (fun o -> not o.Background)
        let field name (n:float) =
            TextBox(Name=name,Text=n.ToString("0.###",CultureInfo.InvariantCulture),Width=165.,MaxLength=18)
        let parse (t:TextBox) original =
            match Double.TryParse(t.Text, NumberStyles.Float, CultureInfo.InvariantCulture) with
            | true,n when Double.IsFinite n && abs n<=100000. ->
                if abs(n-original)<0.00051 then original else n
            | _ -> raise(CanvasError "请输入有效数字，绝对值不能超过 100000。")
        let cancel = named "cancel" "取消" d.Close
        Dialogs.show owner d [
            if canReorder then
                Dialogs.row [
                    named "front" "置于顶层" (fun () -> complete Front)
                    named "back" "置于底层" (fun () -> complete Back)
                ]
            match selection with
            | [|o|] ->
                let x,y = field "left" o.X,field "top" o.Y
                let width,height = field "width" o.W,field "height" o.H
                let fixedRatio = Scene.fixedRatio o
                let status = Dialogs.text ""
                width.IsEnabled <- o.W>0.
                height.IsEnabled <- o.H>0. && not fixedRatio
                let set () =
                    try
                        let w = parse width o.W
                        let h = if fixedRatio then w*o.H/o.W else parse height o.H
                        if (o.W>0. && w<1.) || (o.H>0. && h<1.) || h>100000. then
                            raise(CanvasError "宽度与高度应为 1 到 100000。")
                        complete (Position(Rect(parse x o.X,parse y o.Y,w,h)))
                    with CanvasError message -> status.Text <- message
                let apply = named "applySize" "应用" set
                apply.Classes.Add "accent"
                status.Foreground <- SolidColorBrush(Color.Parse "#B53747")
                Dialogs.row [Dialogs.panel [Dialogs.text "水平位置 X";x];Dialogs.panel [Dialogs.text "垂直位置 Y";y]]
                Dialogs.row [Dialogs.panel [Dialogs.text "宽度";width];Dialogs.panel [Dialogs.text "高度";height]]
                if fixedRatio then Dialogs.text "修改宽度时，高度会按比例调整。"
                status
                Dialogs.row [cancel;apply]
            | _ -> cancel
        ]
