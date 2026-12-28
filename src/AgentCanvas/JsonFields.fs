namespace AgentCanvas

open System
open System.Text.Json.Nodes
open Avalonia.Media

/// Wire values are validated before any document or authorization is persisted.
module internal JsonFields =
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
        | v when v.GetValueKind()<>Text.Json.JsonValueKind.Number -> fail $"{key} 必须是数字。"
        | v ->
            match Double.TryParse(v.ToString(), Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture) with
            | true,n when Double.IsFinite n && abs n <= 1000000. -> n
            | _ -> fail $"{key} 必须是有效坐标。"

    let positive field maxValue n =
        if n<=0. || n>maxValue then fail $"{field} 应大于 0 且不超过 {maxValue}。"
        n

    let color s =
        match Color.TryParse(s:string) with
        | true,_ -> s
        | _ -> fail "颜色无效，请使用 #RRGGBB。"

    let validateKeys (allowed:string list) (fields:JsonObject) =
        for pair in fields do
            if not (List.contains pair.Key allowed) then fail $"不支持字段 {pair.Key}。"
