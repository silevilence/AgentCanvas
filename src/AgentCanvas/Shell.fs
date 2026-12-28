namespace AgentCanvas

open System

open Avalonia
open Avalonia.Controls
open Avalonia.Input
open Avalonia.Layout
open Avalonia.Media
open Avalonia.FuncUI
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Hosts
open Avalonia.FuncUI.Types

type Command = Documents | New | Retry | Pair

module Shell =
    let heading (text:string) (size:float) =
        TextBlock.create [
            TextBlock.text text
            TextBlock.fontSize size
            TextBlock.fontWeight FontWeight.SemiBold
            TextBlock.verticalAlignment VerticalAlignment.Center
        ]

    let action name label invoke =
        Button.create [
            Button.name name
            Button.content (label:string)
            Button.verticalAlignment VerticalAlignment.Center
            Button.onClick (fun _ -> invoke())
        ]

    let view (doc:Document) (board:Board) unsaved (mcp:string) dispatch : IView =
        DockPanel.create [
            DockPanel.background "White"
            DockPanel.children [
                Border.create [
                    Border.dock Dock.Top
                    Border.borderBrush "#E6E7ED"
                    Border.borderThickness (Thickness(0.,0.,0.,1.))
                    Border.height 64.
                    Border.padding (Thickness(20.,0.))
                    Border.child (StackPanel.create [
                        StackPanel.orientation Orientation.Horizontal
                        StackPanel.spacing 30.
                        StackPanel.children [
                            heading "AgentCanvas" 20.
                            action "documents" (doc.Title + "  ⌄") (fun () -> dispatch Documents)
                            action "new" "＋" (fun () -> dispatch New)
                            action "mcp" mcp (fun () -> dispatch Pair)
                            if unsaved then action "retry" "未保存 · 重试" (fun () -> dispatch Retry)
                        ]
                    ])
                ]
                StackPanel.create [
                    StackPanel.dock Dock.Left
                    StackPanel.width 212.
                    StackPanel.spacing 14.
                    StackPanel.margin (Thickness 12.)
                    StackPanel.children [
                        heading "图形库" 16.
                        Border.create [
                            Border.name "tile_rect"
                            Border.background "#F6F6FA"
                            Border.cornerRadius 8.
                            Border.padding 12.
                            Border.onPointerPressed (fun e -> board.BeginPlace(Scene.rectangle 0. 0.,e))
                            Border.child (heading "矩形" 14.)
                        ]
                    ]
                ]
                ContentControl.create [
                    ContentControl.horizontalContentAlignment HorizontalAlignment.Stretch
                    ContentControl.verticalContentAlignment VerticalAlignment.Stretch
                    ContentControl.content (board :> obj)
                ]
            ]
        ]

type MainWindow(root:string) as this =
    inherit HostWindow()
    let store = new Store(root)
    let server = LocalServer(store)
    let mutable mcpError = false
    let mutable unsaved = false
    let mutable doc =
        match store.Recent |> Array.tryHead with
        | Some r -> store.Load r.Key
        | None ->
            let d = Scene.empty "未命名画布"
            store.Save d
            d
    let board = Board((fun () -> doc),(fun items -> this.Commit items),(fun () -> this.Refresh()))
    do
        this.Title <- "AgentCanvas"
        this.Width <- 1280.
        this.Height <- 800.
        this.MinWidth <- 900.
        this.MinHeight <- 560.
        this.WindowStartupLocation <- WindowStartupLocation.CenterScreen
        this.Opened.Add(fun _ ->
            if store.GetSetting("enabled","0")="1" then
                task {
                    try do! server.Start(server.Endpoint.Port)
                    with _ -> mcpError <- true
                    this.Refresh()
                } |> ignore)
        this.Closing.Add(fun e -> if unsaved then this.Retry(); e.Cancel <- unsaved)
        this.Closed.Add(fun _ ->
            server.Stop().GetAwaiter().GetResult()
            (store :> IDisposable).Dispose())
        this.Refresh()

    member _.Recent = store.Recent
    member _.Unsaved = unsaved

    member _.Retry() =
        try
            store.Save doc
            unsaved <- false
        with :? Microsoft.Data.Sqlite.SqliteException ->
            unsaved <- true
        this.Refresh()

    member _.Rename(title:string) =
        doc <- { doc with Title=title; Version=doc.Version+1 }
        this.Retry()

    member _.NewDocument title =
        if not unsaved then
            doc <- Scene.empty title
            this.Retry()
            board.Reset()

    member _.OpenDocument key =
        if not unsaved then
            doc <- store.Load key
            board.Reset()

    member private _.Dispatch cmd =
        match cmd with
        | Pair -> Connection.settings this store server (fun () -> mcpError <- false; this.Refresh())
        | Retry -> this.Retry()
        | _ when unsaved -> this.Retry()
        | New -> Dialogs.prompt this "新建画布" "未命名画布" this.NewDocument
        | Documents ->
            Dialogs.choices this "画布与最近记录" [
                "新建空白画布", (fun () -> this.Dispatch New)
                "重命名当前画布", (fun () -> Dialogs.prompt this "重命名" doc.Title this.Rename)
                for r in store.Recent do
                    (if r.Key=doc.Id then "✓  " else "     ") + r.Name, (fun () -> this.OpenDocument r.Key)
            ]

    member _.Document = doc
    member private _.Commit items =
        doc <- { doc with Version=doc.Version+1; Items=items }
        board.InvalidateVisual()
        this.Retry()
    member private _.Refresh() =
        let state = if server.Running then "MCP 已开启" elif mcpError then "MCP 启动失败" else "MCP 未开启"
        (this :> IViewHost).Update(Some(Shell.view doc board unsaved state this.Dispatch))
