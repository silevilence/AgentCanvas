namespace AgentCanvas

open System
open System.ComponentModel
open System.Runtime.InteropServices
open Avalonia
open Avalonia.Media.Imaging
open Avalonia.Platform

/// Some Windows consumers use GDI's automatically converted CF_BITMAP even
/// when PNG is present. Use a bottom-up DIB for those consumers.
module WinClipboard =
    module private Api =
        [<DllImport("user32.dll",SetLastError=true)>]
        extern bool OpenClipboard(nativeint owner)
        [<DllImport("user32.dll",SetLastError=true)>]
        extern bool EmptyClipboard()
        [<DllImport("user32.dll",SetLastError=true)>]
        extern bool CloseClipboard()
        [<DllImport("user32.dll",SetLastError=true)>]
        extern nativeint SetClipboardData(int format,nativeint handle)
        [<DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)>]
        extern int RegisterClipboardFormat(string format)
        [<DllImport("kernel32.dll",SetLastError=true)>]
        extern nativeint GlobalAlloc(int flags,unativeint size)
        [<DllImport("kernel32.dll",SetLastError=true)>]
        extern nativeint GlobalLock(nativeint handle)
        [<DllImport("kernel32.dll")>]
        extern bool GlobalUnlock(nativeint handle)
        [<DllImport("kernel32.dll")>]
        extern nativeint GlobalFree(nativeint handle)
    open Api

    let private require result =
        if result=0n then raise(Win32Exception(Marshal.GetLastWin32Error()))
        result

    // Windows takes ownership only after a successful SetClipboardData.
    type private Block(size:int) =
        let mutable handle = GlobalAlloc(2,unativeint size) |> require
        member _.Write fill =
            let p = GlobalLock handle |> require
            try fill p
            finally GlobalUnlock handle |> ignore
        member _.Transfer format =
            SetClipboardData(format,handle) |> require |> ignore
            handle <- 0n
        interface IDisposable with
            member _.Dispose() = if handle<>0n then GlobalFree handle |> ignore

    let private header = 40
    let dibSize (size:PixelSize) = header + size.Width*size.Height*4

    let fillDib (bitmap:Bitmap) address =
        let size = bitmap.PixelSize
        let stride = size.Width*4
        let info = [|header;size.Width;size.Height;(32 <<< 16) ||| 1;0;stride*size.Height;0;0;0;0|]
        Marshal.Copy(info,0,address,info.Length)
        let pixels = IntPtr.Add(address,header)
        use dest =
            { new ILockedFramebuffer with
                member _.Size = size
                member _.Dpi = Vector(96.,96.)
                member _.Address = pixels
                member _.Format = PixelFormat.Bgra8888
                member _.AlphaFormat = AlphaFormat.Opaque
                member _.RowBytes = stride
                member _.Dispose() = () }
        bitmap.CopyPixels dest
        let top,bottom = Array.zeroCreate<byte> stride,Array.zeroCreate<byte> stride
        for row in 0 .. size.Height/2-1 do
            let a,b = IntPtr.Add(pixels,stride*row),IntPtr.Add(pixels,stride*(size.Height-1-row))
            Marshal.Copy(a,top,0,stride)
            Marshal.Copy(b,bottom,0,stride)
            Marshal.Copy(top,0,b,stride)
            Marshal.Copy(bottom,0,a,stride)

    let publish owner (bitmap:Bitmap) = task {
        let bytes = Rendering.png bitmap
        let format = RegisterClipboardFormat "PNG"
        if format=0 then raise(Win32Exception(Marshal.GetLastWin32Error()))
        use dib = new Block(dibSize bitmap.PixelSize)
        use png = new Block(bytes.Length)
        dib.Write (fillDib bitmap)
        png.Write (fun p -> Marshal.Copy(bytes,0,p,bytes.Length))
        let mutable opened = OpenClipboard owner
        for _ in 1..6 do
            if not opened then
                do! Threading.Tasks.Task.Delay 60
                opened <- OpenClipboard owner
        if not opened then raise(Win32Exception(Marshal.GetLastWin32Error()))
        try
            if not(EmptyClipboard()) then raise(Win32Exception(Marshal.GetLastWin32Error()))
            dib.Transfer 8
            png.Transfer format
        finally CloseClipboard() |> ignore
    }
