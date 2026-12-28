namespace AgentCanvas

open Avalonia
open Avalonia.Controls
open Avalonia.Layout
open Avalonia.Media
open Avalonia.FuncUI
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Types

module Widgets =
    let ink = "#25283C"
    let violet = "#6345EC"
    let pale = "#F0EBFF"

    let heading (text:string) (size:float) =
        TextBlock.create [
            TextBlock.text text
            TextBlock.fontSize size
            TextBlock.fontWeight FontWeight.SemiBold
            TextBlock.verticalAlignment VerticalAlignment.Center
        ]

    let glyph key color size =
        ContentControl.create [
            ContentControl.verticalAlignment VerticalAlignment.Center
            ContentControl.content (Glyph(key,color,size) :> obj)
        ]

    let row spacing (actions:IView list) =
        StackPanel.create [
            StackPanel.orientation Orientation.Horizontal
            StackPanel.spacing (spacing:float)
            StackPanel.children actions
        ]

    let button name (tooltip:string) key (label:string) active primary enabled invoke =
        let color = if not enabled then "#A7A9BB" elif primary then "#FFFFFF" elif active then violet else ink
        let bg = if primary then violet elif active then pale else "Transparent"
        Button.create [
            Button.name name
            // Attached Name and StyledElement.Name need separate keys in FuncUI.
            Builder.AttrBuilder<Button>.CreateProperty("AutomationName",tooltip,
                ValueSome (fun b -> Automation.AutomationProperties.GetName b),
                ValueSome (fun (b,value) -> Automation.AutomationProperties.SetName(b,value)),ValueNone)
            Builder.AttrBuilder<Button>.CreateProperty(Automation.AutomationProperties.AutomationIdProperty,name,ValueNone)
            Button.tip tooltip
            Button.padding (Thickness((if label="" then 7. else 10.),4.))
            Button.minWidth 34.
            Button.height 36.
            Button.cornerRadius 8.
            Button.verticalAlignment VerticalAlignment.Center
            Button.horizontalContentAlignment HorizontalAlignment.Center
            Button.verticalContentAlignment VerticalAlignment.Center
            Button.foreground color
            Button.background bg
            Button.borderBrush (if key="copy" then "#DCE0ED" else "Transparent")
            Button.content (row 7. [
                if key<>"" then glyph key color 20.
                if label<>"" then
                    TextBlock.create [
                        TextBlock.text label
                        TextBlock.maxWidth 196.
                        TextBlock.textTrimming TextTrimming.CharacterEllipsis
                        TextBlock.verticalAlignment VerticalAlignment.Center
                    ]
            ])
            Button.isEnabled enabled
            Button.onClick ((fun _ -> if enabled then invoke()),SubPatchOptions.Always)
        ] |> View.withKey name

    let action name label invoke = button name label "" label false false true invoke
    let icon name key hint invoke = button name hint key "" false false true invoke

    let sep () =
        Border.create [
            Border.margin (Thickness(6.,0.))
            Border.background "#E5E6F0"
            Border.width 1.
            Border.height 20.
        ]

    let private floater (margin:Thickness) (x:HorizontalAlignment) (y:VerticalAlignment) (actions:IView list) =
        Border.create [
            Border.horizontalAlignment x
            Border.verticalAlignment y
            Border.margin margin
            Border.cornerRadius 14.
            Border.background "White"
            Border.borderBrush "#E7E6EF"
            Border.borderThickness 1.
            Border.boxShadow (BoxShadow.Parse "0 4 14 0 #100F1740")
            Border.padding 5.
            Border.child (row 3. actions)
        ]

    let floating x y actions = floater (Thickness 19.) x y actions
    let private inspector (board:Board) actions =
        let bottom = if board.Bounds.Width<1140. then 77. else 19.
        floater (Thickness(5.,6.,5.,bottom)) HorizontalAlignment.Center VerticalAlignment.Bottom actions

    let primitives =
        [ "rect","矩形"; "circle","椭圆"; "diamond","菱形"; "tri","三角形"
          "line","直线"; "arrow","箭头"; "both","双向箭头"; "star","星形"
          "hex","六边形"; "cylinder","数据库"; "cloud","云"; "chat","对话框" ]

    let toolbar (board:Board) insertImage =
        floating HorizontalAlignment.Center VerticalAlignment.Top [
            for key,tip in ["select","选择 V";"hand","平移 H";"rect","矩形 R";"circle","椭圆 O";"arrow","箭头 A";"pen","画笔 P · 按 V 选择单笔";"high","高亮 M";"text","文字 T";"num","连续编号 N · 按 V 结束";"note","便签 S";"grid","网格 G"] do
                if key="rect" || key="note" then sep()
                button ("tool_"+key) tip key "" (board.Tool=key) false true (fun () -> board.SetTool key)
            icon "tool_image" "image" "插入图片 · 也可按 Ctrl+V 粘贴" insertImage
        ]

    let colors = [|"#292A3A";violet;"#407CEF";"#11A586";"#F3AE30";"#EF525E"|]

    let start login puzzle openId =
        StackPanel.create [
            StackPanel.horizontalAlignment HorizontalAlignment.Center
            StackPanel.verticalAlignment VerticalAlignment.Center
            StackPanel.spacing 14.
            StackPanel.children [
                TextBlock.create [
                    TextBlock.horizontalAlignment HorizontalAlignment.Center
                    TextBlock.text "从左侧拖入图形，或按 Ctrl + V 粘贴截图"
                    TextBlock.foreground "#626981"
                    TextBlock.fontSize 16.
                    TextBlock.isHitTestVisible false
                ]
                row 8. [
                    button "loginDemo" "新建可编辑的登录流程图" "rect" "登录示例" true false true login
                    button "gridDemo" "新建可编辑的 5 × 5 网格" "grid" "填格示例" true false true puzzle
                    button "openById" "打开 Agent 提供的本机画布" "share" "通过 ID 打开" true false true openId
                ]
            ]
        ] |> View.withKey "start"

    let imageActions locked toggle replace remove =
        Border.create [
            Border.dock Dock.Bottom
            Border.horizontalAlignment HorizontalAlignment.Center
            Border.cornerRadius 9.
            Border.background "White"
            Border.borderBrush "#E7E6EF"
            Border.borderThickness 1.
            Border.child (row 2. [
                button "toggleLock" "锁定后不会误选或拖动底图" "lock" (if locked then "底图已锁定" else "锁定底图") locked false true toggle
                if not locked then
                    icon "replaceImage" "image" "用剪贴板的图片更换底图" replace
                    icon "removeImage" "trash" "移除底图" remove
            ])
        ]

    let notice value =
        Border.create [
            Border.horizontalAlignment HorizontalAlignment.Center
            Border.verticalAlignment VerticalAlignment.Top
            Border.margin (Thickness(0.,84.,0.,0.))
            Border.padding (Thickness(15.,9.))
            Border.cornerRadius 9.
            Border.isHitTestVisible false
            Border.background "#EF272739"
            Border.child (TextBlock.create [
                TextBlock.name "notice"
                TextBlock.foreground "White"
                TextBlock.text (value:string)
            ] |> View.withKey "notice")
        ]

    let private shapeProperties (board:Board) save =
        let first = if board.Selected.Length=0 then board.BrushStyle else board.Selected[0]
        let changeWeight d = board.Style(fun o -> { o with Weight=max 1. (min 32. (o.Weight+d)) })
        inspector board [
            let sticky = first.Kind="note"
            let swatches =
                if sticky then [|"#FFF1A8";"#E2DAFF";"#CFE7FF";"#BFF3DE";"#FFDBB4";"#FFD9E4"|]
                elif first.Kind="image" then [||] else colors
            for i,c in swatches |> Array.indexed do
                Button.create [
                    Button.name ("color"+string i)
                    Button.tip (if sticky then "便签底色" else "线条颜色")
                    Button.width 27.
                    Button.height 29.
                    Button.verticalAlignment VerticalAlignment.Center
                    Button.padding (Thickness 3.)
                    Button.background "Transparent"
                    Button.borderBrush (if sticky && first.Fill=c then "#544E72" elif not sticky && first.Stroke=c then c else "Transparent")
                    Button.cornerRadius 14.
                    Button.content (Border.create [
                        Border.width 18.
                        Border.height 18.
                        Border.cornerRadius 9.
                        Border.background c
                    ])
                    Button.onClick ((fun _ -> board.Style(fun o -> if sticky then {o with Fill=c} else {o with Stroke=c})),SubPatchOptions.Always)
                ] |> View.withKey ("color"+string i)
            match Labels.tryFind first with
            | Some label when board.Selected.Length=1 -> icon "editText" "text" "编辑文字" (fun () -> board.Edit(label,false))
            | _ -> ()
            if not (Scene.isSegment first || List.contains first.Kind ["text";"note";"pen";"high";"num";"image"]) then
                icon "fill" "paint" "填充 · 浅色／实色／透明／白色" (fun () ->
                    board.Style(fun o ->
                        let soft = (Draw.tint 56uy o.Stroke).Color.ToString()
                        let f =
                            if (Color.Parse o.Fill)=Colors.White then soft
                            elif o.Fill=o.Stroke then "#00000000"
                            elif o.Fill="#00000000" then "#FFFFFF"
                            else o.Stroke
                        {o with Fill=f}))
            if first.Kind<>"image" then sep()
            if Scene.hasText first then
                let font delta =
                    board.Style(fun o ->
                        if not (Scene.hasText o) then o
                        else Draw.withText o.Text {o with FontSize=max 6. (min 240. (o.FontSize+delta))})
                icon "smaller" "minus" "减小字号" (fun () -> font -2.)
                heading (sprintf "%.0f" first.FontSize) 13.
                icon "bigger" "plus" "增大字号" (fun () -> font 2.)
            elif not (List.contains first.Kind ["high";"num";"image";"group"]) then
                icon "thinner" "minus" "线条变细" (fun () -> changeWeight -1.)
                heading (sprintf "%g" first.Weight) 13.
                icon "thicker" "plus" "线条加粗" (fun () -> changeWeight 1.)
            if first.Kind<>"image" then sep()
            if board.Selected.Length>=2 && not (board.Selected |> Array.exists (fun o -> o.Background)) then icon "group" "group" "组合 Ctrl+G" (fun () -> board.Group false)
            elif first.Kind="group" then action "ungroup" "拆分" (fun () -> board.Group true)
            if board.Selected.Length=0 then action "endPen" (if board.Tool="num" then "结束编号" else "完成") board.Reset
            else
                icon "duplicate" "copy" "复制一份 Ctrl+D" board.Duplicate
                icon "store" "save" "存入我的图库" save
                icon "delete" "trash" "删除 Delete" board.Delete
                icon "organize" "more" "图层、位置与尺寸" board.Organize
        ]

    let properties (board:Board) save =
        match board.Selected with
        | [|o|] when o.Kind="grid" ->
            let row,col = board.CellPosition o
            inspector board [
                button "editCell" "编辑单格 Enter" "pen" $"第 {row} 行 · 第 {col} 列" false false true (fun () -> board.GridDialog(Some o,true))
                action "gridSettings" "说明与标号" (fun () -> board.GridDialog(Some o,false))
                if Examples.canExplain o then
                    button "showAnswer" "示例解题步骤" "spark" "演示解答" true false true (fun () -> board.Style Examples.explain)
                sep()
                icon "duplicate" "copy" "复制一份 Ctrl+D" board.Duplicate
                icon "store" "save" "存入我的图库" save
                icon "delete" "trash" "删除网格" board.Delete
                icon "organize" "more" "图层、位置与尺寸" board.Organize
            ]
        | _ -> shapeProperties board save
