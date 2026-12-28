module AgentCanvas.Acceptance.Automation

open System
open System.Windows.Automation
open System.Threading
open AgentCanvas.Acceptance.Interop

let root hwnd = AutomationElement.FromHandle hwnd

let tryGet hwnd (property:AutomationProperty) value =
    try
        let control = (root hwnd).FindFirst(TreeScope.Descendants,PropertyCondition(property,value))
        Option.ofObj control
    with
    | :? ElementNotAvailableException -> None
    | :? InvalidOperationException -> None

let named hwnd name = findWithin 4800 ("control "+name) (fun () -> tryGet hwnd AutomationElement.NameProperty name)
let byId hwnd id = findWithin 4800 ("control "+id) (fun () -> tryGet hwnd AutomationElement.AutomationIdProperty id)

let invoke (control:AutomationElement) =
    let pattern = control.GetCurrentPattern(InvokePattern.Pattern) :?> InvokePattern
    pattern.Invoke()
    Thread.Sleep 125

let click hwnd id = invoke (byId hwnd id)
let pressLabel hwnd name = invoke (named hwnd name)

let value (control:AutomationElement) =
    let pattern = control.GetCurrentPattern(ValuePattern.Pattern) :?> ValuePattern
    pattern.Current.Value

let closeDialog hwnd =
    post hwnd 0x0010 0 0
    waitFor "dialog closed" (fun () -> not(IsWindowVisible hwnd))

let dismissApp pid hwnd =
    post hwnd 0x0010 0 0
    let result =
        findWithin 4000 "close confirmation" (fun () ->
            if not(IsWindow hwnd) then Some None
            else byTitle pid "退出 AgentCanvas" |> Option.map Some)
    result |> Option.iter (fun dialog -> pressLabel dialog "退出并停止")

let openDrawing pid hwnd title =
    click hwnd "documents"
    let d = waitWindow pid "画布与最近记录"
    let button =
        findWithin 3500 ("recent drawing "+title) (fun () ->
            ["     "+title;"✓  "+title;title] |> List.tryPick (tryGet d AutomationElement.NameProperty))
    invoke button
    waitFor "recent list closed" (fun () -> not(IsWindowVisible d))
    let actual = (byId hwnd "documents").Current.Name
    check ("wrong active drawing: "+title) (actual.StartsWith title)
