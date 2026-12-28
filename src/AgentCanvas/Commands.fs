namespace AgentCanvas

open System
open System.Text.Json.Nodes
open Avalonia.Media

/// Wire values are validated before any document or authorization is persisted.
module Commands =
    let fail reason = raise(CanvasError reason)

    let str (o:JsonObject) (key:string) fallback =
        match o[key] with
        | null -> fallback
        | v ->
            try v.GetValue<string>()
            with _ -> fail $"{key} 必须是字符串。"

    let number (o:JsonObject) (key:string) fallback =
        match o[key] with
        | null -> fallback
        | v ->
            match Double.TryParse(v.ToString(), Globalization.CultureInfo.InvariantCulture) with
            | true,n when Double.IsFinite n && abs n <= 1000000. -> n
            | _ -> fail $"{key} 必须是有效坐标。"

    let positive field maxValue n =
        if n<=0. || n>maxValue then fail $"{field} 应大于 0 且不超过 {maxValue}。"
        n

    let color s =
        match Color.TryParse(s:string) with
        | true,_ -> s
        | _ -> fail "颜色无效，请使用 #RRGGBB。"

    let createItem (fields:JsonObject) =
        if isNull fields then fail "图形不能为空。"
        let kind = str fields "kind" "rect"
        if kind<>"rect" then fail "未知图形类型。"
        let baseItem = Scene.rectangle (number fields "x" 0.) (number fields "y" 0.)
        { baseItem with
            W=number fields "width" baseItem.W |> positive "width" 100000.
            H=number fields "height" baseItem.H |> positive "height" 100000.
            Stroke=str fields "stroke" baseItem.Stroke |> color
            Fill=str fields "fill" baseItem.Fill |> color
            Weight=number fields "weight" 2. |> positive "weight" 64. }

    let create title (items:JsonObject array) =
        if isNull items || items.Length>2000 then fail "items 应为数组，最多 2000 项。"
        if String.IsNullOrWhiteSpace title || title.Length>80 then fail "标题应为 1 到 80 个字符。"
        { Scene.empty title with Items=Array.map createItem items }

    let validateKeys (allowed:string list) (fields:JsonObject) =
        for pair in fields do
            if not (List.contains pair.Key allowed) then fail $"不支持字段 {pair.Key}。"

    let updateItem (fields:JsonObject) (o:Item) =
        if o.Kind<>"rect" then fail "暂不支持修改此类对象。"
        validateKeys ["op";"id";"x";"y";"width";"height";"stroke";"weight";"fill"] fields
        { o with
            X=number fields "x" o.X
            Y=number fields "y" o.Y
            W=number fields "width" o.W |> positive "width" 100000.
            H=number fields "height" o.H |> positive "height" 100000.
            Stroke=str fields "stroke" o.Stroke |> color
            Fill=str fields "fill" o.Fill |> color
            Weight=number fields "weight" o.Weight |> positive "weight" 64. }

    let apply (changes:JsonObject array) (doc:Document) =
        if isNull changes || changes.Length=0 || changes.Length>2000 then fail "一次修改应提供 1 至 2000 项变更。"
        let result = ResizeArray(doc.Items)
        changes |> Array.iteri (fun i fields ->
            try
                if isNull fields then fail "变更不能为空。"
                match str fields "op" "" with
                | "add" ->
                    validateKeys ["op";"kind";"x";"y";"width";"height";"stroke";"weight";"fill"] fields
                    result.Add(createItem fields)
                | ("delete"|"update") as op ->
                    let key = str fields "id" ""
                    let index = result.FindIndex(fun o -> o.Id=key)
                    if index<0 then fail "找不到指定对象。"
                    if result[index].Locked then fail "对象已锁定。"
                    if op="delete" then
                        validateKeys ["op";"id"] fields
                        result.RemoveAt index
                    else result[index] <- updateItem fields result[index]
                | _ -> fail "操作 op 应为 add、update 或 delete。"
            with CanvasError msg -> fail $"第 {i+1} 项变更失败。{msg}")
        if result.Count>2000 then fail "画布对象过多。"
        { doc with Items=result.ToArray(); Version=doc.Version+1 }
