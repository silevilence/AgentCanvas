namespace AgentCanvas

open Avalonia
open Avalonia.Controls
open Avalonia.Media

type Symbol =
    { Key: string
      Name: string
      Category: string
      Source: string
      Shape: Item
      Shared: bool }

/// Original templates made out of the same editable shapes as a user's drawing.
module Templates =
    let navy = "#292A3A"
    let accent = "#8064F1"
    let paper = "#FFFFFF"
    let pale = "#F0EEFF"
    let muted = "#777E91"

    let form kind x y w h fill =
        { Scene.shape kind with X=x;Y=y;W=w;H=h;Fill=fill }

    let rect = form "rect"
    let oval = form "circle"
    let plain x y w h fill = {rect x y w h fill with Weight=0.; Stroke=fill}
    let path kind color weight coords =
        let points = coords |> List.map (fun (x,y) -> Point(x,y)) |> Array.ofList
        Scene.path points {Scene.shape kind with Stroke=color;Weight=weight}

    let line x y x2 y2 = path "line" navy 2. [x,y;x2,y2]
    let text size color value =
        Draw.withText value {Scene.shape "text" with FontSize=size;Stroke=color;Weight=0.}

    let label cx cy size color value =
        text size color value |> Scene.centered (Point(cx,cy))
    let group (children:Item list) = children |> Array.ofList |> Scene.group
    let template category key name children =
        {Key=key;Name=name;Category=category;Source="AgentCanvas 原创";Shape=group children;Shared=true}

    let window w h =
        [rect 0. 0. w h paper
         line 0. 38. w 38.
         for i,c in List.indexed ["#FF8D81";"#FFD578";"#87DBCB"] do
             {oval (16.+15.*float i) 15. 8. 8. c with Weight=1.4}]

    let wires = lazy (
        let ui = template "UI 线框"
        [
            ui "window" "窗口" (window 432. 360.)
            ui "phone" "手机框" [
                rect 0. 0. 183. 347. paper
                rect 12. 28. 159. 285. "#F9F9FE"
                line 75. 14. 109. 14.
                line 70. 329. 114. 329.
            ]
            ui "button" "按钮" [
                rect 0. 0. 132. 46. accent
                label 66. 23. 18. paper "按钮"
            ]
            ui "input" "输入框" [
                rect 0. 0. 294. 46. paper
                line 14. 13. 14. 33.
                Scene.at (Point(23.,9.)) (text 17. muted "请输入内容")
            ]
            ui "check" "复选框" [
                rect 0. 0. 28. 28. pale
                path "pen" navy 2.6 [5.,14.;12.,21.;23.,7.]
                Scene.at (Point(36.,1.)) (text 16. navy "选项")
            ]
            ui "list" "列表" [
                for i in 0..2 do
                    let y = 40.*float i
                    oval 0. (y+9.) 7. 7. navy
                    Scene.at (Point(21.,y)) (text 16. navy ("列表项 "+string(i+1)))
                    if i<2 then {line 0. (y+33.) 171. (y+33.) with Stroke="#CBD0DE";Weight=1.}
            ]
            ui "sidebar" "侧栏" [
                rect 0. 0. 246. 210. paper
                line 75. 0. 75. 210.
                plain 7. 10. 61. 24. pale
                for i in 0..4 do
                    let y = 22.+float i*36.
                    line 15. y 57. y
            ]
            ui "dialog" "弹窗" [
                rect 0. 0. 285. 156. paper
                Scene.at (Point(20.,18.)) (text 19. navy "确认操作")
                Scene.at (Point(20.,55.)) (text 15. muted "是否保存修改？")
                rect 181. 101. 84. 36. accent
                label 223. 119. 16. paper "确定"
            ]
            ui "picture" "图片框" [
                rect 0. 0. 209. 129. paper
                oval 139. 16. 29. 29. "#FFE7A3"
                path "pen" navy 2. [1.,113.;67.,44.;116.,94.;146.,65.;208.,120.]
            ]
            ui "titlebar" "标题栏" [
                rect 0. 0. 307. 53. paper
                Scene.at (Point(13.,10.)) (text 18. navy "页面标题")
                line 267. 29. 277. 29.
                line 284. 21. 293. 30.
                line 284. 30. 293. 21.
            ]
            ui "tabs" "标签页" [
                rect 0. 0. 255. 111. paper
                line 0. 40. 255. 40.
                line 85. 0. 85. 40.
                line 170. 0. 170. 40.
                for i,v in List.indexed ["概览";"详情";"设置"] do label (42.5+85.*float i) 20. 14. navy v
                plain 1. 38. 83. 3. accent
            ]
            ui "toggle" "开关" [
                rect 0. 0. 66. 32. accent
                oval 38. 4. 24. 24. paper
            ]
        ])

    let builtins () = wires.Value

module Labels =
    let rec tryFind (o:Item) =
        if Scene.hasText o then Some o else Array.tryPick tryFind o.Children

    let rec atPoint p (o:Item) =
        if Scene.hasText o && (Scene.bounds o).Contains(p:Point) then Some o
        else o.Children |> Array.rev |> Array.tryPick (atPoint p)

    let replace (target:Item) value (root:Item) =
        let fit (container:Item) (o:Item) =
            let newText = Draw.withText value o
            let maxW = max o.W (container.W - 16.)
            let fitted =
                if newText.W<=maxW then newText
                else Draw.withText value {o with FontSize=o.FontSize*maxW/newText.W*0.96}
            let boundary = Scene.bounds container
            let r = Scene.bounds o
            let centered = abs (r.Center.X-boundary.Center.X)<container.W*0.1
            let x = if centered then boundary.Center.X-fitted.W/2. else o.X
            let x = min x (boundary.Right-fitted.W)
            let y = max boundary.Y (min (r.Center.Y-fitted.H/2.) (boundary.Bottom-fitted.H))
            Scene.at (Point(x,y)) fitted
        let rec within (parent:Item) =
            let children =
                parent.Children |> Array.map (fun child ->
                    if child.Id=target.Id then fit parent child
                    elif child.Children.Length>0 then within child
                    else child)
            {parent with Children=children}
        if root.Id=target.Id then Draw.withText value root else within root

type Thumbnail(shape:Item,lookup,width,height) =
    inherit Control(Width=width,Height=height,IsHitTestVisible=false)
    override _.Render ctx =
        let r = Scene.inkBounds shape
        let scale = min ((width-4.)/max 1. r.Width) ((height-4.)/max 1. r.Height)
        let x,y = width/2.-r.Center.X*scale,height/2.-r.Center.Y*scale
        use _transform = ctx.PushTransform(Matrix.CreateScale(scale,scale)*Matrix.CreateTranslation(x,y))
        let visible =
            if width>=100. then shape
            else Scene.leaves (fun o ->
                if o.Kind="text" && o.FontSize*scale<7. then
                    let y = o.Y+o.H/2.
                    let path = Templates.line o.X y (o.X+o.W) y
                    {path with Stroke=o.Stroke; Weight=1.25/scale}
                elif o.Weight<=0. || Scene.hasText o then o
                else {o with Weight=max o.Weight (1.25/scale)}) shape
        Draw.item lookup ctx visible
