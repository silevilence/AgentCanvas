namespace AgentCanvas

open Avalonia
open Avalonia.Media
open Avalonia.Media.TextFormatting

module Draw =
    let brush (s:string) = SolidColorBrush(Color.Parse s)

    let tint alpha (value:string) =
        let c = Color.Parse value
        SolidColorBrush(Color.FromArgb(alpha,c.R,c.G,c.B))

    let typeface = Typeface(FontFamily("Microsoft YaHei UI, Segoe UI, sans-serif"))

    let layout (text:string) size color maxWidth =
        new TextLayout(text,typeface,size,brush color,textWrapping=TextWrapping.Wrap,maxWidth=maxWidth)

    let private hand = Typeface(FontFamily("KaiTi, STKaiti, Microsoft YaHei UI, Segoe UI, sans-serif"),weight=FontWeight.Bold)
    let private paragraph (o:Item) text width =
        if o.Handwritten then
            new TextLayout(text,hand,o.FontSize,brush o.Stroke,textWrapping=TextWrapping.Wrap,maxWidth=width)
        else layout text o.FontSize o.Stroke width

    let withText (text:string) (o:Item) =
        let text = text.Replace("\r\n","\n").TrimEnd()
        let note = o.Kind="note"
        let margin = if note then 0.8*o.FontSize else 0.15*o.FontSize
        let width = if note then max o.W (9.75*o.FontSize) else 32.*o.FontSize
        use lines = paragraph o text (width-2.*margin)
        let w = if note then width else ceil(lines.WidthIncludingTrailingWhitespace+2.*margin+1.)
        let h = max (if note then o.H else 0.) (ceil(lines.Height+2.*margin))
        { o with Text=text; W=w; H=h }

    let polygon (ctx:DrawingContext) (fill:IBrush) (pen:IPen) (points:Point array) =
        let geometry = StreamGeometry()
        do
            use g = geometry.Open()
            g.BeginFigure(points[0],true)
            for i in 1..points.Length-1 do g.LineTo points[i]
            g.EndFigure true
        ctx.DrawGeometry(fill,pen,geometry)

    let stroke (ctx:DrawingContext) (pen:Pen) (points:Point array) =
        if points.Length=1 then
            ctx.DrawEllipse(pen.Brush,null,points[0],pen.Thickness/2.,pen.Thickness/2.)
        elif points.Length>1 then
            let geometry = StreamGeometry()
            do
                use path = geometry.Open()
                path.BeginFigure(points[0],false)
                for i in 1..points.Length-1 do path.LineTo points[i]
                path.EndFigure false
            ctx.DrawGeometry(null,pen,geometry)

    let rec item (lookup:string -> Imaging.Bitmap) (ctx:DrawingContext) (o:Item) =
        if o.Angle=0. then drawItem lookup ctx o
        else
            use _rotation = ctx.PushTransform(Scene.rotation o)
            drawItem lookup ctx o

    and private drawItem lookup (ctx:DrawingContext) (o:Item) =
        let pen = Pen(brush o.Stroke, o.Weight, lineCap=PenLineCap.Round, lineJoin=PenLineJoin.Round)
        let fill,r = brush o.Fill,Scene.bounds o
        let pt u v = Point(o.X+u*o.W,o.Y+v*o.H)
        let poly pairs = pairs |> Array.map (fun (u,v) -> pt u v) |> polygon ctx fill pen
        match o.Kind with
        | "grid" -> Puzzle.draw ctx o
        | "high" -> ctx.DrawRectangle(tint 95uy o.Stroke,null,r,3.,3.)
        | "num" ->
            ctx.DrawEllipse(Brushes.White,null,r)
            ctx.DrawEllipse(tint 44uy o.Stroke,null,r)
            let font = min o.W o.H * (if o.Text.Length<3 then 0.56 else 1.35/float o.Text.Length)
            use number = layout o.Text font o.Stroke (o.W*1.05)
            number.Draw(ctx,Point(r.Center.X-number.Width/2.,r.Center.Y-number.Height/2.))
        | "image" -> ctx.DrawImage(lookup o.Asset,r)
        | "group" -> Array.iter (item lookup ctx) o.Children
        | "pen" -> stroke ctx pen (Scene.vertices o)
        | "line" | "arrow" | "both" ->
            for points in Scene.trails o do
                for i in 1..points.Length-1 do ctx.DrawLine(pen,points[i-1],points[i])
        | "text" | "note" ->
            let note = o.Kind="note"
            if note then
                polygon ctx fill null [|pt 0. 0.;pt 1. 0.;pt 1. 0.82;pt 0.92 1.;pt 0. 1.|]
                polygon ctx (brush "#2F583900") null [|pt 1. 0.82;pt 0.92 0.82;pt 0.92 1.|]
                ctx.DrawRectangle(brush "#779B8352",null,Rect(pt 0.34 -0.05,pt 0.66 0.08))
            let margin = (if note then 0.8 else 0.15)*o.FontSize
            use lines = paragraph o o.Text (max 1. (o.W-2.*margin))
            lines.Draw(ctx,Point(o.X+margin,o.Y+margin))
        | "circle" -> ctx.DrawEllipse(fill,pen,r)
        | "diamond" -> poly [|0.,0.5;0.5,0.;1.,0.5;0.5,1.|]
        | "tri" -> poly [|0.,1.;0.5,0.;1.,1.|]
        | "hex" -> poly [|0.,0.5;0.25,0.;0.75,0.;1.,0.5;0.75,1.;0.25,1.|]
        | "star" ->
            poly [| for i in 0..9 do
                       let a = float i * System.Math.PI/5.
                       let radius = if i%2=0 then 0.5 else 0.23
                       0.5+sin a*radius,0.5-cos a*radius |]
        | "chat" -> poly [|0.,0.;1.,0.;1.,0.75;0.4,0.75;0.12,1.;0.12,0.75;0.,0.75|]
        | "cylinder" | "cloud" ->
            let geometry = StreamGeometry()
            do
                use g = geometry.Open()
                if o.Kind="cylinder" then
                    g.BeginFigure(pt 0. 0.15,true)
                    g.CubicBezierTo(pt 0. -0.04,pt 1. -0.04,pt 1. 0.15)
                    g.LineTo(pt 1. 0.85)
                    g.CubicBezierTo(pt 1. 1.04,pt 0. 1.04,pt 0. 0.85)
                    g.EndFigure true
                    for v in [0.15;0.5] do
                        g.BeginFigure(pt 0. v,false)
                        g.CubicBezierTo(pt 0. (v+0.19),pt 1. (v+0.19),pt 1. v)
                        g.EndFigure false
                else
                    g.BeginFigure(pt 0.21 1.,true)
                    g.CubicBezierTo(pt -0.05 1.,pt -0.09 0.42,pt 0.2 0.4)
                    g.CubicBezierTo(pt 0.24 -0.08,pt 0.68 -0.16,pt 0.78 0.31)
                    g.CubicBezierTo(pt 1.05 0.3,pt 1.1 1.,pt 0.8 1.)
                    g.EndFigure true
            ctx.DrawGeometry(fill,pen,geometry)
        | _ ->
            let radius = min 12. (max 2. (min o.W o.H*0.14))
            ctx.DrawRectangle(fill,pen,r,radius,radius)
