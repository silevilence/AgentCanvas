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

let copyImage (w:MainWindow) =
    click w "copyImage"
    let preview = child w
    let before = (find "preview" preview :?> Image).Source :?> Bitmap
    let expected = Rendering.png before
    click preview "copyToClipboard"
    Assert.False(preview.IsVisible)
    let bmp = w.Clipboard.TryGetBitmapAsync().GetAwaiter().GetResult()
    Assert.Equal<byte array>(expected,Rendering.png bmp)
    bmp

let pixel (bmp:Bitmap) x y =
    let dest = System.Runtime.InteropServices.Marshal.AllocHGlobal(4)
    try
        bmp.CopyPixels(PixelRect(x,y,1,1),dest,4,4)
        System.Runtime.InteropServices.Marshal.ReadInt32 dest
    finally System.Runtime.InteropServices.Marshal.FreeHGlobal dest

let markers (original:Bitmap) (copied:Bitmap) =
    for x in [8;original.PixelSize.Width-10] do
        for y in [8;original.PixelSize.Height-10] do
            Assert.Equal(pixel original x y,pixel copied x y)

[<Fact>]
let T17_copy_native_and_overflow () = ui (fun () ->
    let w = show (newStore())
    click w "copyImage"
    Assert.Contains("空",(find "notice" w :?> TextBlock).Text)
    use img = synthetic 1920 1080 "#FAFAF9"
    paste w img
    let normal = copyImage w
    Assert.Equal(img.PixelSize,normal.PixelSize)
    markers img normal
    w.ZoomAt(0.38,Point(516.,320.))
    drag w (find "tile_rect" w |> center w) (position w 2010. 245.)
    let mark = w.Document.Items[1]
    let result = copyImage w
    Assert.Equal(PixelSize(int (ceil(mark.X+mark.W+mark.Weight/2.)),1080),result.PixelSize)
    markers img result
    let png = Rendering.png result
    evidence "17-overflow.png" png
    Assert.Single(selection w) |> ignore
    w.Width <- 930.
    pump()
    w.ZoomAt(2.3,Point(400.,300.))
    w.KeyPress(Key.Space,RawInputModifiers.None,PhysicalKey.Space," ")
    drag w (at w 200. 310.) (at w 410. 480.)
    w.KeyRelease(Key.Space,RawInputModifiers.None,PhysicalKey.Space," ")
    let again = copyImage w
    Assert.Equal<byte array>(png,Rendering.png again)
    w.Close())

let putText (w:MainWindow) p text =
    click w "tool_text"
    drag w p p
    let dlg = child w
    dlg.KeyTextInput text
    click dlg "commitText"

[<Fact>]
let T18_callouts_stay_independent () = ui (fun () ->
    let w = show (newStore())
    let p x y = at w x y
    putText w (p 322. 185.) "先输入邮箱地址"
    putText w (p 322. 276.) "再按提交按钮"
    let labels = w.Document.Items
    screenshot w "18-before.png"
    click w "tool_num"
    for y in [202.;293.] do drag w (p 280. y) (p 280. y)
    let one,two = w.Document.Items[2],w.Document.Items[3]
    Assert.Equal("1",one.Text)
    Assert.Equal("2",two.Text)
    press w Key.V RawInputModifiers.None
    drag w (p 280. 293.) (p 254. 293.)
    Assert.Equal(one,w.Document.Items[2])
    Assert.Equal(two.X-26.,w.Document.Items[3].X,2)
    Assert.Equal("2",w.Document.Items[3].Text)
    click w "tool_high"
    drag w (p 315. 276.) (p 456. 310.)
    click w "color4"
    let hi = w.Document.Items[4]
    let edge = p (hi.X+hi.W) (hi.Y+hi.H)
    drag w edge (edge+Vector(22.,4.))
    let marked = w.Document.Items
    Assert.Equal(hi.W+22.,marked[4].W,2)
    Assert.Equal(Widgets.colors[4],marked[4].Stroke)
    screenshot w "18-annotations.png"
    press w Key.Delete RawInputModifiers.None
    Assert.Equal<Item array>(labels,w.Document.Items[..1])
    press w Key.Z RawInputModifiers.Control
    Assert.Equal<Item array>(marked,w.Document.Items)
    press w Key.Y RawInputModifiers.Control
    let after = w.Document
    Assert.Equal(4,after.Items.Length)
    click w "tool_high"
    w.MouseDown(p 315. 190.,MouseButton.Left)
    w.MouseMove(p 389. 233.)
    press w Key.Escape RawInputModifiers.None
    w.MouseUp(p 389. 233.,MouseButton.Left)
    Assert.Equal(after,w.Document)
    w.Close())
