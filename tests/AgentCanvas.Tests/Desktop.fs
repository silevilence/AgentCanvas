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
    win.KeyRelease(key,mods,PhysicalKey.None,"")
    pump()

let newStore () = System.IO.Directory.CreateTempSubdirectory("AgentCanvasTests-").FullName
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
