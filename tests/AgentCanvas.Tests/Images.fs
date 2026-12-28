module AgentCanvas.Tests.Images

open System
open Avalonia
open Avalonia.Controls
open Avalonia.Headless
open Avalonia.Input
open Avalonia.Input.Platform
open Avalonia.Media
open Avalonia.Media.Imaging
open Xunit
open AgentCanvas
open AgentCanvas.Tests.Desktop

let synthetic w h color =
    let bmp = new RenderTargetBitmap(PixelSize(w,h),Vector(96.,96.))
    use ctx = bmp.CreateDrawingContext()
    let x,y = float w,float h
    ctx.DrawRectangle(Draw.brush color,null,Rect(0.,0.,x,y))
    for c,p,q in ["#EF4048",0.,0.;"#159154",x-32.,0.;"#245BC1",0.,y-32.;"#F19914",x-32.,y-32.] do
        ctx.DrawRectangle(Draw.brush c,null,Rect(p,q,32.,32.))
    for px,label in [0.25,"保存修改";0.68,"取消编辑"] do
        ctx.DrawRectangle(Draw.brush "#6345EC",null,Rect(x*px-130.,y/2.-52.,260.,104.),14.,14.)
        use text = Draw.layout label 42. "#FFFFFF" 220.
        text.Draw(ctx,Point(x*px-text.Width/2.,y/2.-text.Height/2.))
    bmp

let position (w:MainWindow) x y =
    (find "Board" w).TranslatePoint(w.OnScreen(Point(x,y)),w).Value

let paste (w:Window) (image:Bitmap) =
    w.Clipboard.SetBitmapAsync(image).GetAwaiter().GetResult()
    press w Key.V RawInputModifiers.Control

[<Fact>]
let T16_paste_lock_replace_remove_and_reopen () = ui (fun () ->
    let root = newStore()
    let w = show root
    use image = synthetic 1920 1080 "#F5F7FC"
    paste w image
    let first = Assert.Single w.Document.Items
    Assert.Equal("image",first.Kind)
    Assert.True(first.Locked)
    Assert.Equal(1920.,first.W)
    Assert.Equal(1080.,first.H)
    let p = position w
    drag w (p 40. 40.) (p 180. 90.)
    press w Key.Delete RawInputModifiers.None
    Assert.Equal(first,Assert.Single w.Document.Items)
    drag w (find "tile_rect" w |> center w) (p 850. 410.)
    let mark = w.Document.Items[1]
    drag w (p -24. -24.) (p 1948. 1104.)
    Assert.Equal<string list>([mark.Id],selection w)
    press w Key.Delete RawInputModifiers.None
    Assert.Equal(first,Assert.Single w.Document.Items)
    press w Key.Z RawInputModifiers.Control
    screenshot w "16-locked.png"
    click w "toggleLock"
    drag w (p 160. 420.) (p 190. 470.)
    let moved = w.Document.Items[0]
    Assert.False(moved.Locked)
    Assert.Equal(30.,moved.X,2)
    use other = synthetic 1920 1080 "#DBF5EE"
    w.Clipboard.SetBitmapAsync(other).GetAwaiter().GetResult()
    click w "replaceImage"
    let replacement = w.Document
    Assert.NotEqual<string>(first.Asset,replacement.Items[0].Asset)
    Assert.Equal(mark,replacement.Items[1])
    Assert.Equal(30.,replacement.Items[0].X,2)
    click w "removeImage"
    Assert.Equal(mark,Assert.Single w.Document.Items)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal<Item array>(replacement.Items,w.Document.Items)
    w.Close()
    let r = show root
    Assert.Equal<Item array>(replacement.Items,r.Document.Items)
    screenshot r "16-reopened.png"
    r.Clipboard.SetTextAsync("纯文字").GetAwaiter().GetResult()
    press r Key.V RawInputModifiers.Control
    Assert.Equal<Item array>(replacement.Items,r.Document.Items)
    Assert.Contains("位图",(find "notice" r :?> TextBlock).Text)
    r.Close())
