namespace AgentCanvas

open Avalonia
open Avalonia.Controls
open Avalonia.Input
open Avalonia.Media

type private Gesture =
    | Placing of Item
    | Moving of Point * Item
    | Pan of Point * Vector

type Board(getDoc:unit -> Document, commit:Item array -> unit, refresh:unit -> unit, isReadOnly:unit -> bool) as this =
    inherit Control(Name="Board", Focusable=true, ClipToBounds=true)

    let mutable selection : string option = None
    let mutable gesture = None
    let mutable cursor = Point()
    let mutable zoom = 1.
    let mutable pan = Vector.Zero
    let mutable space = false
    let world (p:Point) = Point((p.X-pan.X)/zoom,(p.Y-pan.Y)/zoom)
    let dot = Draw.brush "#D6D8E4"
    let bg = Draw.brush "#FAFAFD"
    let border = Pen(Draw.brush "#6746E9",1.5)
    let visible (p:Point) = Rect(this.Bounds.Size).Contains(this.OnScreen p)
    let positioned (p:Point) (o:Item) = { o with X=p.X-o.W/2.; Y=p.Y-o.H/2. }
    let offset (p:Point) (o:Item) = Scene.move (cursor.X-p.X) (cursor.Y-p.Y) o
    let stop () =
        gesture <- None
        this.InvalidateVisual()
    let select value =
        selection <- value
        this.InvalidateVisual()
        refresh()
    let add o =
        commit (Array.append (getDoc()).Items [|o|])
        select (Some o.Id)

    member _.Reset() =
        stop()
        select None

    member _.Zoom = zoom
    member _.OnScreen(p:Point) : Point = Point(p.X*zoom+pan.X,p.Y*zoom+pan.Y)
    member _.ZoomAt(value:float,center:Point) =
        if gesture.IsNone then
            let anchor = world center
            zoom <- System.Math.Clamp(value,0.005,12.)
            pan <- Vector(center.X-anchor.X*zoom,center.Y-anchor.Y*zoom)
            this.InvalidateVisual()
            refresh()

    member _.Fit() =
        let items = (getDoc()).Items
        if Array.isEmpty items then
            zoom <- 1.
            pan <- Vector.Zero
        else
            let area = Rendering.extent items
            let size = this.Bounds.Size
            zoom <- min ((size.Width-90.)/area.Width) ((size.Height-200.)/area.Height)
                    |> min 1.4 |> max 0.005
            pan <- Vector(size.Width/2.-area.Center.X*zoom,size.Height/2.-area.Center.Y*zoom)
        this.InvalidateVisual()
        refresh()

    member _.BeginPlace(o:Item,e:PointerPressedEventArgs) =
        this.Focus() |> ignore
        cursor <- world (e.GetPosition this)
        if not (isReadOnly()) then gesture <- Some(Placing o)
        e.Pointer.Capture this
        e.Handled <- true

    member _.Delete() =
        match selection with
        | Some id when not (isReadOnly()) ->
            commit ((getDoc()).Items |> Array.filter (fun o -> o.Id<>id))
            select None
        | _ -> ()

    override _.OnPointerPressed e =
        let pointer = e.GetCurrentPoint this
        if space || pointer.Properties.IsMiddleButtonPressed then
            gesture <- Some(Pan(pointer.Position,pan))
            e.Pointer.Capture this
            e.Handled <- true
        elif pointer.Properties.IsLeftButtonPressed then
            this.Focus() |> ignore
            let p = world pointer.Position
            cursor <- p
            match (getDoc()).Items |> Array.tryFindBack (fun o -> (Scene.bounds o).Contains p) with
            | Some o ->
                select (Some o.Id)
                if not (isReadOnly()) then gesture <- Some(Moving(p,o))
                e.Pointer.Capture this
            | None -> select None
            e.Handled <- true

    override _.OnPointerMoved e =
        if gesture.IsSome then
            let p = e.GetPosition this
            cursor <- world p
            match gesture with
            | Some(Pan(start,origin)) -> pan <- origin + Vector(p.X-start.X,p.Y-start.Y)
            | _ -> ()
            this.InvalidateVisual()

    override _.OnPointerWheelChanged e =
        this.ZoomAt(zoom * (1.2 ** e.Delta.Y),e.GetPosition this)
        e.Handled <- true

    override _.OnPointerReleased e =
        cursor <- world (e.GetPosition this)
        let active = gesture
        stop()
        e.Pointer.Capture null
        match active with
        | Some(Placing o) when visible cursor -> add (positioned cursor o)
        | Some(Moving(p,o)) when cursor<>p ->
            commit ((getDoc()).Items |> Array.map (fun a -> if a.Id=o.Id then offset p o else a))
        | _ -> ()

    override _.OnPointerCaptureLost _ = stop()

    override _.OnKeyUp e =
        if e.Key=Key.Space then space <- false

    override _.OnLostFocus e =
        space <- false
        base.OnLostFocus e

    override _.OnKeyDown e =
        match e.Key with
        | Key.Space -> space <- true
        | Key.F -> this.Fit()
        | Key.Escape -> this.Reset()
        | Key.Delete | Key.Back -> this.Delete()
        | _ -> ()

    override _.Render ctx =
        let size = this.Bounds.Size
        ctx.DrawRectangle(bg,null,Rect(size))
        for x in pan.X % 20. .. 20. .. size.Width do
            for y in pan.Y % 20. .. 20. .. size.Height do
                ctx.DrawEllipse(dot,null,Point(x,y),0.9,0.9)
        use _view = ctx.PushTransform(Matrix.CreateScale(zoom,zoom) * Matrix.CreateTranslation(pan))
        for a in (getDoc()).Items do
            let o =
                match gesture with
                | Some(Moving(p,t)) when t.Id=a.Id -> offset p t
                | _ -> a
            Draw.item ctx o
            if Some o.Id=selection then
                ctx.DrawRectangle(null,border,(Scene.bounds o).Inflate 4.)
        match gesture with
        | Some(Placing o) when visible cursor -> Draw.item ctx (positioned cursor o)
        | _ -> ()
