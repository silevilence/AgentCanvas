namespace AgentCanvas

open System
open System.Text.Json.Nodes
open Avalonia.Media

/// Wire values are validated before any document or authorization is persisted.
module Commands =
    open JsonFields

    // Items are stored in canvas coordinates. MCP drawing instructions on an
    // annotated image always refer to original pixels, independent of the view.
    type Space =
        { Left:float; Top:float; K:float; Width:int; Height:int }
        member s.ToX value = s.Left + value*s.K
        member s.ToY value = s.Top + value*s.K
        member s.X value = (value-s.Left)/s.K
        member s.Y value = (value-s.Top)/s.K
    let plain = {Left=0.;Top=0.;K=1.;Width=0;Height=0}
    let space (items:Item array) =
        match items |> Array.tryFind (fun o -> o.Background && o.SourceW>0) with
        | None -> plain
        | Some o -> {Left=o.X;Top=o.Y;K=o.W/float o.SourceW;Width=o.SourceW;Height=o.SourceH}

    let private samples (s:Space) (fields:JsonObject) =
        let read (value:JsonNode) =
            match value with
            | :? JsonValue as n ->
                match n.TryGetValue<double>() with
                | true,v when Double.IsFinite v && abs v<=1000000. -> v
                | _ -> fail "笔迹坐标必须是有效数字。"
            | _ -> fail "笔迹坐标必须是数字。"
        match fields["points"] with
        | :? JsonArray as points when points.Count>0 && points.Count<=20000 ->
            [| for point in points do
                   match point with
                   | :? JsonArray as pair when pair.Count=2 -> Avalonia.Point(s.ToX (read pair[0]),s.ToY (read pair[1]))
                   | _ -> fail "每个点应为 [x,y]。" |]
        | _ -> fail "每笔需要 1 到 20000 个点。"

    let private itemFields =
        [ "op";"kind";"x";"y";"x2";"y2";"width";"height";"stroke";"fill";"weight";"points";"text";"fontSize" ]

    let private parseItem (s:Space) (fields:JsonObject) (original:Item option) =
        if isNull fields then fail "图形不能为空。"
        let existing = original.IsSome
        let kind = match original with Some old -> old.Kind | _ -> str fields "kind" "rect"
        if not (Kinds.simple.Contains kind) then
            fail $"不支持绘制 {kind}。"
        let scaled key fallback = s.K * positive key 100000. (number fields key (fallback/s.K))
        let has key = fields.ContainsKey key
        let o =
            match original with
            | Some old -> old
            | None ->
                let shape = Scene.shape kind
                { shape with X=s.Left;Y=s.Top;W=shape.W*s.K;H=shape.H*s.K
                             Fill=(if s.Width>0 && List.contains kind ["circle";"rect";"diamond"] then "#00000000" else shape.Fill)
                             Weight=shape.Weight*s.K; FontSize=shape.FontSize*s.K }
        let o =
            { o with
                Stroke=str fields "stroke" o.Stroke |> color
                Fill=str fields "fill" o.Fill |> color
                Weight=if has "weight" then s.K * positive "weight" 64. (number fields "weight" 0.) else o.Weight }
        let x coord = number fields "x" (s.X coord) |> s.ToX
        let y coord = number fields "y" (s.Y coord) |> s.ToY
        if not (Scene.isSegment o) && (has "x2" || has "y2") then fail "仅线段支持 x2 和 y2。"
        if kind<>"pen" && has "points" then fail "仅笔迹支持 points。"
        if not (Scene.hasText o || kind="num") && (has "text" || has "fontSize") then fail "该图形不支持文字。"
        if Scene.isSegment o then
            if has "width" || has "height" then fail "线段请用起点 x,y 与终点 x2,y2。"
            let a,b =
                if existing then
                    let pts = Scene.vertices o
                    pts[0],Array.last pts
                else Avalonia.Point(s.Left,s.Top),Avalonia.Point(s.Left+124.*s.K,s.Top)
            let start = Avalonia.Point(x a.X,y a.Y)
            let finish = Avalonia.Point(s.ToX (number fields "x2" (s.X b.X)),s.ToY (number fields "y2" (s.Y b.Y)))
            if Scene.distance start finish<0.1*s.K then fail "线段端点不能重合。"
            let path = if existing then Scene.vertices o else [|start;finish|]
            path[0] <- start
            path[path.Length-1] <- finish
            Scene.path path o
        elif kind="pen" then
            if has "width" || has "height" then fail "笔迹按采样点确定大小。"
            if has "points" && (has "x" || has "y") then fail "笔迹的 points 为绝对坐标，不能同时提供 x 或 y。"
            if has "points" || not existing then Scene.path (samples s fields) o
            else Scene.at (Avalonia.Point(x o.X,y o.Y)) o
        else
            let o = {o with X=x o.X; Y=y o.Y; W=scaled "width" o.W; H=scaled "height" o.H}
            if Scene.hasText o || kind="num" then
                let text = str fields "text" o.Text
                if String.IsNullOrWhiteSpace text || text.Length>4096 then fail "文字应为 1 到 4096 个字符。"
                if kind="num" then
                    if text.Length>6 then fail "编号请限制在 6 个字符内。"
                    { o with Text=text }
                else
                    let font = number fields "fontSize" (o.FontSize/s.K) |> positive "fontSize" 240.
                    Draw.withText text {o with FontSize=font*s.K}
            else o

    let integer fields key required =
        let number = number fields key required
        if truncate number<>number then fail $"{key} 必须是整数。"
        int number

    let flag (fields:JsonObject) (key:string) fallback =
        match fields[key] with
        | null -> fallback
        | v ->
            try v.GetValue<bool>()
            with _ -> fail $"{key} 应为布尔值。"

    let private setCell (grid:Item) (f:JsonObject) =
        if grid.Kind<>"grid" then fail "只能在网格上修改单格。"
        let row,col = integer f "row" 0.,integer f "column" 0.
        let cell = grid.Cells[Puzzle.index grid row col]
        Puzzle.change row col { Value=str f "text" cell.Value
                                Fill=str f "fill" cell.Fill |> color
                                Emphasis=flag f "emphasis" cell.Emphasis } grid

    let private readGrid (s:Space) (f:JsonObject) existing =
        let o =
            match existing with
            | Some (grid:Item) ->
                validateKeys ["op";"id";"x";"y";"labels";"caption"] f
                Puzzle.describe (str f "caption" grid.Text) (flag f "labels" grid.Labels) grid
            | None ->
                validateKeys ["op";"kind";"x";"y";"labels";"caption";"rows";"columns";"cellSize";"cells"] f
                let pitch = number f "cellSize" 72. |> positive "cellSize" 320.
                if pitch<16. then fail "单格尺寸至少 16。"
                let grid =
                    Puzzle.create (integer f "rows" 0.) (integer f "columns" 0.)
                                  (flag f "labels" true) (str f "caption" "") (pitch*s.K)
                let grid = Scene.at (Avalonia.Point(s.Left,s.Top)) grid
                match f["cells"] with
                | null -> grid
                | :? JsonArray as cells when cells.Count<=grid.Cells.Length ->
                    (grid,cells)
                    ||> Seq.fold (fun g node ->
                        match node with
                        | :? JsonObject as entry ->
                            validateKeys ["row";"column";"text";"fill";"emphasis"] entry
                            setCell g entry
                        | _ -> fail "cells 中每项都需要 row 与 column。")
                | _ -> fail "cells 应为数组，条目数量不能超过网格格数。"
        Scene.at (Avalonia.Point(s.ToX(number f "x" (s.X o.X)),s.ToY(number f "y" (s.Y o.Y)))) o

    let private placeInstance (s:Space) fields existing (shape:Item) =
        let x,y,width =
            if existing then s.X shape.X,s.Y shape.Y,shape.W/s.K
            else 0.,0.,shape.W

        let label = str fields "text" ""
        let shape =
            if label.Length>4096 then fail "组件标签过长。"
            elif label="" then shape
            else
                match Labels.tryFind shape with
                | Some target -> Labels.replace target label shape
                | _ -> fail "组件没有可编辑标签。"
        let p = Avalonia.Point(s.ToX (number fields "x" x),s.ToY (number fields "y" y))
        if shape.W=0. then Scene.at p shape
        else
            let w = number fields "width" width |> positive "width" 100000.
            let factor = w*s.K/shape.W
            Scene.resize (Avalonia.Rect(p,Avalonia.Size(w*s.K,shape.H*factor))) shape

    let createItem (shelf:Shelf) s (fields:JsonObject) =
        if isNull fields then fail "图形不能为空。"
        if str fields "kind" ""="component" then
            validateKeys ["kind";"op";"componentId";"x";"y";"width";"text"] fields
            shelf.Instantiate (str fields "componentId" "") |> placeInstance s fields false
        elif str fields "kind" ""="grid" then readGrid s fields None
        else
            validateKeys itemFields fields
            parseItem s fields None

    let create shelf title (items:JsonObject array) =
        if isNull items || items.Length>2000 then fail "items 应为数组，最多 2000 项。"
        if String.IsNullOrWhiteSpace title || title.Length>80 then fail "标题应为 1 到 80 个字符。"
        let layout = Placement([||],1.,createItem shelf plain)
        items |> Array.iteri (fun i fields ->
            try layout.Add fields
            with CanvasError msg -> fail $"第 {i+1} 个对象无效。{msg}")
        { Scene.empty title with Items=Scene.stack (layout.Items.ToArray()) }

    let updateItem s (fields:JsonObject) (o:Item) =
        if o.Kind="grid" then readGrid s fields (Some o)
        elif o.Kind="group" then
            validateKeys ["id";"op";"x";"y";"width";"text"] fields
            placeInstance s fields true o
        else
            validateKeys ("id"::List.except ["kind"] itemFields) fields
            parseItem s fields (Some o)

    let apply shelf (changes:JsonObject array) (doc:Document) =
        if isNull changes || changes.Length=0 || changes.Length>2000 then fail "一次修改应提供 1 至 2000 项变更。"
        let s = space doc.Items
        let layout = Placement(doc.Items,s.K,createItem shelf s)
        let result = layout.Items
        changes |> Array.iteri (fun i fields ->
            try
                if isNull fields then fail "变更不能为空。"
                match str fields "op" "" with
                | "add" ->
                    layout.Add fields
                | ("delete"|"update"|"set_cell") as op ->
                    let key = str fields "id" ""
                    let index = result.FindIndex(fun o -> o.Id=key)
                    if index<0 then fail "找不到指定对象。"
                    if result[index].Locked then fail "对象已锁定。"
                    if op="delete" then
                        validateKeys ["op";"id"] fields
                        result.RemoveAt index
                    elif op="set_cell" then
                        validateKeys ["op";"id";"row";"column";"text";"fill";"emphasis"] fields
                        result[index] <- setCell result[index] fields
                    else result[index] <- updateItem s fields result[index]
                | _ -> fail "操作 op 应为 add、update、set_cell 或 delete。"
            with CanvasError msg -> fail $"第 {i+1} 项变更失败。{msg}")
        if result.Count>2000 then fail "画布对象过多。"
        { doc with Items=Scene.stack (result.ToArray()); Version=doc.Version+1 }
