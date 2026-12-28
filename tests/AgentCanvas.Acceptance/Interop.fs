module AgentCanvas.Acceptance.Interop

open System
open System.Text
open System.Runtime.InteropServices
open System.Diagnostics
open System.Threading

[<Struct;StructLayout(LayoutKind.Sequential)>]
type Area =
    val mutable X:int
    val mutable Y:int
    val mutable Right:int
    val mutable Bottom:int

[<Struct;StructLayout(LayoutKind.Sequential)>]
type TrayId =
    val mutable Size:int
    val mutable Handle:nativeint
    val mutable Id:int
    val mutable Guid:Guid

[<Struct;StructLayout(LayoutKind.Sequential)>]
type LastInput =
    val mutable Size:int
    val mutable Time:uint32

type Enumerate = delegate of nativeint * nativeint -> bool
[<DllImport("user32.dll")>]
extern bool EnumWindows(Enumerate cb,nativeint param)
[<DllImport("user32.dll")>]
extern int GetWindowThreadProcessId(nativeint hwnd,int& pid)
[<DllImport("user32.dll",CharSet=CharSet.Unicode)>]
extern int GetWindowText(nativeint hwnd,StringBuilder title,int max)
[<DllImport("user32.dll")>]
extern bool IsWindowVisible(nativeint hwnd)
[<DllImport("user32.dll")>]
extern bool IsWindow(nativeint hwnd)
[<DllImport("user32.dll")>]
extern nativeint GetForegroundWindow()
[<DllImport("user32.dll")>]
extern bool SetForegroundWindow(nativeint hwnd)
[<DllImport("user32.dll")>]
extern bool GetLastInputInfo(LastInput& info)
[<DllImport("user32.dll")>]
extern bool PostMessage(nativeint hwnd,int msg,nativeint w,nativeint l)
[<DllImport("user32.dll")>]
extern bool GetClientRect(nativeint hwnd,Area& rect)
[<DllImport("user32.dll")>]
extern bool SetProcessDpiAwarenessContext(nativeint context)
[<DllImport("user32.dll")>]
extern bool PrintWindow(nativeint hwnd,nativeint hdc,int flags)
[<DllImport("user32.dll")>]
extern nativeint GetKeyboardLayout(int thread)
[<DllImport("shell32.dll")>]
extern int Shell_NotifyIconGetRect(TrayId& key,Area& rect)
[<DllImport("user32.dll")>]
extern bool OpenClipboard(nativeint owner)
[<DllImport("user32.dll")>]
extern bool CloseClipboard()
[<DllImport("user32.dll")>]
extern int GetClipboardSequenceNumber()

let check what ok = if not ok then failwith what

let findWithin ms what attempt =
    let watch = Stopwatch.StartNew()
    let mutable result = None
    while result.IsNone && watch.ElapsedMilliseconds<int64 ms do
        result <- attempt()
        if result.IsNone then Thread.Sleep 70
    match result with
    | Some x -> x
    | None -> failwith ("Timeout: "+what)

let waitFor name f = findWithin 7000 name (fun () -> if f() then Some () else None)

let pidOf window =
    let mutable id = 0
    GetWindowThreadProcessId(window,&id) |> ignore
    id

let windows pid =
    let matches = ResizeArray<nativeint>()
    EnumWindows(Enumerate(fun h _ ->
        if pidOf h=pid then matches.Add h
        true),0n) |> ignore
    matches.ToArray()

let windowTitle hwnd =
    let buffer = StringBuilder(180)
    GetWindowText(hwnd,buffer,buffer.Capacity) |> ignore
    buffer.ToString()

let byTitle pid title =
    windows pid |> Array.tryFind (fun h -> IsWindowVisible h && windowTitle h=title)

let waitWindow pid title =
    findWithin 12000 title (fun () -> byTitle pid title)

let trayInfo handle id =
    let mutable target = TrayId(Size=Marshal.SizeOf<TrayId>(),Handle=handle,Id=id)
    let mutable rect = Area()
    let result = Shell_NotifyIconGetRect(&target,&rect)
    result,rect

let findTray pid =
    findWithin 5000 "Windows tray entry" (fun () ->
        windows pid |> Array.tryFind (fun h ->
            let hr,_ = trayInfo h 1
            let absent,_ = trayInfo h 20001
            hr>=0 && absent<0))

let post handle msg a b =
    check "PostMessage failed" (PostMessage(handle,msg,nativeint (a:int),nativeint (b:int)))

let clickCanvas hwnd x y =
    let mutable r = Area()
    check "Canvas unavailable" (GetClientRect(hwnd,&r))
    let px = int (float r.Right*x)
    let py = int (float r.Bottom*y)
    let point = px ||| (py <<< 16)
    post hwnd 0x0200 0 point
    post hwnd 0x0201 1 point
    post hwnd 0x0202 0 point

let keyboardLanguage hwnd =
    let mutable pid = 0
    int (GetKeyboardLayout(GetWindowThreadProcessId(hwnd,&pid))) &&& 0xFFFF

let idleTime () =
    let mutable info = LastInput(Size=Marshal.SizeOf<LastInput>())
    if GetLastInputInfo(&info) then (uint32 Environment.TickCount - info.Time) else 0u

let captureClient hwnd =
    let mutable rect = Area()
    check "No test window" (GetClientRect(hwnd,&rect))
    let bmp = new Drawing.Bitmap(rect.Right,rect.Bottom)
    use g = Drawing.Graphics.FromImage bmp
    let hdc = g.GetHdc()
    try check "Failed to capture test window" (PrintWindow(hwnd,hdc,3))
    finally g.ReleaseHdc(hdc)
    bmp
