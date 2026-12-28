module AgentCanvas.Acceptance.Clipboard

open System
open System.Drawing
open System.Runtime.InteropServices
open System.Threading
open System.Windows.Automation
open AgentCanvas.Acceptance.Interop
open AgentCanvas.Acceptance.Automation

[<DllImport("user32.dll")>]
extern int EnumClipboardFormats(int format)
[<DllImport("user32.dll")>]
extern nativeint GetClipboardData(int format)
[<DllImport("user32.dll")>]
extern bool EmptyClipboard()
[<DllImport("user32.dll")>]
extern nativeint SetClipboardData(int format,nativeint data)
[<DllImport("ole32.dll")>]
extern nativeint OleDuplicateData(nativeint handle,int format,int flags)
[<DllImport("kernel32.dll")>]
extern nativeint GlobalFree(nativeint handle)
[<DllImport("gdi32.dll")>]
extern bool DeleteObject(nativeint handle)

let private locked owner f =
    waitFor "open clipboard" (fun () -> OpenClipboard owner)
    try f()
    finally CloseClipboard() |> ignore

// Only in memory. Drop duplicates once ownership has transferred back to Windows.
// Do not log formats or payloads. Leave clipboard changes by someone else in place.
type private Backup(owner:nativeint) =
    let mutable initial = 0
    let mutable test = None
    let blocks = Collections.Generic.Dictionary<int,nativeint>()
    let release () =
        for KeyValue(fmt,ptr) in blocks do
            if fmt=2 then DeleteObject ptr |> ignore else GlobalFree ptr |> ignore
        blocks.Clear()
    do
        try
            locked 0n (fun () ->
                let mutable f = EnumClipboardFormats 0
                while f<>0 do
                    if f<49152 && not (List.contains f [1;2;7;8;13;15;16;17]) then
                        failwith "Non-duplicable clipboard content, no change made"
                    let source = GetClipboardData f
                    check "Clipboard unavailable, not writing" (source<>0n)
                    let copy = OleDuplicateData(source,f,0)
                    check "Clipboard backup unavailable, not writing" (copy<>0n)
                    blocks.Add(f,copy)
                    f <- EnumClipboardFormats f
                initial <- GetClipboardSequenceNumber())
        with _ ->
            release()
            reraise()
    member _.Verify() =
        check "Clipboard changed while preparing" (GetClipboardSequenceNumber()=initial)
    member _.MarkTest sequence = test <- Some sequence
    interface IDisposable with
        member _.Dispose() =
            try
                match test with
                | Some sequence ->
                    locked owner (fun () ->
                        if GetClipboardSequenceNumber()=sequence then
                            check "Clipboard restore failed" (EmptyClipboard())
                            for f in blocks.Keys |> Seq.toArray do
                                check "Clipboard format restore failed" (SetClipboardData(f,blocks[f])<>0n)
                                blocks.Remove f |> ignore
                            printfn "Original clipboard restored."
                        else printfn "Newer clipboard content left unchanged.")
                | None -> ()
            finally release()

[<DllImport("kernel32.dll")>]
extern nativeint GlobalLock(nativeint source)
[<DllImport("kernel32.dll")>]
extern bool GlobalUnlock(nativeint source)
[<DllImport("kernel32.dll")>]
extern unativeint GlobalSize(nativeint source)
[<DllImport("user32.dll",CharSet=CharSet.Unicode)>]
extern int RegisterClipboardFormat(string format)

let private inspectFormat format f =
    locked 0n (fun () ->
        let block = GetClipboardData format
        if block=0n then false
        else
            let ptr = GlobalLock block
            try
                if ptr=0n then false
                else f ptr (int(GlobalSize block))
            finally GlobalUnlock block |> ignore)

let private markers = [8,8,0xEF4048;3830,8,0x159154;8,2150,0x245BC1;3830,2150,0xF19914]
let private inspectDib () =
    inspectFormat 8 (fun ptr bytes ->
        let header = Marshal.ReadInt32 ptr
        let w,h,bits = Marshal.ReadInt32(ptr,4),Marshal.ReadInt32(ptr,8),int(Marshal.ReadInt16(ptr,14))
        printfn "Native DIB %dx%d at %d bpp" w h bits
        if w<>3840 || abs h<>2160 || bits<>32 || bytes<header+w*abs h*4 then false
        else
            markers |> List.forall (fun (x,y,color) ->
                let offset = header + ((if h>0 then h-y-1 else y)*w+x)*4
                let value = Marshal.ReadInt32(ptr,offset) &&& 0xFFFFFF
                if value<>color then printfn "DIB marker %06X expected %06X" value color
                value=color))

let private sample image =
    image<>null && (image:Bitmap).Width=3840 && image.Height=2160 &&
        (markers |> List.forall (fun (x,y,rgb) -> (image.GetPixel(x,y).ToArgb() &&& 0xFFFFFF)=rgb))

let verify pid hwnd preview =
    openDrawing pid hwnd "批注演示"
    click hwnd "copyImage"
    let d = waitWindow pid "复制图片"
    let dst = byId d "copyToClipboard"
    let warning = "剪贴板不可用，请重试或保存 PNG。"
    let busy =
        locked 0n (fun () ->
            invoke dst
            findWithin 4000 "clipboard busy notice" (fun () ->
                if not(IsWindowVisible d) then Some false
                elif (tryGet d AutomationElement.NameProperty warning).IsSome then Some true
                else None))
    check "clipboard false positive" busy
    printfn "Busy clipboard reported correctly; preview still open."
    use original = new Backup(hwnd)
    original.Verify()
    invoke dst
    waitFor "successful retry" (fun () -> not (IsWindowVisible d))
    let sequence = GetClipboardSequenceNumber()
    original.MarkTest sequence
    use img = System.Windows.Forms.Clipboard.GetImage() :?> Bitmap
    if isNull img then printfn "WinForms bitmap unavailable"
    else printfn "WinForms bitmap %dx%d (marker %06X)" img.Width img.Height (img.GetPixel(8,8).ToArgb() &&& 0xFFFFFF)
    let dib = inspectDib()
    let png =
        inspectFormat (RegisterClipboardFormat "PNG") (fun ptr length ->
            let data = Array.zeroCreate<byte> length
            Marshal.Copy(ptr,data,0,length)
            use stream = new IO.MemoryStream(data)
            use image = new Bitmap(stream)
            sample image)
    printfn "Four-marker verification: WinForms=%b, DIB=%b, PNG=%b" (sample img) dib png
    if sample img || png || dib then original.MarkTest (GetClipboardSequenceNumber())
    check "4K native clipboard dimensions or markers differ" (png || dib)
    preview (GetClipboardSequenceNumber())
    check "4K DIB/PNG/WinForms markers differ" (dib && png && sample img)
