namespace AgentCanvas

open Avalonia
open Avalonia.Controls
open Avalonia.Media

module Icons =
    let private path = function
        | "select" -> "M4 3l16 9-7 1.5L10 21z"
        | "hand" -> "M7 12V5a1.7 1.7 0 0 1 3.4 0v6-8a1.7 1.7 0 0 1 3.4 0v8-6a1.7 1.7 0 0 1 3.4 0v7-4a1.7 1.7 0 0 1 3.4 0v6q0 8-7 8h-1q-4 0-6-3l-4-6q-1-3 2-2l3 3"
        | "rect" -> "M5 4h14q2 0 2 2v12q0 2-2 2H5q-2 0-2-2V6q0-2 2-2z"
        | "circle" -> "M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Z"
        | "diamond" -> "M12 2L22 12 12 22 2 12Z"
        | "tri" -> "M12 3L22 20H2Z"
        | "line" -> "M4 20L20 4"
        | "arrow" -> "M4 20L20 4M8 4h12v12"
        | "right" -> "M2 12h20l-6-6m6 6-6 6"
        | "both" -> "M2 12h20m-6-6 6 6-6 6M8 6l-6 6 6 6"
        | "star" -> "M12 2l3.1 6.4 7 1-5 5 1.2 7-6.3-3.3-6.3 3.3 1.2-7-5-5 7-1z"
        | "hex" -> "M7 3h10l5 9-5 9H7l-5-9Z"
        | "cloud" -> "M7 18H6a4 4 0 0 1-1-8 7 7 0 0 1 13-1 4.5 4.5 0 0 1 0 9Z"
        | "chat" -> "M4 4h16q2 0 2 2v9q0 2-2 2H10l-6 4v-4q-2 0-2-2V6q0-2 2-2Z"
        | "cylinder" -> "M4 6a8 3 0 1 0 16 0 8 3 0 1 0-16 0v12a8 3 0 1 0 16 0V6M4 12a8 3 0 0 0 16 0"
        | "pen" -> "M3 21l1-5L17 3q1-1 2 0l2 2q1 1 0 2L8 20zM14 6l4 4"
        | "text" -> "M4 7V4h16v3M12 4v16M8 20h8"
        | "high" -> "M5 12l10-10 7 7-10 10-3-1-3-3zM6 15l-4 4 3 3 4-4M14 22h8"
        | "num" -> "M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0M10 9l2-2v10M10 17h4"
        | "grid" -> "M3 3h18v18H3ZM9 3v18M15 3v18M3 9h18M3 15h18"
        | "image" -> "M5 3h14q2 0 2 2v14q0 2-2 2H5q-2 0-2-2V5q0-2 2-2ZM3 17l6-5 4 4 3-3 5 5M16 8a1.5 1.5 0 1 1-3 0 1.5 1.5 0 1 1 3 0"
        | "note" -> "M4 3h16v12l-5 6H4ZM14 21v-7h6"
        | "copy" -> "M10 8h9q2 0 2 2v9q0 2-2 2h-9q-2 0-2-2v-9q0-2 2-2ZM4 16q-1 0-1-2V5q0-2 2-2h9q2 0 2 1"
        | "share" -> "M10 13q3 3 6 0l4-4a4.2 4.2 0 0 0-6-6l-3 3M14 11q-3-3-6 0l-4 4a4.2 4.2 0 0 0 6 6l3-3"
        | "spark" -> "M10 4Q11 12 19 13Q11 14 10 22Q9 14 1 13Q9 12 10 4ZM19 1v6M16 4h6"
        | "down" -> "M6 9l6 6 6-6"
        | "side" -> "M3 4h18v16H3ZM9 4v16"
        | "search" -> "M17 10a7 7 0 1 1-14 0 7 7 0 1 1 14 0M15 15l6 6"
        | "upload" -> "M12 16V3m-5 5 5-5 5 5M3 15v5h18v-5"
        | "more" -> "M4 12h.1M12 12h.1M20 12h.1"
        | "undo" -> "M9 5L3 11l6 6M3 11h11q7 0 7 8"
        | "redo" -> "M15 5l6 6-6 6M21 11H10q-7 0-7 8"
        | "minus" -> "M5 12h14"
        | "plus" -> "M5 12h14M12 5v14"
        | "fit" -> "M3 9V4h5M16 4h5v5M21 15v5h-5M8 20H3v-5"
        | "x" -> "M5 5l14 14M5 19L19 5"
        | "trash" -> "M3 6h18M9 6V3h6v3M6 6l1 15h10l1-15M10 10v7m4 0v7"
        | "ok" -> "M4 12l5 5 11-11"
        | "group" -> "M2 2h13v13H2zM9 9h13v13H9z"
        | "lock" -> "M5 10h14v11H5ZM8 10V7a4 4 0 0 1 8 0v3"
        | "eye" -> "M2 12Q12-4 22 12Q12 28 2 12ZM15 12a3 3 0 1 1-6 0 3 3 0 1 1 6 0"
        | "help" -> "M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0ZM9 9q0-3 3-3t3 3q0 2-3 4v1M12 17v.5"
        | "save" -> "M5 3h14v18l-7-5-7 5zM9 9h6m-3-3v6"
        | "download" -> "M12 3v12m-5-5 5 5 5-5M3 16v5h18v-5"
        | "up" -> "M5 11l7-7 7 7M12 4v16"
        | "back" -> "M5 13l7 7 7-7M12 20V4"
        | "logo" -> "M1 6L12 1 23 6 12 12Z M1 10L12 15 23 10V13L12 18 1 13Z M1 16L12 21 23 16V19L12 24 1 19Z"
        | "paint" -> "M2 13L11 4 20 13 11 22Z M5 2L11 8 M2 13H20 M22 16Q18 21 22 22Q25 21 22 16"
        | _ -> "M6 12h12"

    let private cache = System.Collections.Generic.Dictionary<string,StreamGeometry>()
    let geometry name =
        match cache.TryGetValue name with
        | true,g -> g
        | _ ->
            let g = StreamGeometry.Parse(path name)
            cache.Add(name,g)
            g

type Glyph(name,color,size) =
    inherit Control(Width=size,Height=size,IsHitTestVisible=false)
    override _.Render ctx =
        let ink = Draw.brush color
        let fill = if name="select" || name="logo" then ink else null
        let weight = if name="more" then 3.8 elif name="logo" then 0.6 else 1.7
        let pen = Pen(ink,weight,lineCap=PenLineCap.Round,lineJoin=PenLineJoin.Round)
        use _scale = ctx.PushTransform(Matrix.CreateScale(size/24.,size/24.))
        ctx.DrawGeometry(fill,pen,Icons.geometry name)
