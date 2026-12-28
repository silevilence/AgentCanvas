namespace AgentCanvas

open Avalonia
open Avalonia.Controls
open Avalonia.Input
open Avalonia.Media

type private Gesture =
    | Placing of Point * Item
    | Drawing of Point * Item
    | Inking of ResizeArray<Point>
    | Moving of Point
    | Marquee of Point * Set<string>
    | Sizing of Item * int * Point
    | Pan of Point * Vector

type Board(lookup:string -> Imaging.Bitmap, getDoc:unit -> Document, commit:Item array -> unit, refresh:unit -> unit, isReadOnly:unit -> bool) as this =
    inherit Control(Name="Board", Focusable=true, ClipToBounds=true)

    static let hand = lazy(new Cursor(StandardCursorType.Hand))
    static let cross = lazy(new Cursor(StandardCursorType.Cross))
    let mutable selection = Set.empty<string>
    let mutable tool = "select"
    let mutable proportional = false
    let mutable brushStyle = Scene.shape "rect"
    let mutable styles = Map.empty<string*int,Item>
    let mutable gesture = None
    let mutable editing = false
    let mutable activeCell = "",1,1
    let cellFor (o:Item) =
        let id,r,c = activeCell
        if id=o.Id && r<=o.Rows && c<=o.Columns then r,c else 1,1
    let mutable waiting : System.Threading.Tasks.TaskCompletionSource<unit> option = None
    let signal () =
        if not editing && gesture.IsNone then
            waiting |> Option.iter (fun ready -> ready.TrySetResult() |> ignore)
            waiting <- None
    let mutable cursor = Point()
    let mutable delta = Vector.Zero
    let mutable guides : float option * float option = None,None
    let mutable zoom = 1.
    let mutable pan = Vector.Zero
    let mutable space = false
    let world (p:Point) = Point((p.X-pan.X)/zoom,(p.Y-pan.Y)/zoom)
    let dot = Draw.brush "#D6D8E4"
    let bg = Draw.brush "#FAFAFD"
    let purple = Draw.brush "#6746E9"
    let visible (p:Point) = Rect(this.Bounds.Size).Contains(this.OnScreen p)
    // Keep annotations readable at fit-to-screen scale. Explicit agent
    // coordinates, imported templates and existing objects are never rescaled.
    let baseScale () =
        match (getDoc()).Items |> Array.tryFind _.Background with
        | None -> 0
        | Some b ->
            let fit = min (1./zoom) (max (b.W/1280.) (b.H/720.))
            int (System.Math.Round fit) |> max 1 |> min 4
    let prepare (o:Item) =
        let scale = baseScale()
        let o =
            if scale>0 && List.contains o.Kind ["rect";"circle";"diamond"] then
                {o with Fill="#00000000"; Stroke="#EF525E"; Weight=3.}
            elif o.Kind="pen" then {o with Weight=3.;Stroke="#6345EC"}
            else o
        if scale<=1 then o
        else
            let k = float scale
            Scene.resize (Rect(o.X,o.Y,o.W*k,o.H*k)) {o with Weight=o.Weight*k}
    let selected (o:Item) = selection.Contains o.Id
    let translate (start:Point) (mods:KeyModifiers) =
        let d = Vector(cursor.X-start.X,cursor.Y-start.Y)
        let offset,lines =
            if mods.HasFlag KeyModifiers.Alt || d.Length*zoom<1. then d,(None,None)
            else
                let group,others = (getDoc()).Items |> Array.partition selected
                let area = group |> Array.map Scene.visualBounds |> Array.reduce (fun a b -> a.Union b)
                Scene.snap zoom area others d
        delta <- offset
        guides <- lines
    let preview (o:Item) =
        match gesture with
        | Some(Moving _) when selected o -> Scene.move delta.X delta.Y o
        | Some(Sizing(t,i,start)) when t.Id=o.Id && Scene.distance start cursor * zoom>=1. ->
            Scene.adjust proportional i cursor o
        | _ -> o
    let drawn (p:Point) (o:Item) =
        if Scene.distance p cursor * zoom < 4. then Scene.centered p o
        elif Scene.isSegment o then Scene.path [| p;cursor |] o
        elif proportional && (o.Kind="rect" || o.Kind="circle") then
            let edge = max 6. (max (abs(cursor.X-p.X)) (abs(cursor.Y-p.Y)))
            let x = if p.X<cursor.X then p.X else p.X-edge
            let y = if p.Y<cursor.Y then p.Y else p.Y-edge
            Scene.resize (Rect(x,y,edge,edge)) o
        else
            let x,y = min p.X cursor.X,min p.Y cursor.Y
            Scene.resize (Rect(x,y,max 6. (abs(p.X-cursor.X)),max 6. (abs(p.Y-cursor.Y)))) o
    let stop () =
        gesture <- None
        signal()
        guides <- None,None
        delta <- Vector.Zero
        this.InvalidateVisual()
    let select ids =
        selection <- ids
        this.InvalidateVisual()
        refresh()
    let add (o:Item) =
        tool <- "select"
        this.Cursor <- Cursor.Default
        commit (Array.append (getDoc()).Items [|o|])
        select (Set.singleton o.Id)
    let change f =
        let old = (getDoc()).Items
        let updated = old |> Array.map (fun o -> if selected o then f o else o)
        if old<>updated && not(isReadOnly()) then commit updated
    let hits (p:Point) cycle =
        let candidates =
            (getDoc()).Items |> Scene.paintOrder |> Array.rev
            |> Array.choose (fun (owner,leaf) -> if not owner.Locked && Scene.hit zoom p leaf then Some owner else None)
            |> Array.distinctBy _.Id
        match Array.tryFindIndex selected candidates with
        | Some i when cycle -> Some candidates[(i+1)%candidates.Length]
        | _ -> Array.tryHead candidates
    let sample (points:ResizeArray<Point>) =
        if Scene.distance cursor points[points.Count-1] * zoom >= 0.65 then points.Add cursor
    let frame (start:Point) =
        Rect(min start.X cursor.X,min start.Y cursor.Y,abs(start.X-cursor.X),abs(start.Y-cursor.Y))
    let boxed start existing =
        let area = frame start
        (getDoc()).Items
        |> Array.filter (fun o -> not o.Locked && area.Contains(Scene.visualBounds o))
        |> Array.map (fun o -> o.Id)
        |> Set.ofArray
        |> Set.union existing
    let handle (p:Point) =
        match this.Selected with
        | [|o|] ->
            Scene.handles o
            |> Array.tryFindIndex (fun q -> Scene.distance p q * zoom <= 7.)
            |> Option.map (fun i -> Sizing(o,i,p))
        | _ -> None

    member _.Lookup = lookup
    member _.Selected = (getDoc()).Items |> Array.filter selected
    member _.Tool = tool
    member _.SetTool value =
        stop()
        tool <- if isReadOnly() && value<>"hand" then "select" else value
        if this.DrawingTool then
            brushStyle <- Map.tryFind (tool,baseScale()) styles |> Option.defaultWith (fun () -> prepare (Scene.shape tool))
        this.Cursor <- if tool="hand" then hand.Value elif tool="select" then Cursor.Default else cross.Value
        this.Focus() |> ignore
        select Set.empty

    member _.DrawingTool = not (List.contains tool ["select";"hand";"grid"])
    member _.BrushStyle = brushStyle

    member _.Style fn =
        if this.DrawingTool && selection.IsEmpty then
            brushStyle <- fn brushStyle
            styles <- Map.add (tool,baseScale()) brushStyle styles
            refresh()
        else change (Scene.leaves fn)
        this.Focus() |> ignore

    member _.Reset() = this.SetTool "select"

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

    member _.BeginPlace(o:Item,primitive,e:PointerPressedEventArgs) =
        if not (isReadOnly()) && (e.GetCurrentPoint this).Properties.IsLeftButtonPressed then
            this.Focus() |> ignore
            cursor <- world (e.GetPosition this)
            gesture <- Some(Placing(cursor,if primitive then prepare o else o))
            e.Pointer.Capture this
            e.Handled <- true

    member _.Busy = gesture.IsSome || editing
    member _.WhenIdle : System.Threading.Tasks.Task =
        if not this.Busy then System.Threading.Tasks.Task.CompletedTask
        else
            match waiting with
            | Some pending -> pending.Task
            | None ->
                let next = System.Threading.Tasks.TaskCompletionSource<unit>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously)
                waiting <- Some next
                next.Task
    member _.Edit(o:Item,isNew) =
        if not (isReadOnly() || editing) then
            editing <- true
            Dialogs.editText (TopLevel.GetTopLevel this :?> Window) o.Text (fun result ->
                editing <- false
                signal()
                match result with
                | None -> if isNew then this.Reset()
                | Some text ->
                    if isNew then add (Draw.withText text o) else change (Labels.replace o text)
                this.Focus() |> ignore)

    member _.CellPosition(o:Item) = cellFor o
    member _.GridDialog(current:Item option,editCell:bool) =
        if not (isReadOnly() || editing) then
            editing <- true
            let p = cursor
            let owner = TopLevel.GetTopLevel this :?> Window
            let finish result =
                editing <- false
                signal()
                match result,current with
                | Some grid,None -> add (Scene.at p grid)
                | Some grid,Some old -> change (fun a -> if a.Id=old.Id then grid else a)
                | None,None -> this.Reset()
                | _ -> ()
                this.Focus() |> ignore
            match current with
            | Some o when editCell ->
                let row,col = cellFor o
                GridDialogs.edit owner o row col finish
            | _ -> GridDialogs.setup owner current finish

    member _.Group(split:bool) =
        if not (isReadOnly() || this.Busy) then
            let items = (getDoc()).Items
            let picked = this.Selected
            if split then
                match picked with
                | [|g|] when g.Kind="group" ->
                    commit (items |> Array.collect (fun o -> if selected o then o.Children else [|o|]) |> Array.sortBy _.Layer)
                    select (g.Children |> Array.map (fun o -> o.Id) |> Set.ofArray)
                | _ -> ()
            elif picked.Length>=2 && Array.forall (fun o -> not o.Background && Scene.depth o<16) picked then
                let group = Scene.group picked
                let last = Array.last picked
                commit [| for o in items do
                              if o.Id=last.Id then group
                              elif not(selected o) then o |]
                select (Set.singleton group.Id)
            this.Focus() |> ignore

    member _.Delete() =
        if not selection.IsEmpty && not (isReadOnly()) && gesture.IsNone then
            commit ((getDoc()).Items |> Array.filter (selected >> not))
            select Set.empty
            this.Focus() |> ignore

    member _.Duplicate() =
        if not (isReadOnly() || this.Busy || selection.IsEmpty) then
            let offset = 22./zoom
            let copies = this.Selected |> Array.map (fun o ->
                {Scene.clone o with Background=false;Locked=false} |> Scene.move offset offset)
            commit (Array.append (getDoc()).Items copies)
            select (copies |> Array.map _.Id |> Set.ofArray)
            this.Focus() |> ignore

    member _.Organize() =
        if not (isReadOnly() || this.Busy || selection.IsEmpty) then
            editing <- true
            Arrange.show (TopLevel.GetTopLevel this :?> Window) this.Selected (fun action ->
                match action with
                | Some(Arrange.Position rect) -> change (Scene.resize rect)
                | Some direction ->
                    let before = (getDoc()).Items
                    let after = Scene.reorder (direction=Arrange.Front) selected before
                    if before<>after then commit after
                | None -> ()
                editing <- false
                signal()
                this.Focus() |> ignore)

    override _.OnPointerPressed e =
        proportional <- e.KeyModifiers.HasFlag KeyModifiers.Shift
        let pointer = e.GetCurrentPoint this
        this.Focus() |> ignore
        if space || tool="hand" || pointer.Properties.IsMiddleButtonPressed then
            gesture <- Some(Pan(pointer.Position,pan))
        elif pointer.Properties.IsLeftButtonPressed then
            let p = world pointer.Position
            cursor <- p
            if tool="pen" && not(isReadOnly()) then
                gesture <- Some(Inking(ResizeArray [p]))
            elif tool<>"select" && not (isReadOnly()) then
                let o = if this.DrawingTool then {brushStyle with Id=Scene.id()} else Scene.shape tool
                gesture <- Some(Drawing(p,o))
            else
                let toggle = e.KeyModifiers.HasFlag KeyModifiers.Shift
                match (if e.KeyModifiers.HasFlag KeyModifiers.Alt then None else handle p) with
                | Some g when not(isReadOnly()) -> gesture <- Some g
                | _ ->
                    match hits p (e.KeyModifiers.HasFlag KeyModifiers.Alt) with
                    | Some o when toggle ->
                        select (if selected o then selection.Remove o.Id else selection.Add o.Id)
                    | Some o ->
                        if o.Kind="grid" then
                            match Puzzle.cellAt p o with
                            | Some(r,c) -> activeCell <- o.Id,r,c
                            | None -> ()
                        if not (selected o) || e.KeyModifiers.HasFlag KeyModifiers.Alt then select (Set.singleton o.Id)
                        elif o.Kind="grid" then refresh()
                        let target =
                            if e.ClickCount=2 && selection.Count=1 then
                                Labels.atPoint p o |> Option.orElseWith (fun () -> Labels.tryFind o)
                            else None
                        if target.IsSome then this.Edit(target.Value,false)
                        elif o.Kind="grid" && e.ClickCount=2 && selection.Count=1 then this.GridDialog(Some o, (Puzzle.cellAt p o).IsSome)
                        elif not (isReadOnly()) then gesture <- Some(Moving p)
                    | None ->
                        if not toggle then select Set.empty
                        gesture <- Some(Marquee(p,selection))
        if gesture.IsSome then
            e.Pointer.Capture this
            this.InvalidateVisual()
        e.Handled <- true

    override _.OnPointerMoved e =
        if gesture.IsSome then
            proportional <- e.KeyModifiers.HasFlag KeyModifiers.Shift
            let p = e.GetPosition this
            cursor <- world p
            match gesture with
            | Some(Moving p) -> translate p e.KeyModifiers
            | Some(Inking pts) -> sample pts
            | Some(Pan(start,origin)) -> pan <- origin + Vector(p.X-start.X,p.Y-start.Y)
            | _ -> ()
            this.InvalidateVisual()

    override _.OnPointerWheelChanged e =
        this.ZoomAt(zoom * (1.2 ** e.Delta.Y),e.GetPosition this)
        e.Handled <- true

    override _.OnPointerReleased e =
        proportional <- e.KeyModifiers.HasFlag KeyModifiers.Shift
        cursor <- world (e.GetPosition this)
        let active = gesture
        match active with
        | Some(Moving p) when selection.Count>1 && Scene.distance p cursor * zoom<2. ->
            // A click after ungrouping isolates one member. A drag moves the selection together.
            hits p false |> Option.iter (fun item -> select (Set.singleton item.Id))
        | Some(Moving p) ->
            translate p e.KeyModifiers
            change preview
        | Some(Sizing(_,_,start)) when Scene.distance start cursor * zoom<1. ->
            // Clicking a corner may be an attempt to pick a crossing stroke.
            hits start false |> Option.iter (fun item -> select (Set.singleton item.Id))
        | Some(Sizing _) -> change preview
        | _ -> ()
        stop()
        e.Pointer.Capture null
        match active with
        | Some(Marquee(p,prev)) -> select (boxed p prev)
        | Some(Inking pts) ->
            sample pts
            let stroke = Scene.path (pts.ToArray()) { brushStyle with Id=Scene.id() }
            commit (Array.append (getDoc()).Items [|stroke|])
        | Some(Placing(_,o)) when visible cursor -> add (Scene.centered cursor o)
        | Some(Placing(start,o)) when Scene.distance start cursor * zoom < 4. ->
            add (Scene.centered (world (Rect(this.Bounds.Size).Center)) o)
        | Some(Drawing(_,o)) when o.Kind="grid" -> this.GridDialog(None,false)
        | Some(Drawing(p,o)) when o.Kind="num" ->
            let items = (getDoc()).Items
            let marker = Scene.centered p {o with Text=string (Scene.nextNumber items)}
            commit (Array.append items [|marker|])
        | Some(Drawing(p,o)) when Scene.hasText o -> this.Edit(Scene.at p o,true)
        | Some(Drawing(p,o)) -> add (drawn p o)
        | _ -> ()

    override _.OnPointerCaptureLost _ = stop()

    override _.OnKeyUp e =
        if e.Key=Key.Space then space <- false

    override _.OnLostFocus e =
        space <- false
        base.OnLostFocus e

    override _.OnKeyDown e =
        match e.Key with
        | Key.Escape -> this.Reset()
        | _ when this.Busy -> ()
        | Key.D when e.KeyModifiers.HasFlag KeyModifiers.Control ->
            this.Duplicate()
            e.Handled <- true
        | Key.G when e.KeyModifiers.HasFlag KeyModifiers.Control ->
            this.Group(e.KeyModifiers.HasFlag KeyModifiers.Shift || (this.Selected.Length=1 && this.Selected[0].Kind="group"))
            e.Handled <- true
        | Key.A when e.KeyModifiers.HasFlag KeyModifiers.Control ->
            tool <- "select"
            select ((getDoc()).Items |> Array.filter (fun o -> not o.Locked) |> Array.map (fun o -> o.Id) |> Set.ofArray)
            e.Handled <- true
        | _ when e.KeyModifiers.HasFlag KeyModifiers.Control -> ()
        | Key.Space -> space <- true
        | Key.F -> this.Fit()
        | Key.G -> this.SetTool "grid"
        | Key.Enter ->
            match this.Selected with
            | [|g|] when g.Kind="grid" -> this.GridDialog(Some g,true)
            | [|o|] when Scene.hasText o -> this.Edit(o,false)
            | _ -> ()
        | Key.N -> this.SetTool "num"
        | Key.M -> this.SetTool "high"
        | Key.P -> this.SetTool "pen"
        | Key.T -> this.SetTool "text"
        | Key.S -> this.SetTool "note"
        | Key.V -> this.SetTool "select"
        | Key.H -> this.SetTool "hand"
        | Key.R -> this.SetTool "rect"
        | Key.O -> this.SetTool "circle"
        | Key.A -> this.SetTool "arrow"
        | Key.Left | Key.Up | Key.Right | Key.Down when gesture.IsNone ->
            let step = if e.KeyModifiers.HasFlag KeyModifiers.Shift then 10. else 1.
            let dx,dy =
                match e.Key with
                | Key.Left -> -step,0. | Key.Right -> step,0.
                | Key.Up -> 0.,-step | _ -> 0.,step
            change (Scene.move dx dy)
            e.Handled <- true
        | Key.Delete | Key.Back -> this.Delete()
        | _ -> ()

    override _.Render ctx =
        let size = this.Bounds.Size
        ctx.DrawRectangle(bg,null,Rect(size))
        for x in pan.X % 20. .. 20. .. size.Width do
            for y in pan.Y % 20. .. 20. .. size.Height do
                ctx.DrawEllipse(dot,null,Point(x,y),0.9,0.9)
        use _view = ctx.PushTransform(Matrix.CreateScale(zoom,zoom) * Matrix.CreateTranslation(pan))
        let border = Pen(purple,1.5/zoom)
        for _,leaf in (getDoc()).Items |> Array.map preview |> Scene.paintOrder do Draw.item lookup ctx leaf
        let guide = Pen(Draw.brush "#E34F95",1./zoom,DashStyle([|4.;3.|],0.))
        let low,high = world (Point()),world (Point(size.Width,size.Height))
        fst guides |> Option.iter (fun x -> ctx.DrawLine(guide,Point(x,low.Y),Point(x,high.Y)))
        snd guides |> Option.iter (fun y -> ctx.DrawLine(guide,Point(low.X,y),Point(high.X,y)))
        let active =
            match gesture with
            | Some(Marquee(p,prev)) ->
                let ids = boxed p prev
                ctx.DrawRectangle(Draw.brush "#166345EC",border,frame p)
                (getDoc()).Items |> Array.filter (fun a -> ids.Contains a.Id)
            | _ -> this.Selected
        for item in active do
            let o = preview item
            if active.Length>1 || not(Scene.isSegment o) || isReadOnly() then
                use _rotation = ctx.PushTransform(Scene.rotation o)
                ctx.DrawRectangle(null,border,(Scene.bounds o).Inflate(2./zoom))
            if active.Length=1 && o.Kind="grid" then
                let row,col = cellFor o
                ctx.DrawRectangle(null,border,Puzzle.rect o row col,4.,4.)
            if active.Length=1 && not(isReadOnly()) then
                for p in Scene.handles o do
                    ctx.DrawEllipse(Brushes.White,border,p,4.5/zoom,4.5/zoom)
        match gesture with
        | Some(Inking pts) ->
            let pen = Pen(Draw.brush brushStyle.Stroke,brushStyle.Weight,lineCap=PenLineCap.Round,lineJoin=PenLineJoin.Round)
            Draw.stroke ctx pen (pts.ToArray())
        | Some(Placing(_,o)) when visible cursor -> Draw.item lookup ctx (Scene.centered cursor o)
        | Some(Drawing(p,o)) when o.Kind="num" ->
            Draw.item lookup ctx (Scene.centered p { o with Text=string (Scene.nextNumber (getDoc()).Items) })
        | Some(Drawing(p,o)) when o.Kind<>"grid" && not(Scene.hasText o) -> Draw.item lookup ctx (drawn p o)
        | _ -> ()
