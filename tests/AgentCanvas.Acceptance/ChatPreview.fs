module AgentCanvas.Acceptance.ChatPreview

open System
open System.Diagnostics
open System.Drawing
open System.Runtime.InteropServices
open System.Threading
open System.Windows.Automation
open AgentCanvas.Acceptance.Interop
open AgentCanvas.Acceptance.Automation

[<DllImport("user32.dll")>]
extern bool ScreenToClient(nativeint hwnd,Point& point)

[<DllImport("user32.dll")>]
extern nativeint WindowFromPoint(Point p)

let private focus hwnd =
    SetForegroundWindow hwnd |> ignore
    waitFor "foreground test window" (fun () -> GetForegroundWindow()=hwnd)

let private openBlankWindow pid main =
    let before = windows pid |> Set.ofArray
    focus main
    let file = named main "文件"
    let menu = file.GetCurrentPattern(ExpandCollapsePattern.Pattern) :?> ExpandCollapsePattern
    check "file menu already in use" (menu.Current.ExpandCollapseState=ExpandCollapseState.Collapsed)
    menu.Expand()
    try pressLabel main "新建窗口"
    finally
        try if menu.Current.ExpandCollapseState=ExpandCollapseState.Expanded then menu.Collapse()
        with :? ElementNotAvailableException -> ()
    findWithin 10000 "fresh Codex window" (fun () ->
        windows pid |> Array.tryFind (fun h ->
            let mutable r = Area()
            not(before.Contains h) && IsWindowVisible h && GetClientRect(h,&r) && r.Right>630 && r.Bottom>430))

let private controls hwnd kind =
    (root hwnd).FindAll(TreeScope.Descendants,PropertyCondition(AutomationElement.ControlTypeProperty,kind))
    |> Seq.cast<AutomationElement>

let private blankEditor hwnd =
    let editor =
        findWithin 12000 "empty chat composer" (fun () ->
            controls hwnd ControlType.Edit |> Seq.tryFind (fun e ->
                e.Current.ClassName.Contains("ProseMirror") && not e.Current.IsOffscreen))
    check "not an empty draft" (String.IsNullOrWhiteSpace(value editor))
    editor

let private actionable (e:AutomationElement) =
    let mutable pattern : obj = null
    try
        if e.TryGetCurrentPattern(InvokePattern.Pattern,&pattern) then Some (pattern :?> InvokePattern)
        else None
    with :? ElementNotAvailableException -> None

let private selectThumbnail hwnd useInvoke (thumb:AutomationElement) =
    let r = thumb.Current.BoundingRectangle
    let parent = TreeWalker.ControlViewWalker.GetParent thumb
    let ptype = parent.Current.ControlType.ProgrammaticName
    let pbounds = parent.Current.BoundingRectangle
    printfn "Attachment parent %s %.0fx%.0f" ptype pbounds.Width pbounds.Height
    let action =
        actionable thumb
        |> Option.orElseWith (fun () ->
            if pbounds.Width<=440. && pbounds.Height<=320. && parent.Current.ControlType=ControlType.Button then
                actionable parent
            else None)
    match action with
    | Some control when useInvoke ->
        printfn "Opening preview through UI Automation."
        try control.Invoke()
        with :? ElementNotAvailableException -> printfn "Preview control was replaced."
    | _ ->
        printfn "Opening the thumbnail at its client position."
        let mutable p = Point(int(r.Left+r.Width*0.5),int(r.Top+r.Height*0.5))
        let h = WindowFromPoint p
        check "thumbnail not in test window" (pidOf h=pidOf hwnd)
        check "thumbnail location" (ScreenToClient(h,&p))
        Ime.requireForeground hwnd
        let position = p.X ||| (p.Y <<< 16)
        post h 0x0200 0 position
        Thread.Sleep 110
        post h 0x0201 1 position
        Thread.Sleep 78
        post h 0x0202 0 position

// Save only the large matching 16:9 synthetic image. Never write the chat
// window, title, sidebar or draft to disk.
let private savePreview hwnd =
    use view = captureClient hwnd
    let mutable l,t,r,b = view.Width,view.Height,0,0
    for y in 0..4..view.Height-1 do
        for x in 0..4..view.Width-1 do
            let c = view.GetPixel(x,y)
            if abs(int c.R - 239)<=1 && abs(int c.G - 244)<=1 && abs(int c.B - 251)<=1 then
                l <- min x l
                r <- max x r
                t <- min y t
                b <- max y b
    let w,h = r-l,b-t
    if w>=660 && h>=360 && abs(float w/float h - 16./9.)<0.04 then
        use cropped = view.Clone(Rectangle(l,t,w,h),Imaging.PixelFormat.Format24bppRgb)
        let near x =
            let colors =
                [for i in -5..5 do
                    for j in -2..2 do
                        yield cropped.GetPixel(int (float w*(x+float i*0.005)),int (float h*(0.5+float j*0.008)))]
            colors |> List.filter (fun c -> abs(int c.B-236)<30 && int c.G<130 && int c.R<165) |> List.length
        check "synthetic buttons not detected" (near 0.25>=12 && near 0.68>=12)
        cropped.Save(Sample.evidencePath "19-chat.png",Imaging.ImageFormat.Png)
        printfn "Verified preview region %d x %d in Codex." w h
        true
    else
        printfn "No matching preview yet (color extent %d x %d)." w h
        false

let private paste hwnd sequence =
    let editor = blankEditor hwnd
    let before = controls hwnd ControlType.Image |> Seq.map (fun e -> e.GetRuntimeId()) |> Set.ofSeq
    focus hwnd
    editor.SetFocus()
    Thread.Sleep 160
    Ime.requireForeground hwnd
    check "target editor did not get focus" (editor.Current.HasKeyboardFocus && String.IsNullOrWhiteSpace(value editor))
    check "clipboard changed" (GetClipboardSequenceNumber()=sequence)
    System.Windows.Forms.SendKeys.SendWait("^v")
    let findThumb () =
        findWithin 5500 "pasted attachment thumbnail" (fun () ->
            let box = editor.Current.BoundingRectangle
            controls hwnd ControlType.Image |> Seq.sortByDescending (fun e -> e.Current.BoundingRectangle.Width) |> Seq.tryFind (fun e ->
                let r = e.Current.BoundingRectangle
                not(before.Contains(e.GetRuntimeId())) && not e.Current.IsOffscreen &&
                r.Width>=86. && r.Height>=78. && r.Width<460. && r.Height<350. &&
                r.Left>=box.Left-130. && r.Left<box.Right && r.Top>box.Top-430. && r.Top<box.Bottom+70.))
    Thread.Sleep 750
    let thumb = findThumb()
    let r = thumb.Current.BoundingRectangle
    printfn "Pasted test attachment (%.0f x %.0f thumbnail)." r.Width r.Height
    let mutable opened = false
    try
        for useInvoke in [true;false] do
            if not opened then
                try
                    selectThumbnail hwnd useInvoke (findThumb())
                    Thread.Sleep 780
                    opened <- savePreview hwnd
                with :? ElementNotAvailableException ->
                    Thread.Sleep 480
                    opened <- savePreview hwnd
        check "thumbnail did not open" opened
    finally
        if hwnd=GetForegroundWindow() then
            Ime.requireForeground hwnd
            System.Windows.Forms.SendKeys.SendWait("{ESC}")
            Thread.Sleep 380
        let tryRemove () =
            try
                let remove =
                    controls hwnd ControlType.Button
                    |> Seq.tryFind (fun e ->
                        let name = e.Current.Name
                        ["移除附件";"移除图片";"移除图像";"删除图片";"删除附件";"Remove image";"Remove attachment"]
                        |> List.exists (fun prefix -> not(isNull name) && name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)))
                match remove with
                | Some button ->
                    invoke button
                    printfn "Test attachment removed."
                    true
                | None -> false
            with :? ElementNotAvailableException -> false
        if not(tryRemove()) && GetForegroundWindow()=hwnd then
            // Remove the test attachment only from this empty, unsent composer.
            try
                let box = blankEditor hwnd
                let stillVisible =
                    controls hwnd ControlType.Image
                    |> Seq.exists (fun e ->
                        let size = e.Current.BoundingRectangle
                        not(before.Contains(e.GetRuntimeId())) && size.Width>85. && size.Height>78.)
                if stillVisible then
                    box.SetFocus()
                    Thread.Sleep 120
                    Ime.requireForeground hwnd
                    if box.Current.HasKeyboardFocus && String.IsNullOrWhiteSpace(value box) then
                        System.Windows.Forms.SendKeys.SendWait("{BACKSPACE}")
                        Thread.Sleep 200
                        printfn "Cleared test attachment from the empty composer."
            with :? ElementNotAvailableException -> ()

let run sequence =
    let app =
        Process.GetProcessesByName("ChatGPT")
        |> Array.find (fun p -> p.MainWindowHandle<>0n && p.MainModule.FileName.Contains("OpenAI.Codex"))
    let pid = app.Id
    let main = app.MainWindowHandle
    let handle = openBlankWindow pid main
    try
        focus handle
        paste handle sequence
    finally
        if IsWindow handle && pidOf handle=pid then
            post handle 0x0010 0 0
            waitFor "test chat window closed" (fun () -> not (IsWindowVisible handle))
