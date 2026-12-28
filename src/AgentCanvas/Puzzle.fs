namespace AgentCanvas

open System
open Avalonia
open Avalonia.Media
open Avalonia.Media.TextFormatting

module Puzzle =
    let fills = [|"#EFF3F8";"#D6F5ED";"#00786D";"#FFEAA8";"#EAE2FF";"#FFE0DF";"#DCEBFF";"#FFFFFF"|]
    let emptyCell = {Value="";Fill=fills[0];Emphasis=false}
    let private face = Typeface(FontFamily("Microsoft YaHei UI, Segoe UI, sans-serif"),weight=FontWeight.SemiBold)
    let private fail reason = raise(CanvasError reason)
    let private gutter labels = if labels then 0.5 else 0.
    let pitch (o:Item) = o.H/(float o.Rows + gutter o.Labels)
    let private captionWidth = 4.6
    let private ink value = SolidColorBrush(Color.Parse(value:string))
    let private captionLayout (o:Item) =
        let d = pitch o
        let mutable ratio = 0.34
        let rec make () =
            let text = new TextLayout(o.Text,face,d*ratio,ink "#17304E", textWrapping=TextWrapping.Wrap,
                                      maxWidth=d*(captionWidth-0.8))
            if text.Height<=o.H-0.36*d then text
            else
                text.Dispose()
                if ratio<0.2 then fail "说明放不下，请缩短文字或增加行数。"
                ratio <- ratio-0.025
                make()
        make()

    let describe (text:string) labels (o:Item) =
        let d = pitch o
        let value = text.Replace("\r\n","\n").Trim()
        if value.Length>256 then fail "说明最多 256 个字符。"
        let extra = if value="" then 0. else captionWidth
        let width = (float o.Columns+gutter labels+extra)*d
        let height = (float o.Rows+gutter labels)*d
        let result = {o with Text=value;Labels=labels;W=width;H=height}
        if value<>"" then
            use _check = captionLayout result
            ()
        result

    let create rows cols labels caption d =
        if rows<1 || cols<1 || rows>40 || cols>40 then fail "行数和列数应为 1 到 40 之间的整数。"
        if not(Double.IsFinite d) || d<=0. then fail "格子尺寸无效。"
        { Scene.shape "grid" with
            Weight=0.; Rows=rows; Columns=cols; Labels=false; H=float rows*d
            Cells=Array.create (rows*cols) emptyCell }
        |> describe caption labels

    let index (o:Item) row col =
        if row<1 || row>o.Rows || col<1 || col>o.Columns then
            fail $"格子越界。行应在 1 到 {o.Rows} 之间，列应在 1 到 {o.Columns} 之间。"
        (row-1)*o.Columns+col-1

    let validateCell (cell:Cell) =
        if isNull cell.Value || cell.Value.Length>8 || cell.Value.Contains('\n') || cell.Value.Contains('\r') then
            fail "单格限一行，最多 8 个字符，长文字请写在说明里。"
        if isNull cell.Fill || not (Color.TryParse cell.Fill |> fst) then fail "底色无效。"

    let change row col (cell:Cell) (o:Item) =
        let i = index o row col
        validateCell cell
        {o with Cells=Array.updateAt i cell o.Cells}

    let cellAt (p:Point) (o:Item) =
        let d = pitch o
        let n num = int (floor (num/d-gutter o.Labels))+1
        let row,col = n (p.Y-o.Y),n (p.X-o.X)
        if row>=1 && col>=1 && row<=o.Rows && col<=o.Columns then Some(row,col)
        else None

    let rect (o:Item) row col =
        let d = pitch o
        let pos n = (float (n-1)+gutter o.Labels)*d
        Rect(o.X+pos col,o.Y+pos row,d,d)

    let private centered (ctx:DrawingContext) value color font (area:Rect) =
        use text = new TextLayout(value,face,font,ink color,textAlignment=TextAlignment.Center,
                                  textWrapping=TextWrapping.Wrap,maxWidth=area.Width)
        use _clip = ctx.PushClip(area)
        text.Draw(ctx,Point(area.X,area.Center.Y-text.Height/2.))

    let draw (ctx:DrawingContext) (o:Item) =
        let d = pitch o
        let area = Scene.bounds o
        ctx.DrawRectangle(Brushes.White,null,area,d*0.08,d*0.08)
        let label i r = centered ctx (string i) "#64758F" (d*0.225) r
        if o.Labels then
            for i in 1..o.Rows do label i (Rect(o.X,(rect o i 1).Y,0.5*d,d))
            for j in 1..o.Columns do label j (Rect((rect o 1 j).X,o.Y,d,0.5*d))
        for i in 1..o.Rows do
            for j in 1..o.Columns do
                let c = o.Cells[index o i j]
                let cell = (rect o i j).Deflate(d*0.035)
                let fill = ink c.Fill
                let edge = if c.Emphasis then Pen(ink "#00AB99",d*0.045) else null
                ctx.DrawRectangle(fill,edge,cell,d*0.105,d*0.105)
                if c.Value<>"" then
                    let rgb = fill.Color
                    let dark = int rgb.R * 299 + int rgb.G * 587 + int rgb.B * 114 < 146000
                    let size =
                        match c.Value.Length with
                        | 1 | 2 -> 0.42
                        | 3 | 4 -> 0.26
                        | _ -> 0.19
                    centered ctx c.Value (if dark then "#FFFFFF" else "#18314E") (d*size) (cell.Deflate(0.025*d))
        if o.Text<>"" then
            use message = captionLayout o
            let x = area.Right-captionWidth*d
            ctx.DrawRectangle(ink "#F5F8FC",null,Rect(x+0.23*d,o.Y+0.06*d,(captionWidth-0.3)*d,o.H-0.12*d),d*0.13,d*0.13)
            message.Draw(ctx,Point(x+0.5*d,area.Center.Y-message.Height/2.))
