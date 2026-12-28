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

[<Fact>]
let T19_4k_crossed_strokes_labels_and_clipboard () = ui (fun () ->
    let w = show (newStore())
    use baseImage = synthetic 3840 2160 "#EFF4FB"
    evidence "19-original.png" (Rendering.png baseImage)
    let watch = Diagnostics.Stopwatch.StartNew()
    paste w baseImage
    let pasted = watch.ElapsedMilliseconds
    let background = Assert.Single w.Document.Items
    Assert.True(background.Background && background.Locked)
    w.ZoomAt(0.22,Point(520.,360.))
    let p = position w
    click w "tool_rect"
    drag w (p 788. 990.) (p 1130. 1170.)
    let rect = w.Document.Items[1]
    Assert.Equal(788.,rect.X,2)
    Assert.Equal(342.,rect.W,2)
    click w "tool_arrow"
    drag w (p 1400. 734.) (p 1110. 980.)
    click w "tool_num"
    for x in [662.;2304.] do drag w (p x 1080.) (p x 1080.)
    press w Key.V RawInputModifiers.None
    putText w (p 1350. 562.) "先确认，再保存"
    click w "tool_high"
    drag w (p 1360. 583.) (p 1810. 655.)
    click w "tool_pen"
    drag w (p 2382. 938.) (p 2840. 1219.)
    drag w (p 2382. 1219.) (p 2840. 938.)
    press w Key.V RawInputModifiers.None
    let items = w.Document.Items
    let one,two = items[7],items[8]
    Assert.Equal("pen",one.Kind)
    Assert.Equal("pen",two.Kind)
    let a = p 2382. 938.
    let b = p 2382. 1219.
    watch.Restart()
    drag w a a
    press w Key.Delete RawInputModifiers.None
    let removed = watch.ElapsedMilliseconds
    Assert.DoesNotContain(one,w.Document.Items)
    Assert.Contains(two,w.Document.Items)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal<Item array>(items,w.Document.Items)
    for pt,target in [a,one;b,two] do
        drag w pt pt
        Assert.Equal<string list>([target.Id],selection w)
    Assert.Equal(background,w.Document.Items[0])
    Assert.Equal("1",items[3].Text)
    Assert.Equal("2",items[4].Text)
    Assert.Equal("先确认，再保存",items[5].Text)
    screenshot w "19-workspace.png"
    watch.Restart()
    let copy = copyImage w
    let copied = watch.ElapsedMilliseconds
    Assert.Equal(PixelSize(3840,2160),copy.PixelSize)
    markers baseImage copy
    let raw = Rendering.png copy
    evidence "19-annotated.png" raw
    let timing = $"paste_ms={pasted} delete_ms={removed} preview_copy_readback_ms={copied}"
    evidence "19-timing.txt" (Text.Encoding.UTF8.GetBytes timing)
    w.Fit()
    let normal = copyImage w
    Assert.Equal<byte array>(raw,Rendering.png normal)
    Assert.True(items[5].FontSize*0.22>=11. && items[3].W*0.22>=21.,"4K fit should keep labels and badges legible")
    w.Close())

[<Fact>]
let T15_grouping_non_adjacent_objects_keeps_occlusion () = ui (fun () ->
    let root = newStore()
    let w = show root
    for x,color in [212.,"color5";268.,"color3";404.,"color2"] do
        drag w (find "tile_rect" w |> center w) (at w x 267.)
        click w color
        click w "fill"
        click w "fill"
    let before = w.Document.Items
    let png = Rendering.png (copyImage w)
    let a = at w 179. 265.
    let c = at w 404. 265.
    drag w a a
    modified w RawInputModifiers.Shift c c
    click w "group"
    Assert.Equal(2,w.Document.Items.Length)
    Assert.Equal<byte array>(png,Rendering.png (copyImage w))
    w.Close()
    let r = show root
    let p = position r
    let overlap = p 234. 264.
    drag r overlap overlap
    Assert.Equal<string list>([before[1].Id],selection r)
    let right = p 404. 265.
    drag r right right
    click r "ungroup"
    Assert.Equal<string array>((before |> Array.map _.Id),(r.Document.Items |> Array.map _.Id))
    Assert.Equal<byte array>(png,Rendering.png (copyImage r))
    r.Close())

[<Fact>]
let T16_paste_choices_keep_current_marks_and_old_drawing () = ui (fun () ->
    let w = show (newStore())
    let tile = find "tile_rect" w |> center w
    drag w tile (at w 302. 217.)
    let mark = Assert.Single w.Document.Items
    let original = w.Document
    use a = synthetic 720 480 "#E2E6F7"
    use b = synthetic 880 540 "#DDF4EC"
    paste w a
    click (child w) "cancelPaste"
    Assert.Equal(original,w.Document)
    paste w a
    click (child w) "pasteBackground"
    let annotated = w.Document
    Assert.Equal(mark,annotated.Items[1])
    Assert.True(annotated.Items[0].Locked)
    paste w b
    screenshot (child w) "16-choices.png"
    click (child w) "pasteBackground"
    let replacement = w.Document
    Assert.Equal(2,replacement.Items.Length)
    Assert.Equal(mark,replacement.Items[1])
    Assert.True(replacement.Items[0].Locked)
    Assert.Equal(880.,replacement.Items[0].W)
    Assert.NotEqual<string>(annotated.Items[0].Asset,replacement.Items[0].Asset)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal<Item array>(annotated.Items,w.Document.Items)
    let before = w.Document
    paste w b
    click (child w) "pasteNew"
    Assert.NotEqual<string>(original.Id,w.Document.Id)
    let bg = Assert.Single w.Document.Items
    Assert.True(bg.Background && bg.Locked)
    Assert.Equal(880.,bg.W)
    w.OpenDocument original.Id
    Assert.Equal(before,w.Document)
    w.Close())

[<Fact>]
let T16_paste_id_opens_frozen_or_live_without_changing_bad_input () = ui (fun () ->
    let w = show (newStore())
    drag w (find "tile_rect" w |> center w) (at w 275. 234.)
    let doc = w.Document
    let ro,rw = w.Share(),w.ShareEditable()
    w.Rename "修改后的画布"
    let live = w.Document
    w.NewDocument "其它画布"
    let pasteId value =
        w.Clipboard.SetTextAsync(value).GetAwaiter().GetResult()
        press w Key.V RawInputModifiers.Control
    pasteId ("  "+ro+"  ")
    Assert.True(w.IsReadOnly)
    Assert.Equal(doc,w.Document)
    pasteId "AC-RO-BAD"
    Assert.Contains("无效",(find "notice" w :?> TextBlock).Text)
    Assert.Equal(doc,w.Document)
    pasteId rw
    Assert.False(w.IsReadOnly)
    Assert.Equal(live,w.Document)
    w.Close())

[<Fact>]
let T16_moveable_paste_and_delayed_selection () = ui (fun () ->
    let w = show (newStore())
    use image = synthetic 720 480 "#DDF4EC"
    use stream = new IO.MemoryStream(Rendering.png image)
    use decoded = AgentCanvas.Images.decodeFile stream
    Assert.Equal(image.PixelSize,decoded.PixelSize)
    use bad = new IO.MemoryStream([|0uy;1uy;2uy|])
    Assert.Throws<CanvasError>(fun () -> AgentCanvas.Images.decodeFile bad |> ignore) |> ignore
    paste w image
    let doc = w.Document
    paste w image
    click (child w) "pasteMovable"
    let item = w.Document.Items[1]
    Assert.False(item.Locked || item.Background)
    Assert.Equal(doc.Items[0],w.Document.Items[0])
    paste w image
    w.Rename "画布已变"
    let before = w.Document
    click (child w) "pasteBackground"
    Assert.Equal(before,w.Document)
    Assert.Contains("画布已变化",(find "notice" w :?> TextBlock).Text)
    w.Close())

[<Fact>]
let T17_windows_dib_is_bottom_up_and_matches_png () = ui (fun () ->
    use source = synthetic 543 315 "#E3EEF8"
    let size = source.PixelSize
    let data = Runtime.InteropServices.Marshal.AllocHGlobal(WinClipboard.dibSize size)
    try
        WinClipboard.fillDib source data
        let read n = Runtime.InteropServices.Marshal.ReadInt32(data,n)
        Assert.Equal(40,read 0)
        Assert.Equal(543,read 4)
        Assert.Equal(315,read 8)
        Assert.Equal(32,(read 12) >>> 16)
        for x,y in [8,8;535,8;8,307;535,307;270,157] do
            let offset = 40+4*((size.Height-1-y)*size.Width+x)
            Assert.Equal(pixel source x y &&& 0xFFFFFF,read offset &&& 0xFFFFFF)
    finally Runtime.InteropServices.Marshal.FreeHGlobal data)
