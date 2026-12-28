module AgentCanvas.Tests.Desktop

open System
open System.Threading
open Avalonia
open Avalonia.Controls
open Avalonia.Headless
open Avalonia.Input
open Avalonia.Threading
open Avalonia.VisualTree
open Xunit
open AgentCanvas

type TestApp() =
    static member BuildAvaloniaApp() =
        AppBuilder.Configure<App>().UseSkia().UseHeadless(AvaloniaHeadlessPlatformOptions(UseHeadlessDrawing=false))

type DesktopSession private () =
    static let session = HeadlessUnitTestSession.StartNew(typeof<TestApp>)
    static member Instance = session

let ui run = DesktopSession.Instance.Dispatch(Action run, CancellationToken.None)

let pump () = Dispatcher.UIThread.RunJobs()
let evidence name (bytes:byte array) =
    match Environment.GetEnvironmentVariable("AGENTCANVAS_EVIDENCE") with
    | null | "" -> ()
    | dir ->
        IO.Directory.CreateDirectory dir |> ignore
        IO.File.WriteAllBytes(IO.Path.Combine(dir,name),bytes)

let find name (win:Window) =
    win.GetVisualDescendants()
    |> Seq.pick (function :? Control as c when c.Name=name -> Some c | _ -> None)
let center (win:Window) (c:Control) =
    c.TranslatePoint(Point(c.Bounds.Width/2., c.Bounds.Height/2.),win).Value
let drag (win:Window) a b =
    win.MouseMove a
    win.MouseDown(a,MouseButton.Left)
    win.MouseMove b
    win.MouseUp(b,MouseButton.Left)
    pump()
let press (win:Window) key mods =
    win.KeyPress(key,mods,PhysicalKey.None,"")
    if win.IsVisible then win.KeyRelease(key,mods,PhysicalKey.None,"")
    pump()

// Keep synthetic canvases in this test build's ignored output directory.
let newStore () =
    let dir = IO.Path.Combine(AppContext.BaseDirectory,"TestData",Guid.NewGuid().ToString("N"))
    IO.Directory.CreateDirectory(dir).FullName
let show root =
    let w = MainWindow(root)
    w.Show()
    pump()
    w

[<Fact>]
let T01_drag_select_delete () = ui (fun () ->
    let win = MainWindow(newStore())
    win.Show()
    pump()
    let palette = find "tile_rect" win |> center win
    let a,b = Point(500.,315.),Point(820.,390.)
    drag win palette (Point(100.,540.))
    Assert.Empty(win.Document.Items)
    drag win palette a
    drag win palette b
    Assert.Equal(2,win.Document.Items.Length)
    let original = win.Document.Items[0]
    let untouched = win.Document.Items[1]
    drag win a (Point(570.,365.))
    Assert.Equal(original.X + 70.,win.Document.Items[0].X, 3)
    Assert.Equal(original.Y + 50.,win.Document.Items[0].Y, 3)
    Assert.Equal(untouched,win.Document.Items[1])
    press win Key.Delete RawInputModifiers.None
    Assert.Equal(untouched,Assert.Single(win.Document.Items))
    drag win a a
    press win Key.Delete RawInputModifiers.None
    Assert.Single(win.Document.Items) |> ignore
    win.Close()
    Assert.False(win.IsVisible))

[<Fact>]
let T02_reopen_documents_and_retry_failed_save () = ui (fun () ->
    let root = newStore()
    let w = show root
    w.Rename("甲")
    drag w (find "tile_rect" w |> center w) (Point(500.,310.))
    let a = w.Document
    w.NewDocument("乙")
    drag w (find "tile_rect" w |> center w) (Point(710.,410.))
    let b = w.Document
    w.Close()
    let reopened = show root
    Assert.Equal(2,reopened.Recent.Length)
    reopened.OpenDocument(a.Id)
    Assert.Equal(a,reopened.Document)
    reopened.OpenDocument(b.Id)
    Assert.Equal(b,reopened.Document)
    use locked = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={root}/canvas.db;Pooling=False")
    locked.Open()
    use tx = locked.BeginTransaction()
    reopened.Rename("乙修订")
    Assert.True(reopened.Unsaved)
    Assert.Equal("乙修订",reopened.Document.Title)
    reopened.OpenDocument(a.Id)
    Assert.Equal("乙修订",reopened.Document.Title)
    tx.Rollback()
    reopened.Retry()
    Assert.False(reopened.Unsaved)
    reopened.Close()
    let again = show root
    Assert.Equal(2,again.Recent.Length)
    again.OpenDocument(b.Id)
    Assert.Equal("乙修订",again.Document.Title)
    again.OpenDocument(a.Id)
    Assert.Equal(a,again.Document)
    again.Close())

[<Fact>]
let T04_snapshots_are_frozen_and_revocable () = ui (fun () ->
    let root = newStore()
    let w = show root
    let tile = find "tile_rect" w |> center w
    drag w tile (Point(450.,340.))
    let a = w.Share()
    drag w tile (Point(750.,350.))
    let b = w.Share()
    let id = w.Document.Id
    Assert.NotEqual<string>(a,b)
    Assert.False(w.OpenId(id))
    w.Close()
    let r = show root
    Assert.True(r.OpenId a)
    Assert.True(r.IsReadOnly)
    Assert.Single(r.Document.Items) |> ignore
    drag r tile (Point(690.,350.))
    drag r (Point(450.,340.)) (Point(600.,500.))
    press r Key.Delete RawInputModifiers.None
    Assert.Single(r.Document.Items) |> ignore
    Assert.True(r.OpenId b)
    Assert.Equal(2,r.Document.Items.Length)
    r.OpenDocument(id)
    r.Revoke a
    Assert.False(r.OpenId a)
    Assert.False(r.IsReadOnly)
    Assert.True(r.OpenId b)
    r.OpenDocument(id)
    use locked = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={root}/canvas.db;Pooling=False")
    locked.Open()
    use tx = locked.BeginTransaction()
    r.Rename("未保存的修改")
    Assert.Throws<InvalidOperationException>(fun () -> r.Share() |> ignore) |> ignore
    tx.Rollback()
    r.Retry()
    r.Close())

[<Fact>]
let T08_atomic_history () = ui (fun () ->
    let w = show (newStore())
    let place () = drag w (find "tile_rect" w |> center w) (Point(420.,310.))
    let ctrl = RawInputModifiers.Control
    let undo () = press w Key.Z ctrl
    let redo () = press w Key.Y ctrl
    place()
    let first = w.Document
    let a,b = Point(420.,310.),Point(640.,375.)
    w.MouseDown(a,MouseButton.Left)
    w.MouseMove b
    press w Key.Escape RawInputModifiers.None
    w.MouseUp(b,MouseButton.Left)
    Assert.Equal(first,w.Document)
    drag w a b
    let moved = w.Document.Items[0]
    press w Key.Delete RawInputModifiers.None
    Assert.Empty(w.Document.Items)
    undo()
    Assert.Equal(moved,Assert.Single(w.Document.Items))
    undo()
    Assert.Equal(first.Items[0],Assert.Single(w.Document.Items))
    undo()
    undo()
    Assert.Empty(w.Document.Items)
    redo()
    redo()
    Assert.Equal(moved,Assert.Single(w.Document.Items))
    undo()
    place()
    let latest = w.Document
    redo()
    Assert.Equal(latest,w.Document)
    Assert.True(latest.Version > first.Version)
    w.Close())

let at (w:Window) x y =
    (find "Board" w).TranslatePoint(Point(x,y),w).Value

[<Fact>]
let T09_zoom_anchor_pan_hit_test () = ui (fun () ->
    let w = show (newStore())
    let tile = find "tile_rect" w |> center w
    for z in [0.5;1.;2.] do
        w.NewDocument("缩放")
        let p = at w 300. 222.
        drag w tile p
        let left = w.Document.Items[0]
        w.ZoomAt(z,Point(300.,222.))
        w.KeyPress(Key.Space,RawInputModifiers.None,PhysicalKey.Space," ")
        drag w p (p+Vector(92.,58.))
        w.KeyRelease(Key.Space,RawInputModifiers.None,PhysicalKey.Space," ")
        Assert.Equal(left,w.Document.Items[0])
        drag w (p+Vector(92.,58.)) (p+Vector(142.,78.))
        Assert.Equal(left.X + 50./z,w.Document.Items[0].X, 3)
        drag w tile (at w 810. 500.)
        w.Fit()
        let board = find "Board" w
        for item in w.Document.Items do
            Assert.True(Rect(board.Bounds.Size).Contains(w.OnScreen(Point(item.X,item.Y))))
    w.NewDocument("空白")
    w.Fit()
    drag w tile (at w 420. 280.)
    Assert.Single(w.Document.Items) |> ignore
    w.Close())

let click (w:Window) name =
    let p = find name w |> center w
    drag w p p
let screenshot (w:Window) name =
    pump()
    use capture = w.CaptureRenderedFrame()
    evidence name (Rendering.png capture)

[<Fact>]
let T10_shapes_style_handles () = ui (fun () ->
    let w = show (newStore())
    for i,k in Array.indexed [|"rect";"circle";"diamond";"line";"arrow"|] do
        let loc = at w (118. + float i*165.) 230.
        drag w (find ("tile_"+k) w |> center w) loc
        Assert.Equal(k,w.Document.Items[i].Kind)
    screenshot w "10-before.png"
    let first = w.Document.Items[0]
    let corner = at w (first.X+first.W) (first.Y+first.H)
    drag w (at w (first.X+15.) (first.Y+30.)) (at w (first.X+15.) (first.Y+30.))
    drag w corner (corner+Vector(26.,40.))
    Assert.Equal(first.W+26.,w.Document.Items[0].W, 2)
    click w "color1"
    click w "fill"
    click w "thicker"
    Assert.NotEqual<string>(first.Fill,w.Document.Items[0].Fill)
    Assert.NotEqual<string>(first.Stroke,w.Document.Items[0].Stroke)
    Assert.True(w.Document.Items[0].Weight>first.Weight)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal(first.Weight,w.Document.Items[0].Weight)
    let a = w.Document.Items[4]
    let mid = at w (a.X+a.W/2.) (a.Y+a.H/2.)
    drag w mid mid
    let tip = at w (a.X+a.W) a.Y
    drag w tip (tip+Vector(-30.,20.))
    Assert.NotEqual(a.W,w.Document.Items[4].W)
    screenshot w "10-after.png"
    let prev = w.Document
    w.MouseDown(tip+Vector(-30.,20.),MouseButton.Left)
    w.MouseMove (at w 80. 80.)
    press w Key.Escape RawInputModifiers.None
    w.MouseUp(at w 80. 80.,MouseButton.Left)
    Assert.Equal(prev,w.Document)
    w.Close())

[<Fact>]
let T10_all_independent_and_degenerate_sizes () = ui (fun () ->
    let w = show (newStore())
    for kind in ["rect";"circle";"diamond";"line";"arrow"] do
        let mid = at w 425. 237.
        drag w (find ("tile_"+kind) w |> center w) mid
        drag w mid (mid+Vector(30.,10.))
        let current = Assert.Single w.Document.Items
        Assert.Equal(455.,current.X+current.W/2.,2)
        let a,b =
            if kind="line" || kind="arrow" then at w current.X (current.Y+current.H),at w (current.X+current.W) current.Y
            else at w current.X current.Y,at w (current.X+current.W) (current.Y+current.H)
        drag w a b
        let tiny = Assert.Single w.Document.Items
        Assert.True(tiny.W>=6. && tiny.H>=6.)
        if kind="line" || kind="arrow" then
            drag w a (b+Vector(40.,30.))
            let line = w.Document.Items[0]
            Assert.Equal(40.,line.W,2)
            Assert.Equal(0.,line.Points[1].U,2)
            Assert.Equal(40.,line.Points[0].U,2)
        press w Key.Delete RawInputModifiers.None
        Assert.Empty w.Document.Items
    w.Close())

let child (w:Window) =
    pump()
    w.OwnedWindows |> Seq.exactlyOne

[<Fact>]
let T11_chinese_text_commit_cancel_and_undo () = ui (fun () ->
    let w = show (newStore())
    let p = at w 300. 210.
    let beginText () =
        click w "tool_text"
        drag w p p
        child w
    let dlg = beginText()
    dlg.KeyTextInput "第 2 行"
    press dlg Key.Enter RawInputModifiers.None
    dlg.KeyTextInput "提交按钮咦"
    press dlg Key.Back RawInputModifiers.None
    let text = (find "editor" dlg :?> TextBox).Text.Replace("\r","")
    Assert.Equal("第 2 行\n提交按钮",text)
    click dlg "commitText"
    let saved = Assert.Single w.Document.Items
    Assert.Equal(text,saved.Text)
    screenshot w "11-text.png"
    click w "editText"
    let cancel = child w
    cancel.KeyTextInput "要取消"
    press cancel Key.Escape RawInputModifiers.None
    Assert.Equal(saved,Assert.Single w.Document.Items)
    click w "editText"
    let edit = child w
    edit.KeyTextInput "新内容"
    click edit "commitText"
    Assert.Equal("新内容",w.Document.Items[0].Text)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal(saved,Assert.Single w.Document.Items)
    let mid = at w (saved.X+20.) (saved.Y+14.)
    drag w mid (mid+Vector(41.,20.))
    Assert.Equal(saved.X+41.,w.Document.Items[0].X,2)
    press w Key.Delete RawInputModifiers.None
    Assert.Empty w.Document.Items
    let blank = beginText()
    blank.KeyTextInput "   "
    click blank "commitText"
    Assert.Empty w.Document.Items
    w.Close())

let stroke (w:Window) (points:Point array) =
    w.MouseDown(points[0],MouseButton.Left)
    for p in points do w.MouseMove p
    w.MouseUp(Array.last points,MouseButton.Left)
    pump()

let modified (w:Window) modifiers a b =
    w.MouseMove(a,modifiers)
    w.MouseDown(a,MouseButton.Left,modifiers)
    w.MouseMove(b,modifiers)
    w.MouseUp(b,MouseButton.Left,modifiers)
    pump()

let selection (w:Window) =
    (find "Board" w :?> Board).Selected |> Array.map (fun o -> o.Id) |> Array.toList

[<Fact>]
let T12_select_the_actual_stroke () = ui (fun () ->
    let w = show (newStore())
    let p x y = at w x y
    let mid = p 350. 280.
    click w "tool_pen"
    stroke w [| p 270. 200.;mid;p 430. 360. |]
    stroke w [| p 430. 200.;mid;p 270. 360. |]
    let cx = p 580. 280.
    stroke w [| for i in 0..28 do
                    let a = float i * Math.PI / 14.
                    cx+Vector(cos a*80.,sin a*80.) |]
    let items = w.Document.Items
    Assert.Equal(3,items.Length)
    w.MouseDown(p 200. 410.,MouseButton.Left)
    w.MouseMove(p 700. 440.)
    press w Key.Escape RawInputModifiers.None
    w.MouseUp(p 700. 440.,MouseButton.Left)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal(2,w.Document.Items.Length)
    press w Key.Y RawInputModifiers.Control
    drag w cx cx
    Assert.Empty(selection w)
    for z in [0.5;2.] do
        w.ZoomAt(z,Point(350.,280.))
        drag w (mid+Vector(1.,2.)) (mid+Vector(1.,2.))
        Assert.Equal<string list>([items[1].Id],selection w)
        modified w RawInputModifiers.Alt mid mid
        Assert.Equal<string list>([items[0].Id],selection w)
    click w "color5"
    click w "thicker"
    let a = w.Document.Items[0]
    Assert.NotEqual<string>(items[0].Stroke,a.Stroke)
    Assert.True(a.Weight>items[0].Weight)
    screenshot w "12-crossing.png"
    press w Key.Delete RawInputModifiers.None
    Assert.Equal<Item array>(items[1..],w.Document.Items)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal(a,w.Document.Items[0])
    let q = mid-Vector(85.,85.)
    drag w q (q+Vector(60.,0.))
    Assert.Equal(a.X+30.,w.Document.Items[0].X,3)
    Assert.Equal<Item array>(items[1..],w.Document.Items[1..])
    w.Close())

[<Fact>]
let T13_marquee_toggle_move_and_delete () = ui (fun () ->
    let w = show (newStore())
    let tile = find "tile_rect" w |> center w
    for z in [0.65;1.2] do
        w.NewDocument "批量操作"
        for x in [190.;370.;690.] do drag w tile (at w x 280.)
        let a,b,c = w.Document.Items[0],w.Document.Items[1],w.Document.Items[2]
        w.ZoomAt(z,Point(360.,280.))
        w.KeyPress(Key.Space,RawInputModifiers.None,PhysicalKey.Space," ")
        drag w (at w 340. 410.) (at w 400. 448.)
        w.KeyRelease(Key.Space,RawInputModifiers.None,PhysicalKey.Space," ")
        let p x y = (find "Board" w).TranslatePoint(w.OnScreen(Point(x,y)),w).Value
        drag w (p 108. 206.) (p 455. 360.)
        Assert.Equal<string list>([a.Id;b.Id],selection w)
        let toggle x = modified w RawInputModifiers.Shift (p x 280.) (p x 280.)
        toggle 370.
        Assert.Equal<string list>([a.Id],selection w)
        toggle 690.
        Assert.Equal<string list>([a.Id;c.Id],selection w)
        drag w (p 190. 280.) (p 224. 335.)
        let moved = w.Document.Items
        Assert.Equal(a.X+34.,moved[0].X,2)
        Assert.Equal(b,moved[1])
        Assert.Equal(c.X+34.,moved[2].X,2)
        Assert.Equal(c.Y+55.,moved[2].Y,2)
        w.MouseDown(p 224. 335.,MouseButton.Left)
        w.MouseMove(p 216. 450.)
        press w Key.Escape RawInputModifiers.None
        w.MouseUp(p 216. 450.,MouseButton.Left)
        Assert.Equal<Item array>(moved,w.Document.Items)
        drag w (p 224. 335.) (p 224. 335.)
        modified w RawInputModifiers.Shift (p 724. 335.) (p 724. 335.)
        Assert.Equal<string list>([a.Id;c.Id],selection w)
        press w Key.Delete RawInputModifiers.None
        Assert.Equal(b,Assert.Single w.Document.Items)
        press w Key.Z RawInputModifiers.Control
        Assert.Equal<Item array>(moved,w.Document.Items)
        drag w (p 525. 320.) (p 525. 320.)
        Assert.Empty(selection w)
    w.Close())

[<Fact>]
let T14_edges_center_snap_bypass () = ui (fun () ->
    let w = show (newStore())
    for z in [0.5;1.4] do
        w.NewDocument "对齐"
        // The welcome panel changes the toolbar's visual position. Lay it out
        // before translating the next pointer press from button to window.
        pump()
        let p x y = at w x y
        for x,y,width in [230.,156.,180.;560.,280.,82.;630.,390.,120.] do
            click w "tool_rect"
            Assert.Equal("rect",(find "Board" w :?> Board).Tool)
            drag w (p x y) (p (x+width) (y+55.))
        Assert.Equal<float array>([|230.;560.;630.|],w.Document.Items |> Array.map _.X)
        w.ZoomAt(z,Point(450.,300.))
        let loc x y = (find "Board" w).TranslatePoint(w.OnScreen(Point(x,y)),w).Value
        let move index x offset mods =
            let o = w.Document.Items[index]
            modified w mods (loc (o.X+25.) (o.Y+23.)) (loc (x+25.+offset/z) (o.Y+23.))
            w.Document.Items[index].X
        let no,alt = RawInputModifiers.None,RawInputModifiers.Alt
        Assert.Equal(230.,move 1 230. 3. no,3)
        Assert.Equal(260.,move 2 260. 4. no,3)
        Assert.Equal(328.,move 1 328. -3. no,3)
        Assert.Equal(230.+3./z,move 2 230. 3. alt,3)
        Assert.Equal(126.+9./z,move 2 126. 9. no,3)
        let o = w.Document.Items[2]
        w.MouseDown(loc (o.X+25.) (o.Y+25.),MouseButton.Left)
        w.MouseMove(loc (230.+25.+2./z) (o.Y+25.))
        screenshot w (sprintf "14-guides-%g.png" z)
        w.MouseUp(loc (230.+25.+2./z) (o.Y+25.),MouseButton.Left)
        Assert.Equal(230.,w.Document.Items[2].X,3)
        Assert.Equal(3,w.Document.Items.Length)
    w.Close())

[<Fact>]
let T15_group_scale_split_history () = ui (fun () ->
    let w = show (newStore())
    let p x y = at w x y
    let tile = find "tile_rect" w |> center w
    for x,y in [245.,215.;302.,245.;760.,238.] do drag w tile (p x y)
    let a,b,c = w.Document.Items[0],w.Document.Items[1],w.Document.Items[2]
    let original = w.Document
    press w Key.G RawInputModifiers.Control
    Assert.Equal(original,w.Document)
    drag w (p 120. 120.) (p 400. 350.)
    click w "group"
    let items = w.Document.Items
    Assert.Equal(2,items.Length)
    Assert.Equal(c,items[1])
    Assert.Equal("group",items[0].Kind)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal<Item array>(original.Items,w.Document.Items)
    press w Key.Y RawInputModifiers.Control
    drag w (p 190. 200.) (p 220. 240.)
    let moved = w.Document.Items
    Assert.Equal(a.X+30.,moved[0].X,2)
    let g = moved[0]
    let corner = p (g.X+g.W) (g.Y+g.H)
    drag w corner (corner+Vector(g.W,g.H))
    let scaled = w.Document.Items
    Assert.Equal(2.*g.W,scaled[0].W,2)
    Assert.Equal(2.*g.H,scaled[0].H,2)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal<Item array>(moved,w.Document.Items)
    press w Key.Y RawInputModifiers.Control
    drag w (p 258. 255.) (p 258. 255.)
    click w "ungroup"
    let split = w.Document.Items
    Assert.Equal(c,split[2])
    Assert.Equal(a.Id,split[0].Id)
    Assert.Equal(b.Id,split[1].Id)
    Assert.Equal(2.*a.W,split[0].W,2)
    Assert.Equal((b.X-a.X)*2.,split[1].X-split[0].X,2)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal<Item array>(scaled,w.Document.Items)
    press w Key.Y RawInputModifiers.Control
    let pick = p (split[1].X+40.) (split[1].Y+32.)
    drag w pick pick
    press w Key.Delete RawInputModifiers.None
    Assert.Equal<Item array>([|split[0];c|],w.Document.Items)
    w.Close())

[<Fact>]
let T38_tool_defaults_aspect_duplicate_order_and_precise_dimensions () = ui (fun () ->
    let w = show (newStore())
    w.Width <- 900.
    w.Height <- 560.
    pump()
    click w "tool_rect"
    click w "color2"
    click w "thicker"
    let p = at w 112. 111.
    modified w RawInputModifiers.Shift p (p+Vector(123.,68.))
    let first = Assert.Single w.Document.Items
    Assert.Equal(first.W,first.H,3)
    Assert.Equal(123.,first.W,3)
    Assert.Equal("#407CEF",first.Stroke)
    Assert.Equal(3.,first.Weight)
    press w Key.D RawInputModifiers.Control
    let duplicate = w.Document.Items[1]
    Assert.NotEqual<string>(first.Id,duplicate.Id)
    Assert.Equal(first.X+22.,duplicate.X,2)
    screenshot w "38-compact.png"
    click w "organize"
    click (child w) "back"
    let behind = w.Document.Items[0]
    Assert.Equal({duplicate with Layer=behind.Layer},behind)
    Assert.True(behind.Layer<w.Document.Items[1].Layer)
    click w "organize"
    let form = child w
    let set key value =
        let field = find key form :?> TextBox
        field.Focus() |> ignore
        field.SelectAll()
        form.KeyTextInput value
    set "left" "291.5"
    set "top" "116"
    set "width" "0"
    click form "applySize"
    Assert.True(form.IsVisible)
    Assert.Equal(behind,w.Document.Items[0])
    set "width" "182"
    click form "applySize"
    let sized = w.Document.Items[0]
    Assert.Equal(291.5,sized.X)
    Assert.Equal(116.,sized.Y)
    Assert.Equal(182.,sized.W)
    let handle = at w (sized.X+sized.W) (sized.Y+sized.H)
    modified w RawInputModifiers.Shift handle (handle+Vector(40.,10.))
    let scaled = w.Document.Items[0]
    Assert.Equal(sized.W/sized.H,scaled.W/scaled.H,3)
    Assert.True(scaled.W>sized.W)
    click w "organize"
    click (child w) "front"
    Assert.Equal({scaled with Layer=w.Document.Items[1].Layer},w.Document.Items[1])
    Assert.True(w.Document.Items[1].Layer>w.Document.Items[0].Layer)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal(scaled,w.Document.Items[0])
    w.Close())

[<Fact>]
let T10_polygon_outline_and_empty_corners () = ui (fun () ->
    let w = show (newStore())
    for kind in ["tri";"star";"hex";"diamond";"cloud";"cylinder";"chat"] do
        drag w (find ("tile_"+kind) w |> center w) (at w 330. 245.)
        let obj = Assert.Single w.Document.Items
        let corner = if kind="chat" then 0.85,0.95 else 0.01,0.01
        let blank = at w (obj.X+fst corner*obj.W) (obj.Y+snd corner*obj.H)
        drag w (at w 705. 300.) (at w 705. 300.)
        drag w blank blank
        Assert.True((selection w).IsEmpty,kind)
        let center = at w (obj.X+obj.W*0.5) (obj.Y+obj.H*0.5)
        drag w center center
        Assert.Equal<string list>([obj.Id],selection w)
        press w Key.Delete RawInputModifiers.None
    w.Close())

open Avalonia.Input.Platform

[<Fact>]
let T04_share_via_dialog_and_confirm_single_revoke () = ui (fun () ->
    let w = show (newStore())
    let copy name =
        click w "share"
        let panel = child w
        screenshot panel "04-share.png"
        click panel name
        let info = child w
        let id = w.Clipboard.TryGetTextAsync().GetAwaiter().GetResult()
        Assert.Equal(id,(find "copiedId" info :?> TextBox).Text)
        click info "done"
        id
    let readOnly = copy "shareRead"
    Assert.StartsWith("AC-RO-",readOnly)
    let editable = copy "shareEdit"
    Assert.StartsWith("AC-RW-",editable)
    Assert.Equal(2,w.Grants.Length)
    click w "share"
    let grants = child w
    click grants "manageGrants"
    let manager = child w
    click manager "revoke_1"
    click (child manager) "cancel"
    Assert.Equal(2,w.Grants.Length)
    click manager "revoke_1"
    click (child manager) "confirmRevoke"
    Assert.Single(w.Grants) |> ignore
    manager.Close()
    Assert.False(w.OpenId readOnly)
    Assert.True(w.OpenId editable)
    Assert.Equal("画笔 P · 按 V 选择单笔",Automation.AutomationProperties.GetName(find "tool_pen" w))
    w.Close())
