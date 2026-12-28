namespace AgentCanvas

open System
open System.Collections.Generic
open System.Text.Json.Nodes
open Avalonia
open Avalonia.Media
open JsonFields

/// Geometry conversion only. No external references, script evaluation or font loading.
module internal Excalidraw =
    let private flag (f:JsonObject) (key:string) =
        match f[key] with
        | null -> false
        | v -> v.GetValue<bool>()

    let private rgba opacity text =
        let raw = color text
        if opacity=100. then raw
        else
            let c = Color.Parse raw
            Color.FromArgb(byte (float c.A*opacity/100.),c.R,c.G,c.B).ToString()

    let private path (f:JsonObject) x y shape =
        let coord (v:JsonNode) =
            let n = v.GetValue<float>()
            if not (Double.IsFinite n) || abs n>1000000. then fail "点坐标无效"
            n
        match f["points"] with
        | :? JsonArray as array when array.Count>0 ->
            let values =
                [|for pair in array do
                      match pair with
                      | :? JsonArray as xy when xy.Count>=2 -> Point(x+coord xy[0],y+coord xy[1])
                      | _ -> fail "路径点必须是 [x,y]" |]
            if Scene.isSegment shape && values.Length<2 then fail "折线缺少端点"
            Scene.path values shape
        | _ -> fail "没有可绘制的路径"

    let private element warn (f:JsonObject) =
        let x,y = number f "x" 0.,number f "y" 0.
        let width,height = number f "width" 0.,number f "height" 0.
        let opacity = number f "opacity" 100.
        if opacity<0. || opacity>100. then fail "不透明度无效"
        let stroke = str f "strokeColor" "#1B1B1F" |> rgba opacity
        let fill = str f "backgroundColor" "transparent" |> rgba opacity
        let weight = number f "strokeWidth" 1. |> positive "strokeWidth" 128.
        if number f "roughness" 1.<>0. || str f "fillStyle" "solid"<>"solid" then
            warn "手绘纹理及斜线填充会简化为平滑线和纯色。"
        if str f "strokeStyle" "solid"<>"solid" || f["roundness"]<>null || str f "strokeSharpness" "sharp"="round" then
            warn "虚线、圆角和曲线连接可能简化。"
        if f["link"]<>null then warn "外部链接已忽略，不会打开。"
        if f["startBinding"]<>null || f["endBinding"]<>null || f["containerId"]<>null then
            warn "绑定关系会转换为静态位置，移动时不会自动跟随。"
        let angle = number f "angle" 0.
        let baseShape =
            {Scene.rectangle (min x (x+width)) (min y (y+height)) with
                W=abs width;H=abs height;Stroke=stroke;Fill=fill;Weight=weight;Angle=angle}
        let kind = str f "type" ""
        match kind with
        | "rectangle" | "ellipse" | "diamond" ->
            let mapped = if kind="rectangle" then "rect" elif kind="ellipse" then "circle" else kind
            if width=0. || height=0. then fail "形状为空"
            {baseShape with Kind=mapped}
        | "text" ->
            warn "文本使用本机字体，字形和换行可能变化。"
            let value = str f "text" ""
            if value.Length>4096 || String.IsNullOrEmpty value then fail "文本缺失或过长"
            let font = number f "fontSize" 20. |> positive "fontSize" 2048.
            let label = Draw.withText value {baseShape with Kind="text";FontSize=font}
            if width>0. && height>0. then Scene.centered (Scene.bounds baseShape).Center label else label
        | "line" | "arrow" | "freedraw" | "draw" ->
            let isInk = kind="freedraw" || kind="draw"
            if isInk then warn "自由笔迹保留轨迹，笔压会简化。"
            for field in ["startArrowhead";"endArrowhead"] do
                let tip = str f field ""
                if tip<>"" && tip<>"arrow" then warn "圆点、横线等特殊端点会改成普通箭头。"
            if (Color.Parse fill).A>0uy then warn "折线与自由笔迹只保留轨迹，不保留内部填充。"
            let hasStart = not(String.IsNullOrEmpty(str f "startArrowhead" ""))
            let hasEnd =
                if f.ContainsKey "endArrowhead" then not (String.IsNullOrEmpty(str f "endArrowhead" ""))
                else kind="arrow"
            let mapped =
                if isInk then "pen"
                elif hasStart && hasEnd then "both"
                elif hasStart || hasEnd then "arrow"
                else "line"
            let o = path f x y {baseShape with Kind=mapped}
            let o =
                if angle=0. then o
                else
                    let points = Scene.vertices o |> Array.map (Scene.rotation o).Transform
                    Scene.path points {o with Angle=0.}
            if hasStart && not hasEnd then {o with Points=Array.rev o.Points} else o
        | unsupported -> fail $"不支持图元 {unsupported}"

    // Excalidraw lists the innermost group first. Preserve paint order by
    // grouping consecutive siblings, including when an old file interleaves groups.
    let private groups (f:JsonObject) =
        match f["groupIds"] with
        | null -> [||]
        | :? JsonArray as ids when ids.Count<=15 ->
            [| for id in ids do
                   let value = id.GetValue<string>()
                   if String.IsNullOrEmpty(value) || value.Length>256 then fail "分组标识无效"
                   value |] |> Array.rev
        | _ -> fail "分组过深或结构无效"

    let private compose warn (shapes:(string array*Item) array) =
        let rec collect depth start stop =
            let result = ResizeArray<Item>()
            let seen = HashSet<string>()
            let mutable i = start
            while i<stop do
                let ids,o = shapes[i]
                if depth>=ids.Length then
                    result.Add o
                    i <- i+1
                else
                    let key = ids[depth]
                    if not (seen.Add key) then warn "交错的组按图层顺序分段保留。"
                    let inGroup (path:string array,_) = depth<path.Length && path[depth]=key
                    let first = i
                    while i<stop && inGroup shapes[i] do i <- i+1
                    result.Add (collect (depth+1) first i)
            match result.Count with
            | 0 -> fail "无可用图元"
            | 1 -> result[0]
            | _ -> Scene.group (result.ToArray())
        let result = collect 0 0 shapes.Length
        if Scene.depth result>16 then fail "组合超过 16 层"
        result

    let private entries (root:JsonObject) =
        let version = root["version"].GetValue<int>()
        let raw =
            match version with
            | 1 -> root["library"].AsArray()
            | 2 -> root["libraryItems"].AsArray()
            | _ -> fail "不支持该 Excalidraw 图形库版本。"
        if raw.Count=0 || raw.Count>256 then fail "应有 1 到 256 个组件。"
        let entry index (value:JsonNode) =
            let fallback = $"组件 {index+1}"
            match version,value with
            | 1,_ -> fallback,value
            | 2,(:? JsonObject as item) ->
                try
                    let name = (str item "name" "").Trim()
                    (if name="" then fallback else name),item["elements"]
                with CanvasError _ -> fallback,null
            | _ -> fallback,null
        version,raw |> Seq.mapi entry |> Seq.toArray

    let convert title (root:JsonObject) =
        let version,items = entries root
        let warnings = HashSet<string>()
        let skipped = ResizeArray<string>()
        let warn (text:string) = warnings.Add text |> ignore
        let mutable objects,points = 0,0
        let parts = ResizeArray<PortableSymbol>()
        for name,node in items do
            match node with
            | :? JsonArray as elements ->
                objects <- objects+elements.Count
                for e in elements do
                    match e with
                    | :? JsonObject as shape ->
                        match shape["points"] with
                        | :? JsonArray as path -> points <- points+path.Count
                        | _ -> ()
                    | _ -> ()
            | _ -> ()
            if objects>4096 || points>100000 then fail "超过 4096 个对象或 10 万路径点。"
            try
                if name.Length>80 then fail "名称过长"
                let shapes =
                    [|for value in node.AsArray() do
                          let f = value.AsObject()
                          if not (flag f "isDeleted") then
                              yield groups f,element warn f |]
                let result = compose warn shapes
                let symbol = Scene.at (Point(0.,0.)) result
                parts.Add {Name=name;Category="Excalidraw";Shape=symbol;Source= $"Excalidraw v{version} · {title}"}
            with
            | CanvasError reason -> skipped.Add(name+" · "+reason)
            | _ -> skipped.Add(name+" · 条目结构无效")
        let pack = {Format="agentcanvas-library";Version=1;Name=title;Items=parts.ToArray();Images=[||]}
        {Package=pack;Skipped=skipped.ToArray();Warnings=warnings |> Array.ofSeq}
