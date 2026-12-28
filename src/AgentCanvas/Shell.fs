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

type Command = Documents | New | Retry | Pair | Share | Step of redo:bool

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

    let floating (x:HorizontalAlignment) (y:VerticalAlignment) (actions:IView list) =
        Border.create [
            Border.horizontalAlignment x
            Border.verticalAlignment y
            Border.margin (Thickness 20.)
            Border.cornerRadius 13.
            Border.background "White"
            Border.borderBrush "#E7E6EF"
            Border.borderThickness 1.
            Border.padding 5.
            Border.child (StackPanel.create [
                StackPanel.orientation Orientation.Horizontal
                StackPanel.spacing 3.
                StackPanel.children actions
            ])
        ]

    let view (doc:Document) (board:Board) unsaved (mcp:string) readOnly (history:History) dispatch : IView =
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
                            if readOnly then heading "只读快照" 14.
                            else action "share" "复制 ID" (fun () -> dispatch Share)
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
                Grid.create [
                    Grid.children [
                        ContentControl.create [
                            ContentControl.horizontalContentAlignment HorizontalAlignment.Stretch
                            ContentControl.verticalContentAlignment VerticalAlignment.Stretch
                            ContentControl.content (board :> obj)
                        ]
                        let scale z = board.ZoomAt(z,Rect(board.Bounds.Size).Center)
                        floating HorizontalAlignment.Right VerticalAlignment.Bottom [
                            action "less" "−" (fun () -> scale (board.Zoom / 1.2))
                            action "zoom" (sprintf "%.0f%%" (board.Zoom*100.)) (fun () -> scale 1.)
                            action "more" "＋" (fun () -> scale (board.Zoom * 1.2))
                            action "fit" "适应" board.Fit
                        ]
                        if not readOnly then
                            floating HorizontalAlignment.Left VerticalAlignment.Bottom [
                                for redo in [false;true] do
                                    Button.create [
                                        Button.name (if redo then "redo" else "undo")
                                        Button.content (if redo then "重做" else "撤销")
                                        Button.isEnabled (if redo then history.CanRedo else history.CanUndo)
                                        Button.onClick (fun _ -> dispatch (Step redo))
                                    ]
                            ]
                    ]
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
    let mutable readOnly = false
    let histories = Collections.Generic.Dictionary<string,History>()
    let history key =
        match histories.TryGetValue key with
        | true,h -> h
        | _ ->
            let h = History()
            histories.Add(key,h)
            h
    let board = Board((fun () -> doc),(fun items -> this.Commit items),(fun () -> this.Refresh()),(fun () -> readOnly))
    do
        this.Title <- "AgentCanvas"
        this.Width <- 1280.
        this.Height <- 800.
        this.MinWidth <- 900.
        this.MinHeight <- 560.
        this.WindowStartupLocation <- WindowStartupLocation.CenterScreen
        this.KeyDown.Add(fun e ->
            if e.KeyModifiers.HasFlag KeyModifiers.Control && (e.Key=Key.Z || e.Key=Key.Y) then
                this.Step(e.Key=Key.Y || e.KeyModifiers.HasFlag KeyModifiers.Shift)
                e.Handled <- true)
        this.Opened.Add(fun _ ->
            board.Fit()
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

    member _.Server = server
    member _.Recent = store.Recent
    member _.Unsaved = unsaved

    member _.Retry() =
        if readOnly then invalidOp "快照不能保存到原图"
        try
            store.Save doc
            unsaved <- false
        with :? Microsoft.Data.Sqlite.SqliteException ->
            unsaved <- true
        this.Refresh()

    member _.Rename(title:string) =
        if readOnly then invalidOp "快照不能重命名"
        doc <- { doc with Title=title; Version=doc.Version+1 }
        this.Retry()

    member _.NewDocument title =
        if not unsaved then
            readOnly <- false
            doc <- Scene.empty title
            this.Retry()
            board.Reset()
            board.Fit()

    member _.OpenDocument key =
        if not unsaved then
            readOnly <- false
            doc <- store.Load key
            board.Reset()
            board.Fit()

    member _.IsReadOnly = readOnly
    member _.OpenId (value:string) =
        match store.Resolve(value.Trim()) with
        | Some snapshot when not unsaved ->
            readOnly <- true
            doc <- snapshot
            board.Reset()
            board.Fit()
            true
        | _ -> false

    member _.Share() =
        if unsaved || readOnly then invalidOp "请先保存原图"
        store.Share doc

    member _.Revoke token =
        if not readOnly then store.Revoke(doc.Id,token)

    member private _.Sharing() =
        let copy () =
            try Dialogs.copyText this "只读 ID · 固定当前版本" (this.Share())
            with :? Microsoft.Data.Sqlite.SqliteException -> Dialogs.message this "授权失败" "请检查本机存储。"
        Dialogs.choices this "分享与授权" [
            "复制只读 ID · 固定当前版本",copy
            for a in store.Grants doc.Id do
                let suffix = a.Token.Substring(a.Token.Length-6)
                $"撤销只读授权 · …{suffix} · v{a.Version}",(fun () -> this.Revoke a.Token; this.Sharing())
        ]

    member private _.Dispatch cmd =
        match cmd with
        | Step redo -> this.Step redo
        | Pair -> Connection.settings this store server (fun () -> mcpError <- false; this.Refresh())
        | Retry -> this.Retry()
        | _ when unsaved -> this.Retry()
        | Share -> this.Sharing()
        | New -> Dialogs.prompt this "新建画布" "未命名画布" this.NewDocument
        | Documents ->
            Dialogs.choices this "画布与最近记录" [
                "新建空白画布", (fun () -> this.Dispatch New)
                "通过 ID 打开", (fun () -> Dialogs.prompt this "粘贴画布 ID" "" (fun value ->
                    if not (this.OpenId value) then Dialogs.message this "无法打开" "ID 无效或已撤销。"))
                if not readOnly then
                    "重命名当前画布", (fun () -> Dialogs.prompt this "重命名" doc.Title this.Rename)
                for r in store.Recent do
                    (if r.Key=doc.Id then "✓  " else "     ") + r.Name, (fun () -> this.OpenDocument r.Key)
            ]

    member _.Document = doc
    member _.Fit() = board.Fit()
    member _.ZoomAt(z,p) = board.ZoomAt(z,p)
    member _.OnScreen p = board.OnScreen p
    member private _.Apply items =
        doc <- { doc with Version=doc.Version+1; Items=items }
        board.InvalidateVisual()
        this.Retry()

    member private _.Commit items =
        if not readOnly then
            (history doc.Id).Record doc.Items
            this.Apply items

    member private _.Step redo =
        if not readOnly then
            match (history doc.Id).Step(redo,doc.Items) with
            | Some items ->
                board.Reset()
                this.Apply items
            | None -> ()

    member private _.Refresh() =
        let state = if server.Running then "MCP 已开启" elif mcpError then "MCP 启动失败" else "MCP 未开启"
        (this :> IViewHost).Update(Some(Shell.view doc board unsaved state readOnly (history doc.Id) this.Dispatch))
