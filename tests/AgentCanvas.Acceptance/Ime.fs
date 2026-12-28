module AgentCanvas.Acceptance.Ime

open System
open System.Runtime.InteropServices
open System.Threading
open System.Windows.Automation
open AgentCanvas.Acceptance.Interop
open AgentCanvas.Acceptance.Automation

[<DllImport("user32.dll")>]
extern int GetKeyboardLayoutList(int count,[<Out>] nativeint[] items)
[<DllImport("user32.dll")>]
extern int16 GetAsyncKeyState(int key)
[<DllImport("user32.dll")>]
extern void keybd_event(byte key,byte scan,int flags,nativeint extra)

[<DllImport("user32.dll")>]
extern uint32 MapVirtualKey(uint32 key,uint32 mapType)

let private languageFor hwnd =
    let mutable pid = 0
    GetKeyboardLayout(GetWindowThreadProcessId(hwnd,&pid))

let requireForeground hwnd =
    check "Focus moved; keyboard operation stopped" (GetForegroundWindow()=hwnd)
    check "A modifier key is held" ([16;17;18;91;92] |> List.forall (fun key -> GetAsyncKeyState(key)>=0s))

let private key hwnd value =
    requireForeground hwnd
    let scan = byte(MapVirtualKey(uint32 value,0u))
    keybd_event(value,scan,0,0n)
    Thread.Sleep 20
    keybd_event(value,scan,2,0n)
    Thread.Sleep 94

// Sogou Wubi 86 first-level codes on the installed 0804 profile.
let private compose hwnd =
    for c in "KW" do
        key hwnd (byte c)
        Thread.Sleep 240
        key hwnd 32uy
        Thread.Sleep 210

let verify pid hwnd =
    openDrawing pid hwnd "文字输入"
    click hwnd "tool_text"
    clickCanvas hwnd 0.58 0.46
    let d = waitWindow pid "编辑文字"
    let entry = byId d "editor"
    let old = languageFor d
    let mutable switched = false
    let mutable toggled = false
    let chinese (value:string) = value="中人"
    try
        SetForegroundWindow d |> ignore
        entry.SetFocus()
        Thread.Sleep 520
        requireForeground d
        if keyboardLanguage d<>0x804 then
            let available = Array.zeroCreate<nativeint> 32
            GetKeyboardLayoutList(available.Length,available) |> ignore
            let cn = available |> Array.find (fun l -> int l &&& 0xFFFF=0x804)
            PostMessage(d,0x0050,0n,cn) |> ignore
            switched <- true
            waitFor "input language" (fun () -> keyboardLanguage d=0x804)
        check "not an empty test editor" (String.IsNullOrEmpty(value entry))
        compose d
        let retry () =
            let prior = value entry
            let asLatin = prior.Replace(" ","").Equals("kw",StringComparison.OrdinalIgnoreCase)
            let script = prior.ToCharArray() |> Array.map (fun c -> if int c>=0x4e00 then '汉' elif Char.IsLetter c then 'A' else '_')
            printfn "First input script: %s" (String script)
            requireForeground d
            System.Windows.Forms.SendKeys.SendWait("^a{BACKSPACE}")
            Thread.Sleep 130
            if asLatin then
                key d 16uy
                toggled <- not toggled
                Thread.Sleep 240
            compose d
        if not (chinese (value entry)) then retry()
        let actual = value entry
        if not(chinese actual) then
            use attempt = captureClient d
            attempt.Save(Sample.evidencePath "11-test-editor.png",Drawing.Imaging.ImageFormat.Png)
        check ("candidate not committed as expected, test input length = "+string actual.Length) (chinese actual)
        key d 50uy
        key d 13uy
        key d 51uy
        Thread.Sleep 130
        let result = (value entry).Replace("\r\n","\n")
        check "candidate duplicated or early submission" (result=actual+"2\n3" && IsWindowVisible d)
        printfn "Real Sogou Wubi 0804: candidate '%s' appears exactly once, number, line break and 3 preserved." actual
        use screenshot = captureClient d
        screenshot.Save(Sample.evidencePath "11-native.png",Drawing.Imaging.ImageFormat.Png)
    finally
        if GetForegroundWindow()=d && toggled then key d 16uy
        if IsWindow d && switched then PostMessage(d,0x0050,0n,old) |> ignore
    click d "commitText"
    waitFor "confirmed text" (fun () -> not(IsWindowVisible d))
