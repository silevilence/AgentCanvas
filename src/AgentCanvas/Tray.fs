namespace AgentCanvas

open Avalonia.Controls
open Avalonia.Threading

/// One tray item owns the same window until the user explicitly quits.
type TraySession(window:MainWindow) as this =
    let tray = new TrayIcon()
    let menu = NativeMenu()
    let add label action =
        let choice = NativeMenuItem(Header=label)
        choice.Click.Add(fun _ -> action())
        menu.Items.Add choice
    let mutable exiting = false
    let mutable active = true
    let mutable confirming = false
    let mutable previous = WindowState.Normal
    let refresh () =
        tray.ToolTipText <- if window.Server.Running then "AgentCanvas · MCP 已开启" else "AgentCanvas · MCP 已关闭"
    do
        use stream = typeof<TraySession>.Assembly.GetManifestResourceStream("AgentCanvas.ico")
        let icon = WindowIcon(stream)
        window.Icon <- icon
        tray.Icon <- icon
        add "打开 AgentCanvas" this.Restore
        add "退出并停止 MCP" this.Exit
        tray.Menu <- menu
        tray.Clicked.Add(fun _ -> this.Restore())
        window.Server.Changed.Add refresh
        refresh()
        tray.IsVisible <- true
        window.PropertyChanged.Add(fun e ->
            if e.Property=Window.WindowStateProperty then
                if window.WindowState=WindowState.Minimized then
                    Dispatcher.UIThread.Post(fun () ->
                        if active && window.WindowState=WindowState.Minimized then this.Minimize())
                else previous <- window.WindowState)
        window.Closing.Add(fun e ->
            if not exiting && not e.Cancel && window.Server.Running && e.CloseReason<>WindowCloseReason.OSShutdown then
                e.Cancel <- true
                if not confirming then
                    confirming <- true
                    Dispatcher.UIThread.Post(fun () ->
                        let d = Dialogs.window "退出 AgentCanvas"
                        d.Closed.Add(fun _ -> confirming <- false)
                        Dialogs.show window d [
                            Dialogs.text "退出将停止本机 MCP 服务。最小化到托盘可继续让 Agent 用图。"
                            Dialogs.row [
                                Dialogs.button "取消" d.Close
                                Dialogs.button "最小化到托盘" (fun () -> d.Close(); this.Minimize())
                                Dialogs.button "退出并停止" (fun () -> d.Close(); this.Exit())
                            ]
                        ]))
        window.Closed.Add(fun _ ->
            active <- false
            tray.IsVisible <- false
            tray.Dispose())

    member _.Status = tray.ToolTipText
    member _.Active = active
    member _.Minimize() =
        if active then window.Hide()

    member _.Restore() =
        if active then
            if not window.IsVisible then window.Show()
            window.WindowState <- previous
            window.Activate()

    member _.Exit() =
        if active then
            exiting <- true
            window.Close()
            if active then
                exiting <- false
                this.Restore()
