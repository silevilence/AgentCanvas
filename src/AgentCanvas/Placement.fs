namespace AgentCanvas

open System
open System.Collections.Generic
open System.Text.Json.Nodes
open Avalonia
open JsonFields

/// Count nested members as soon as a template is expanded, before the next
/// copy can be added. Apply the same limits to reads of hand-made drawings.
type internal ContentBudget() =
    let mutable nodes,points,cells,letters = 0,0,0,0
    member this.Include(o:Item) =
        nodes <- nodes+1
        points <- points+o.Points.Length
        cells <- cells+o.Cells.Length
        letters <- letters+o.Text.Length
        if nodes>12000 || points>200000 || cells>32000 || letters>1000000 then
            fail "内容超过本机 MCP 限额。请分图或按对象读取。最多 12000 个对象（含组合成员）、20 万个点、32000 个单元格和 100 万字。"
        Array.iter this.Include o.Children

/// References are local to a single batch. Earlier items are available by key,
/// existing objects by ID. Computed positions are intentionally not live links.
type internal Placement(initial:Item array,scale:float,create:JsonObject -> Item) =
    let items = ResizeArray(initial)
    let aliases = Dictionary<string,string>()
    let additions = ContentBudget()

    let resolve (key:string) =
        let id = match aliases.TryGetValue key with true,id -> id | _ -> key
        match items |> Seq.tryFind (fun o -> o.Id=id) with
        | Some o -> Scene.visualBounds o
        | None -> fail $"引用 {key} 不存在，请使用已有对象 ID 或同批前面对象的 key。"

    let details (fields:JsonObject) (name:string) =
        match fields[name] with
        | :? JsonObject as obj -> obj
        | _ -> fail $"{name} 需要一个对象。"

    let place (args:JsonObject) (o:Item) =
        let sides = ["below";"above";"leftOf";"rightOf"]
        validateKeys ("gap"::"align"::sides) args
        let side =
            match List.filter args.ContainsKey sides with
            | [value] -> value
            | _ -> fail "place 只能指定一个方向。"
        let target = resolve (str args side "")
        let gap = number args "gap" 12. * scale
        let box = Scene.visualBounds o
        let aligned start finish length low high =
            match str args "align" "center" with
            | "center" -> (start+finish-length)/2.
            | name when name=low -> start
            | name when name=high -> finish-length
            | _ -> fail $"align 可选 {low}、center 或 {high}。"
        let x,y =
            match side with
            | "below" | "above" ->
                let left = aligned target.Left target.Right box.Width "left" "right"
                left,(if side="below" then target.Bottom+gap else target.Top-gap-box.Height)
            | _ ->
                let top = aligned target.Top target.Bottom box.Height "top" "bottom"
                (if side="leftOf" then target.Left-gap-box.Width else target.Right+gap),top
        Scene.move (x-box.X) (y-box.Y) o

    let anchor (args:JsonObject) =
        validateKeys ["target";"edge"] args
        let r = resolve (str args "target" "")
        match str args "edge" "" with
        | "left" -> Point(r.Left,r.Center.Y)
        | "right" -> Point(r.Right,r.Center.Y)
        | "top" -> Point(r.Center.X,r.Top)
        | "bottom" -> Point(r.Center.X,r.Bottom)
        | "center" -> r.Center
        | _ -> fail "edge 可选 left、right、top、bottom 或 center。"

    member _.Items = items

    member _.Add(fields:JsonObject) =
        if isNull fields then fail "图形不能为空。"
        let key = str fields "key" ""
        let has = fields.ContainsKey
        if has "key" && (String.IsNullOrWhiteSpace key || key.Length>80 || aliases.ContainsKey key || items.Exists(fun o -> o.Id=key)) then
            fail "key 不能为空、重名或超过 80 个字符。"
        let relation = has "place"
        let connector = has "from" || has "to"
        if (relation || connector) && (List.exists has ["x";"y";"x2";"y2";"points"] || (relation && connector)) then
            fail "位置关系、连接对象和显式坐标不能同时指定。"
        let content = fields.DeepClone().AsObject()
        for k in ["key";"place";"from";"to"] do content.Remove k |> ignore
        let item = create content
        let result =
            if relation then place (details fields "place") item
            elif connector then
                if not (Scene.isSegment item) then fail "只有线段和箭头能指定 from 与 to。"
                let a,b = anchor (details fields "from"),anchor (details fields "to")
                if Scene.distance a b < 0.1 then fail "两个端点重合。"
                Scene.path [|a;b|] item
            else item
        additions.Include result
        items.Add result
        if key<>"" then aliases.Add(key,result.Id)
