namespace AgentCanvas

open System
open Avalonia
open Avalonia.Media

/// Coordinates are relative to an item's top left, in canvas units.
type Vertex = { U: float; V: float }

exception CanvasError of string
type Cell = { Value:string; Fill:string; Emphasis:bool }

type Item =
    { Id: string
      Kind: string
      X: float
      Y: float
      W: float
      H: float
      Angle: float
      Stroke: string
      Fill: string
      Weight: float
      Text: string
      FontSize: float
      Handwritten: bool
      Points: Vertex array
      Children: Item array
      Rows: int
      Columns: int
      Labels: bool
      Cells: Cell array
      SourceW: int
      SourceH: int
      Asset: string
      Locked: bool
      Background: bool }

type Document =
    { Id: string
      Title: string
      Version: int
      Items: Item array }

module Scene =
    let id () = Guid.NewGuid().ToString("N")
    let empty title = { Id = id(); Title = title; Version = 1; Items = [||] }
    let rectangle x y =
        { Id = id(); Kind = "rect"; X = x; Y = y; W = 128.; H = 80.; Angle=0.
          Stroke = "#292A3A"; Fill = "#FFFFFF"; Weight = 2.; Text=""; FontSize=22.; Points = [||]; Children=[||]
          Rows=0; Columns=0; Labels=false; Cells=[||]; Handwritten=false
          Asset=""; SourceW=0; SourceH=0; Locked=false; Background=false }
    let bounds (o:Item) = Rect(o.X,o.Y,o.W,o.H)
    let rotation (o:Item) = Matrix.CreateRotation(o.Angle,(bounds o).Center)
    let visualBounds (o:Item) =
        if o.Angle=0. then bounds o else (bounds o).TransformToAABB(rotation o)
    let local (o:Item) p =
        if o.Angle=0. then p else Matrix.CreateRotation(-o.Angle,(bounds o).Center).Transform(p:Point)
    let rec move dx dy (o:Item) =
        { o with X=o.X+dx; Y=o.Y+dy; Children=Array.map (move dx dy) o.Children }

    let rec clone (o:Item) =
        {o with Id=id(); Children=Array.map clone o.Children}

    let duplicate (doc:Document) =
        let title = doc.Title.Substring(0,min 74 doc.Title.Length) + " · 副本"
        {empty title with Items=Array.map clone doc.Items}

    let rec depth (o:Item) =
        if o.Children.Length=0 then 1 else 1 + (o.Children |> Array.map depth |> Array.max)

    let group (items:Item array) =
        let r = items |> Array.map visualBounds |> Array.reduce (fun a b -> a.Union b)
        { rectangle r.X r.Y with
            Kind="group"; W=max 1. r.Width; H=max 1. r.Height; Weight=0.; Children=items }

    let rec leaves f (o:Item) =
        if o.Children.Length=0 then f o else {o with Children=Array.map (leaves f) o.Children}

    let at (p:Point) (o:Item) = move (p.X-o.X) (p.Y-o.Y) o
    let centered (p:Point) (o:Item) = at (Point(p.X-o.W/2.,p.Y-o.H/2.)) o
    let hasText (o:Item) = o.Kind="text" || o.Kind="note"
    let isSegment (o:Item) = o.Kind="arrow" || o.Kind="line" || o.Kind="both"

    let vertices (o:Item) = o.Points |> Array.map (fun v -> Point(o.X+v.U,o.Y+v.V))

    let path (points:Point array) (o:Item) =
        let xs,ys = points |> Array.map (fun p -> p.X,p.Y) |> Array.unzip
        let x,y = Array.min xs,Array.min ys
        { o with X=x; Y=y; W=Array.max xs-x; H=Array.max ys-y
                 Points=points |> Array.map (fun p -> { U=p.X-x; V=p.Y-y }) }

    let rec nextNumber (items:Item array) =
        items
        |> Array.fold (fun next item ->
            match item.Kind, Int32.TryParse item.Text with
            | "num",(true,value) when value<100000 -> max next (value+1)
            | "group",_ -> max next (nextNumber item.Children)
            | _ -> next) 1

    let shape kind =
        let o = { rectangle 0. 0. with Kind=kind }
        if kind="num" then { o with W=40.; H=40.; Stroke="#6949ED"; Weight=0. }
        elif kind="high" then { o with W=147.; H=32.; Stroke="#FFD333"; Weight=0. }
        elif kind="note" then { o with W=195.; H=110.; Fill="#FFF1A8"; FontSize=20.; Handwritten=true }
        elif isSegment o then
            path [| Point(0.,60.);Point(124.,0.) |] o
        elif kind="star" || kind="diamond" then { o with W=98.; H=98. }
        else o

    let handles (o:Item) =
        if isSegment o then vertices o
        else
            let r = bounds o
            let corners = [|r.TopLeft;r.TopRight;r.BottomRight;r.BottomLeft|]
            if o.Angle=0. then corners else corners |> Array.map (rotation o).Transform

    let distance (a:Point) (b:Point) = Vector(a.X-b.X,a.Y-b.Y).Length

    let rec resize (r:Rect) (o:Item) =
        let sx = if o.W=0. then 1. else r.Width/o.W
        let sy = if o.H=0. then 1. else r.Height/o.H
        let child (c:Item) =
            let rect = Rect(r.X+(c.X-o.X)*sx,r.Y+(c.Y-o.Y)*sy,c.W*sx,c.H*sy)
            resize rect { c with Weight=c.Weight*min sx sy }
        { o with X=r.X; Y=r.Y; W=r.Width; H=r.Height
                 Children=Array.map child o.Children
                 FontSize=(if hasText o then o.FontSize*min sx sy else o.FontSize)
                 Points=Array.map (fun v -> { U=v.U*sx; V=v.V*sy }) o.Points }

    let fixedRatio (o:Item) = hasText o || List.contains o.Kind ["group";"image";"num";"grid"]

    let adjust proportional index (p:Point) (o:Item) =
        if isSegment o then
            let ends = vertices o
            let tooClose i = i>=0 && i<ends.Length && distance p ends[i]<3.
            if tooClose (index-1) || tooClose (index+1) then o
            else
                ends[index] <- p
                path ends o
        else
            let anchor = (handles o)[(index + 2) % 4]
            // Work in the object's axes while keeping the opposite world-space corner fixed.
            let p = Matrix.CreateRotation(-o.Angle,anchor).Transform p
            let left,top = index=0 || index=3,index<2
            let w = max 6. (if left then anchor.X-p.X else p.X-anchor.X)
            let h = max 6. (if top then anchor.Y-p.Y else p.Y-anchor.Y)
            let w,h =
                if hasText o then
                    let k = min (240./o.FontSize) (max (6./o.FontSize) (max (w/o.W) (h/o.H)))
                    o.W*k,o.H*k
                elif (fixedRatio o || proportional) && o.W>0. && o.H>0. then
                    let k = min (100000./max o.W o.H) (max (w/o.W) (h/o.H))
                    o.W*k,o.H*k
                else w,h
            let x = if left then anchor.X-w else anchor.X
            let y = if top then anchor.Y-h else anchor.Y
            let center = Matrix.CreateRotation(o.Angle,anchor).Transform(Point(x+w/2.,y+h/2.))
            resize (Rect(center.X-w/2.,center.Y-h/2.,w,h)) o

    // Pull like anchors together. A side may also align with the opposite side.
    // Threshold and guides stay a fixed size on screen, independent of zoom.
    let snap zoom (area:Rect) (others:Item array) (delta:Vector) =
        let axis (range:Rect -> float*float) distance =
            let first,last = range area
            let mutable best = 6./zoom
            let mutable guide = None
            let consider a b =
                let correction = b - a - distance
                if abs correction < abs best then
                    best <- correction
                    guide <- Some b
            for item in others |> Array.filter (fun o -> not o.Locked) do
                let low,high = visualBounds item |> range
                consider first low
                consider last high
                consider ((first+last)/2.) ((low+high)/2.)
                consider last low
                consider first high
            match guide with
            | Some _ -> distance+best,guide
            | None -> distance,None
        let x,v = axis (fun r -> r.Left,r.Right) delta.X
        let y,h = axis (fun r -> r.Top,r.Bottom) delta.Y
        Vector(x,y),(v,h)

    let near tolerance (p:Point) (a:Point) (b:Point) =
        let dx,dy = b.X-a.X,b.Y-a.Y
        let t = ((p.X-a.X)*dx+(p.Y-a.Y)*dy)/max 0.000001 (dx*dx+dy*dy) |> max 0. |> min 1.
        distance p (Point(a.X+t*dx,a.Y+t*dy)) <= tolerance

    let arrowHead (tip:Point) (tail:Point) weight =
        let a = atan2 (tip.Y-tail.Y) (tip.X-tail.X)
        let len = min (distance tip tail * 0.55) (10. + 2.*weight)
        let side angle = Point(tip.X-len*cos angle,tip.Y-len*sin angle)
        [| side (a-0.5); tip; side (a+0.5) |]

    let trails (o:Item) = seq {
        let points = vertices o
        let head i step =
            let mutable j = i+step
            while j+step>=0 && j+step<points.Length && distance points[i] points[j] < 20.+4.*o.Weight do
                j <- j+step
            arrowHead points[i] points[j] o.Weight
        yield points
        if o.Kind="arrow" || o.Kind="both" then
            yield head (points.Length-1) -1
        if o.Kind="both" then yield head 0 1
    }

    let rec hit zoom (p:Point) (o:Item) =
        let p = local o p
        let t = 5./zoom+o.Weight/2.
        let r = bounds o
        if o.Kind="group" then Array.exists (hit zoom p) o.Children
        elif o.Points.Length>0 then
            trails o |> Seq.exists (fun ps ->
                if ps.Length=1 then distance p ps[0]<=t
                else ps |> Array.pairwise |> Array.exists (fun (a,b) -> near t p a b))
        elif not ((r.Inflate t).Contains p) then false
        else
            let x,y = abs(p.X-r.Center.X),abs(p.Y-r.Center.Y)
            let includes margin =
                let a,b = r.Width/2.+margin,r.Height/2.+margin
                if a<=0. || b<=0. then false
                elif o.Kind="circle" || o.Kind="num" then (x/a)**2. + (y/b)**2. <= 1.
                elif o.Kind="diamond" then x/a + y/b <= 1.
                else x<=a && y<=b
            includes t && (hasText o || (Color.Parse o.Fill).A>0uy || not(includes -t))

    let rec inkBounds (o:Item) : Rect =
        let r = visualBounds o
        if o.Kind="group" then
            o.Children |> Array.map inkBounds |> Array.reduce (fun a b -> a.Union b)
        else
            let visual =
                if o.Kind="note" then Rect(o.X,o.Y-o.H*0.05,o.W,o.H*1.05).TransformToAABB(rotation o)
                elif isSegment o then
                    trails o |> Seq.concat |> Seq.fold (fun (area:Rect) p -> area.Union(Rect(p,Size(0.001,0.001)))) r
                else r
            visual.Inflate(o.Weight/2.)

/// One immutable scene per completed gesture. Panning and selection never enter history.
type History() =
    let mutable past : Item array list = []
    let mutable future : Item array list = []

    member _.Record items =
        past <- items :: (past |> List.truncate 79)
        future <- []

    member _.Step(redo,current) =
        match redo,past,future with
        | false,h::rest,_ ->
            past <- rest
            future <- current::future
            Some h
        | true,_,h::rest ->
            future <- rest
            past <- current::past
            Some h
        | _ -> None

    member _.CanUndo = not past.IsEmpty
    member _.CanRedo = not future.IsEmpty
