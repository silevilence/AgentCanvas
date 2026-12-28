namespace AgentCanvas

open System

open Avalonia
open Avalonia.Controls
open Avalonia.Input
open Avalonia.Threading
open Avalonia.Layout
open Avalonia.Media
open Avalonia.FuncUI
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Hosts
open Avalonia.FuncUI.Types

type Command =
    | ManageLibrary | SaveSymbol | ImportLibrary
    | Documents | New | LoginDemo | GridDemo | OpenById | Help | Retry | Pair | Share | Step of redo:bool
    | ToggleLock | ReplaceImage | RemoveImage | InsertImage | CopyImage | CopyDocument

open Widgets

module Shell =
    let view (doc:Document) (board:Board) palette unsaved (mcp:string) readOnly (history:History) feedback dispatch : IView =
        DockPanel.create [
            DockPanel.background "White"
            DockPanel.children [
                Border.create [
                    Border.dock Dock.Top
                    Border.borderBrush "#E6E7ED"
                    Border.borderThickness (Thickness(0.,0.,0.,1.))
                    Border.height 64.
                    Border.padding (Thickness(20.,0.))
                    Border.child (DockPanel.create [
                        DockPanel.children [
                            StackPanel.create [
                                StackPanel.dock Dock.Right
                                StackPanel.orientation Orientation.Horizontal
                                StackPanel.spacing 8.
                                StackPanel.children [
                                    if unsaved then action "retry" "未保存 · 重试" (fun () -> dispatch Retry)
                                    button "mcp" mcp "spark" mcp false false true (fun () -> dispatch Pair)
                                    sep()
                                    button "copyImage" "预览并复制 Ctrl+C" "copy" "复制图片" false false true (fun () -> dispatch CopyImage)
                                    if readOnly then
                                        heading "只读快照" 14.
                                        button "copyDocument" "在独立的副本上修改" "copy" "编辑副本" false true true (fun () -> dispatch CopyDocument)
                                    else button "share" "分享与授权" "share" "复制 ID" false true true (fun () -> dispatch Share)
                                ]
                            ]
                            row 8. [
                                glyph "logo" violet 32.
                                heading "AgentCanvas" 20.
                                sep()
                                action "documents" (doc.Title + "  ⌄") (fun () -> dispatch Documents)
                                icon "new" "plus" "新建画布" (fun () -> dispatch New)
                            ]
                        ]
                    ])
                ]
                Palette.view board palette [
                    if not readOnly then
                        for o in doc.Items do
                            if o.Background then imageActions o.Locked (fun () -> dispatch ToggleLock) (fun () -> dispatch ReplaceImage) (fun () -> dispatch RemoveImage)
                ] (fun () -> dispatch ImportLibrary) (fun () -> dispatch ManageLibrary)
                Grid.create [
                    Grid.children [
                        ContentControl.create [
                            ContentControl.horizontalContentAlignment HorizontalAlignment.Stretch
                            ContentControl.verticalContentAlignment VerticalAlignment.Stretch
                            ContentControl.content (board :> obj)
                        ]
                        let scale z = board.ZoomAt(z,Rect(board.Bounds.Size).Center)
                        if not readOnly && doc.Items.Length=0 && board.Tool="select" && not unsaved then
                            start (fun () -> dispatch LoginDemo) (fun () -> dispatch GridDemo) (fun () -> dispatch OpenById)
                        floating HorizontalAlignment.Right VerticalAlignment.Bottom [
                            icon "less" "minus" "缩小" (fun () -> scale (board.Zoom / 1.2))
                            action "zoom" (sprintf "%.0f%%" (board.Zoom*100.)) (fun () -> scale 1.)
                            icon "more" "plus" "放大" (fun () -> scale (board.Zoom * 1.2))
                            sep()
                            icon "fit" "fit" "适应内容 F" board.Fit
                            icon "help" "help" "快捷键与使用帮助 F1" (fun () -> dispatch Help)
                        ]
                        if not readOnly then
                            toolbar board (fun () -> dispatch InsertImage)
                            floating HorizontalAlignment.Left VerticalAlignment.Bottom [
                                button "undo" "撤销 Ctrl+Z" "undo" "" false false history.CanUndo (fun () -> dispatch (Step false))
                                button "redo" "重做 Ctrl+Y" "redo" "" false false history.CanRedo (fun () -> dispatch (Step true))
                            ]
                            if board.Selected.Length>0 || board.DrawingTool then properties board (fun () -> dispatch SaveSymbol)
                            else
                                TextBlock.create [
                                    TextBlock.margin (Thickness(0.,0.,0.,32.))
                                    TextBlock.verticalAlignment VerticalAlignment.Bottom
                                    TextBlock.horizontalAlignment HorizontalAlignment.Center
                                    TextBlock.foreground "#73798F"
                                    TextBlock.fontSize 12.
                                    TextBlock.isHitTestVisible false
                                    TextBlock.text (if board.Bounds.Width<850. then "空格平移     滚轮缩放" else "Alt 点击切换、拖动免吸附      空格平移      滚轮缩放")
                                ]
                        if feedback<>"" then notice feedback
                    ]
                ]
            ]
        ]

type MainWindow(root:string) as this =
    inherit HostWindow()
    let store = new Store(root)
    let mutable mcpError = false
    let mutable initialized = false
    let mutable unsaved = false
    let mutable doc =
        match store.Recent |> Array.tryHead with
        | Some r -> store.Load r.Key
        | None ->
            let d = Scene.empty "未命名画布"
            store.Save d
            d
    let mutable readOnly = false
    let mutable readToken = ""
    let histories = Collections.Generic.Dictionary<string,History>()
    let history key =
        match histories.TryGetValue key with
        | true,h -> h
        | _ ->
            let h = History()
            histories.Add(key,h)
            h
    let mutable retained : Media.Imaging.Bitmap option = None
    let retain (bitmap:Media.Imaging.Bitmap) =
        retained |> Option.iter (fun old -> if not (obj.ReferenceEquals(old,bitmap)) then old.Dispose())
        retained <- Some bitmap
    let mutable feedback = ""
    let noticeTimer = DispatcherTimer(Interval=TimeSpan.FromSeconds 4.)
    let board = Board(store.Bitmap,(fun () -> doc),(fun items -> this.Commit items),(fun () -> this.Refresh()),(fun () -> readOnly))
    let shelf = Shelf(store)
    let palette = PaletteState(shelf,fun () -> this.Refresh())
    let viewing key = not readOnly && doc.Id=key
    let server =
        LocalServer(store,
            { WhenIdle = fun key ->
                if viewing key && unsaved then JsonFields.fail "画布有未保存修改，请先在桌面重试保存。"
                if viewing key then board.WhenIdle else Threading.Tasks.Task.CompletedTask
              OnCommit = fun before updated ->
                (history before.Id).Record before.Items
                if viewing before.Id then
                    doc <- updated
                    board.Reset()
                    this.Notify $"Agent 已更新至版本 {doc.Version} · Ctrl+Z 可撤销" },shelf)
    do
        this.Title <- "AgentCanvas"
        this.Width <- 1280.
        this.Height <- 800.
        this.MinWidth <- 900.
        this.MinHeight <- 560.
        this.WindowStartupLocation <- WindowStartupLocation.CenterScreen
        noticeTimer.Tick.Add(fun _ ->
            noticeTimer.Stop()
            feedback <- ""
            this.Refresh())
        this.KeyDown.Add(fun e ->
            if e.Key=Key.F1 then
                this.Dispatch Help
                e.Handled <- true
            if e.KeyModifiers.HasFlag KeyModifiers.Control && e.Key=Key.C then
                this.Dispatch CopyImage
                e.Handled <- true
            if e.KeyModifiers.HasFlag KeyModifiers.Control && e.Key=Key.V && not (e.Source :? TextBox) then
                this.Paste(false,false)
                e.Handled <- true
            if e.KeyModifiers.HasFlag KeyModifiers.Control && (e.Key=Key.Z || e.Key=Key.Y) then
                this.Step(e.Key=Key.Y || e.KeyModifiers.HasFlag KeyModifiers.Shift)
                e.Handled <- true)
        this.Opened.Add(fun _ ->
            if not initialized then
                initialized <- true
                board.Fit()
                if store.GetSetting("enabled","0")="1" then
                    task {
                        try do! server.Start(server.Endpoint.Port)
                        with _ -> mcpError <- true
                        this.Refresh()
                    } |> ignore)
        this.Closing.Add(fun e -> if unsaved then this.Retry(); e.Cancel <- unsaved)
        this.Closed.Add(fun _ ->
            noticeTimer.Stop()
            retained |> Option.iter (fun b -> b.Dispose())
            server.Stop().GetAwaiter().GetResult()
            (store :> IDisposable).Dispose())
        this.Refresh()

    member _.Shelf = shelf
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
        | Some(snapshot,editable) when not unsaved ->
            readOnly <- not editable
            readToken <- if editable then "" else value.Trim()
            doc <- snapshot
            board.Reset()
            board.Fit()
            true
        | _ -> false

    member _.Share() =
        if unsaved || readOnly then invalidOp "请先保存原图"
        store.Share doc

    member _.ShareEditable() =
        if unsaved || readOnly then invalidOp "必须在已保存的原图上发放可编辑 ID。"
        store.Share(doc,editable=true)

    member _.Grants = if readOnly then [||] else store.Grants doc.Id

    member _.Revoke token =
        if not readOnly then store.Revoke(doc.Id,token)

    member private _.Sharing() =
        let copy editable () =
            try
                let label,token =
                    if editable then "可编辑 ID · 持有者可读写原图",this.ShareEditable()
                    else "只读 ID · 固定当前版本",this.Share()
                Dialogs.copyText this label token
            with :? Microsoft.Data.Sqlite.SqliteException -> Dialogs.message this "授权失败" "请检查本机存储。"
        Dialogs.choices this "分享与授权" [
            "复制只读 ID · 仅本次快照",copy false
            "复制可编辑 ID · 允许跟随和修改原图",copy true
            for a in this.Grants do
                let suffix = a.Token.Substring(a.Token.Length-6)
                let kind = if a.Editable then "可编辑 · 跟随原图" else $"只读 · v{a.Version}"
                $"撤销有效授权   {kind}   …{suffix}",(fun () -> this.Revoke a.Token; this.Sharing())
        ]

    member _.Notify text =
        noticeTimer.Stop()
        feedback <- text
        this.Refresh()
        noticeTimer.Start()

    member private _.Paste(file,replace) =
        if not board.Busy then
            let source = doc
            let ensureCurrent () =
                if not this.IsVisible || not (obj.ReferenceEquals(doc,source)) || board.Busy then
                    raise(CanvasError "画布已变化，请重新粘贴。")
                if unsaved then raise(CanvasError "请先重试保存，再粘贴。")
            task {
                try
                    let! value = if file then Images.fromFile this else Images.fromClipboard this
                    match value with
                    | Some (Images.CanvasId token) ->
                        ensureCurrent()
                        if replace then this.Notify "更换底图需要一张图片。"
                        elif not (this.OpenId token) then this.Notify "ID 无效或已撤销。"
                    | Some (Images.Picture image) ->
                        try
                            ensureCurrent()
                            if readOnly then raise(CanvasError "只读快照无法粘贴图片，请先编辑副本。")
                            let! target = Images.destination this doc replace image
                            match target with
                            | Some mode ->
                                ensureCurrent()
                                let items = Images.insert store doc mode image
                                if mode=Images.NewDrawing then
                                    doc <- {Scene.empty "截图批注" with Items=Scene.stack items}
                                    this.Retry()
                                else this.Commit items
                                board.Reset()
                                board.Fit()
                            | None -> ()
                        finally
                            if file then image.Dispose()
                    | None -> ()
                with
                | CanvasError msg -> this.Notify msg
                | _ -> this.Notify "读取失败，请检查文件、剪贴板或本机存储后重试。"
            } |> ignore

    member _.ImportFile path =
        try
            let preview = Importer.read path
            LibraryDialogs.importPreview this shelf preview this.Notify
        with CanvasError reason -> this.Notify ("导入失败 · "+reason)

    member private _.Dispatch cmd =
        match cmd with
        | Step redo -> this.Step redo
        | Help -> Dialogs.shortcuts this
        | Pair -> Connection.settings this store server (fun () -> mcpError <- false; this.Refresh())
        | ImportLibrary -> LibraryDialogs.pickImport this this.ImportFile this.Notify
        | ManageLibrary -> LibraryDialogs.manage this shelf
        | SaveSymbol ->
            if not readOnly && not board.Busy && board.Selected.Length>0 then
                LibraryDialogs.saveSelection this shelf board.Selected
        | CopyImage -> Images.preview this store doc retain this.Notify
        | Retry -> this.Retry()
        | _ when unsaved -> this.Retry()
        | Share -> this.Sharing()
        | CopyDocument ->
            try
                let source = if readOnly then store.Resolve readToken |> Option.map fst else Some doc
                match source with
                | Some source ->
                    let copy = Scene.duplicate source
                    store.Save copy
                    this.OpenDocument copy.Id
                | _ -> this.Notify "只读授权已撤销。"
            with :? Microsoft.Data.Sqlite.SqliteException -> this.Notify "创建副本失败，请检查本机存储。"
        | InsertImage -> this.Paste(true,false)
        | ReplaceImage -> this.Paste(false,true)
        | ToggleLock | RemoveImage when not readOnly ->
            let items = doc.Items |> Array.choose (fun o ->
                if not o.Background then Some o
                elif cmd=RemoveImage && not o.Locked then None
                else Some {o with Locked=not o.Locked})
            this.Commit items
            board.Reset()
        | ToggleLock | RemoveImage -> ()
        | New -> Dialogs.prompt this "新建画布" "未命名画布" this.NewDocument
        | LoginDemo | GridDemo ->
            let title,items =
                if cmd=LoginDemo then "登录流程设计",Examples.login()
                else "填格子 · 推理示例",Examples.puzzle()
            doc <- {Scene.empty title with Items=Scene.stack items}
            readOnly <- false
            this.Retry()
            board.Reset()
            board.Fit()
        | OpenById ->
            Dialogs.prompt this "粘贴画布 ID" "" (fun value ->
                if not (this.OpenId value) then Dialogs.message this "无法打开" "ID 无效或已撤销。")
        | Documents ->
            Dialogs.choices this "画布与最近记录" [
                "新建空白画布", (fun () -> this.Dispatch New)
                "通过 ID 打开", (fun () -> this.Dispatch OpenById)
                "创建可编辑副本", (fun () -> this.Dispatch CopyDocument)
                if not readOnly then
                    "重命名当前画布", (fun () -> Dialogs.prompt this "重命名" doc.Title this.Rename)
                "预览并保存 PNG", (fun () -> this.Dispatch CopyImage)
                "新建登录示例", (fun () -> this.Dispatch LoginDemo)
                "新建填格示例", (fun () -> this.Dispatch GridDemo)
                for r in store.Recent do
                    (if r.Key=doc.Id && not readOnly then "✓  " else "     ") + r.Name, (fun () -> this.OpenDocument r.Key)
            ]

    member _.Document = doc
    member _.Fit() = board.Fit()
    member _.ZoomAt(z,p) = board.ZoomAt(z,p)
    member _.OnScreen p = board.OnScreen p
    member private _.Apply items =
        doc <- { doc with Version=doc.Version+1; Items=Scene.stack items }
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
        (this :> IViewHost).Update(Some(Shell.view doc board palette unsaved state readOnly (history doc.Id) feedback this.Dispatch))
