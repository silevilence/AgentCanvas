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

[<Fact>]
let T01_drag_select_delete () = ui (fun () ->
    let win = MainWindow()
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
