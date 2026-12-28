namespace AgentCanvas

open System
open System.ComponentModel
open System.Runtime.InteropServices
open System.Text.Json
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open Avalonia.Threading
open ModelContextProtocol.Protocol
open ModelContextProtocol.Server

module ToolResult =
    let private options = JsonSerializerOptions(JsonSerializerDefaults.Web)
    let failure msg =
        CallToolResult(IsError=Nullable true,Content=ResizeArray<ContentBlock>[TextContentBlock(Text=msg) :> ContentBlock])

    let rec summary (s:Commands.Space) (o:Item) =
        let value = JsonObject()
        value["id"] <- JsonValue.Create o.Id
        value["kind"] <- JsonValue.Create o.Kind
        value["layer"] <- JsonValue.Create o.Layer
        value["x"] <- JsonValue.Create (s.X o.X)
        value["y"] <- JsonValue.Create (s.Y o.Y)
        value["width"] <- JsonValue.Create (o.W/s.K)
        value["height"] <- JsonValue.Create (o.H/s.K)
        value["locked"] <- JsonValue.Create o.Locked
        if o.Angle<>0. then value["angle"] <- JsonValue.Create o.Angle
        if o.Handwritten then value["handwritten"] <- JsonValue.Create true
        if o.Kind="image" then
            value["background"] <- JsonValue.Create o.Background
        else
            value["stroke"] <- JsonValue.Create o.Stroke
            value["fill"] <- JsonValue.Create o.Fill
            value["weight"] <- JsonValue.Create (o.Weight/s.K)
        if o.Kind="grid" then
            value["rows"] <- JsonValue.Create o.Rows
            value["columns"] <- JsonValue.Create o.Columns
            value["labels"] <- JsonValue.Create o.Labels
            value["cellSize"] <- JsonValue.Create (Puzzle.pitch o/s.K)
            value["caption"] <- JsonValue.Create o.Text
            let cells =
                o.Cells |> Array.mapi (fun i c ->
                    {|row=i/o.Columns+1;column=i%o.Columns+1;text=c.Value;fill=c.Fill;emphasis=c.Emphasis|})
            value["cells"] <- JsonSerializer.SerializeToNode(cells,options)
        elif not (String.IsNullOrEmpty o.Text) then
            value["text"] <- JsonValue.Create o.Text
            value["fontSize"] <- JsonValue.Create (o.FontSize/s.K)
        if o.Children.Length>0 then
            value["children"] <- JsonArray(o.Children |> Array.map (fun child -> summary s child :> JsonNode))
        if Scene.isSegment o then
            let pts = Scene.vertices o
            value["x"] <- JsonValue.Create (s.X pts[0].X)
            value["y"] <- JsonValue.Create (s.Y pts[0].Y)
            value["x2"] <- JsonValue.Create (s.X (Array.last pts).X)
            value["y2"] <- JsonValue.Create (s.Y (Array.last pts).Y)
            if pts.Length>2 then
                value["points"] <- JsonSerializer.SerializeToNode(pts |> Array.map (fun p -> [|s.X p.X;s.Y p.Y|]))
        elif o.Points.Length>0 then
            let points = Scene.vertices o |> Array.map (fun p -> [|s.X p.X;s.Y p.Y|])
            value["points"] <- JsonSerializer.SerializeToNode(points,options)
        value

    let render lookup (doc:Document) (items:Item array) access output scale =
        if not (List.contains output ["image";"objects";"both"]) then
            raise(CanvasError "output 可选 image、objects 或 both。")
        let budget = ContentBudget()
        Array.iter budget.Include items
        let bounds = Rendering.extent items
        let s = Commands.space doc.Items
        let size = Rendering.size bounds scale
        let info = JsonObject()
        info["version"] <- JsonValue.Create doc.Version
        info["title"] <- JsonValue.Create doc.Title
        info["access"] <- JsonValue.Create(access:string)
        info["width"] <- JsonValue.Create size.Width
        info["height"] <- JsonValue.Create size.Height
        info["offsetX"] <- JsonValue.Create bounds.X
        info["offsetY"] <- JsonValue.Create bounds.Y
        info["scale"] <- JsonValue.Create(scale:float)
        if s.Width>0 then
            info["sourceWidth"] <- JsonValue.Create s.Width
            info["sourceHeight"] <- JsonValue.Create s.Height
            info["sourceX"] <- JsonValue.Create s.Left
            info["sourceY"] <- JsonValue.Create s.Top
            info["sourceScaleX"] <- JsonValue.Create s.K
            info["sourceScaleY"] <- JsonValue.Create s.K
        if output<>"image" then
            info["items"] <- JsonArray(items |> Array.map (fun item -> summary s item :> JsonNode))
        let picture =
            if output="objects" then None
            else
                use bitmap = Rendering.bitmap lookup items bounds scale
                Some (Rendering.png bitmap)
        info,picture

    let pack (info:JsonObject,picture:byte array option) =
        let parts = ResizeArray<ContentBlock>()
        parts.Add(TextContentBlock(Text=info.ToJsonString()))
        picture |> Option.iter (fun image ->
            parts.Add(ImageContentBlock.FromBytes(ReadOnlyMemory<byte>(image),"image/png")))
        CallToolResult(Content=parts)

/// The UI thread owns both the live document and its undo stack.
type EditorHooks =
    { WhenIdle: string -> Task
      OnCommit: Document -> Document -> unit }
    static member NoWindow = { WhenIdle=(fun _ -> Task.CompletedTask); OnCommit=(fun _ _ -> ()) }

exception private WaitForEditor of Task

/// Limit outstanding renders; all reads observe the same committed document as the desktop.
[<McpServerToolType>]
type CanvasTools(store:Store,shelf:Shelf,editor:EditorHooks,shutdown:CancellationToken) =
    let slots = new SemaphoreSlim(4,4)

    let run (ct:CancellationToken) (action:unit -> CallToolResult) = task {
        use linked = CancellationTokenSource.CreateLinkedTokenSource(ct,shutdown)
        let ct = linked.Token
        if not (slots.Wait 0) then return ToolResult.failure "画布繁忙，已有 4 个请求，请稍后重试。"
        else
            try
                try
                    let mutable answer = None
                    while answer.IsNone do
                        ct.ThrowIfCancellationRequested()
                        let perform () =
                            ct.ThrowIfCancellationRequested()
                            try Choice1Of2(action())
                            with WaitForEditor idle -> Choice2Of2 idle
                        let request = Dispatcher.UIThread.InvokeAsync(Func<Choice<CallToolResult,Task>>(perform))
                        let! result = request.GetTask().WaitAsync(ct)
                        match result with
                        | Choice1Of2 value -> answer <- Some value
                        | Choice2Of2 idle -> do! idle.WaitAsync(ct)
                    return answer.Value
                with
                | CanvasError msg -> return ToolResult.failure msg
                | :? OperationCanceledException -> return ToolResult.failure "操作已取消。"
                | :? Microsoft.Data.Sqlite.SqliteException -> return ToolResult.failure "本地存储不可用，未能完成操作。"
                | _ -> return ToolResult.failure "操作失败，请检查输入或本机存储。"
            finally slots.Release() |> ignore
    }

    let resolve token =
        store.Resolve token |> Option.defaultWith (fun () -> JsonFields.fail "ID 无效或已撤销。")

    let deliver (doc:Document) image editable =
        let output = if image then "both" else "objects"
        let info,picture = ToolResult.render store.Bitmap doc doc.Items "read" output 1.
        store.Atomic(fun () ->
            store.Save doc
            info["readId"] <- JsonValue.Create(store.Share doc)
            if editable then info["editId"] <- JsonValue.Create(store.Share(doc,editable=true))
            ToolResult.pack(info,picture))

    [<McpServerTool(Name="find_components",ReadOnly=true,OpenWorld=false);
      Description("Search available editable templates by query or category, e.g. 按钮, UI 线框, 简笔画. Use {kind:'component',componentId,x,y,width,text} in create_canvas or op:'add' in apply_changes. width and editable text are optional.")>]
    member _.Find(ct:CancellationToken,[<Optional;DefaultParameterValue("")>] query:string,
                  [<Optional;DefaultParameterValue("")>] category:string) =
        run ct (fun () ->
            let contains (value:string) (filter:string) =
                String.IsNullOrWhiteSpace filter || value.Contains(filter.Trim(),StringComparison.OrdinalIgnoreCase)
            let entries =
                shelf.Available
                |> Seq.filter (fun entry ->
                    contains entry.Category category && (contains entry.Name query || contains entry.Key query || contains entry.Category query))
                |> Seq.map (fun e -> {|componentId=e.Key;name=e.Name;category=e.Category;width=e.Shape.W;height=e.Shape.H|})
                |> Array.ofSeq
            let info = JsonObject()
            info["components"] <- JsonSerializer.SerializeToNode entries
            ToolResult.pack(info,None))

    [<McpServerTool(Name="create_canvas",Destructive=false,OpenWorld=false);
      Description("Create a local AgentCanvas drawing. items is an array. Rect/circle/diamond/high/num use {kind,x,y,width,height,stroke,fill,weight}; lowercase kinds. Text/note/num need text and optionally fontSize. Line/arrow/both use x,y,x2,y2. Pen uses points:[[x,y],...]. Find reusable UI or drawings with find_components; use {kind:'component',componentId,x,y,text?}. Grid: {kind:'grid',rows,columns,labels:true,caption,cellSize:72,cells:[{row:2,column:4,text:'?',fill:'#00786D',emphasis:true}]}. Rows and columns are 1-based. To position by relation assign key:'A' then another item with place:{below:'A',gap:16,align:'right'} (also above, leftOf, rightOf). Connect using {kind:'arrow',from:{target:'A',edge:'right'},to:{target:'B',edge:'left'}}. Omit absolute coordinates for relations. Only request editable=true when further edits are needed. Keep editId private. Give the user the readId to open locally. PNG is included unless image=false.")>]
    member _.Create(items:JsonObject array, ct:CancellationToken,
                    [<Optional; DefaultParameterValue("Agent 画布")>] title:string,
                    [<Optional; DefaultParameterValue(true)>] image:bool,
                    [<Optional; DefaultParameterValue(false)>] editable:bool) =
        run ct (fun () -> deliver (Commands.create shelf title items) image editable)

    [<McpServerTool(Name="apply_changes",Destructive=true,OpenWorld=false);
      Description("Atomically edit a canvas by edit ID and its last read base_version. changes = [{op:'add',kind:'rect',x,y,width,height}, {op:'update',id,x,y,stroke}, {op:'delete',id}]. For a grid use {op:'set_cell',id,row,column,text,fill,emphasis} (1-based, omit unchanged fields) or {op:'update',id,caption}. For an existing group use {op:'update',id,x,y,width,text} to move, resize proportionally or change its first label. Same kinds as create_canvas, e.g. add an arrow with x,y,x2,y2. Use original screenshot pixels if sourceWidth is present. On conflict, read again. Only return the new readId and optional PNG to the user.")>]
    member _.Apply(canvas_id:string, base_version:int, changes:JsonObject array, ct:CancellationToken,
                   [<Optional; DefaultParameterValue(true)>] image:bool) =
        run ct (fun () ->
            let before,editable = resolve canvas_id
            if not editable then JsonFields.fail "只读 ID 不能修改原图。"
            let ready = editor.WhenIdle before.Id
            if not ready.IsCompleted then raise(WaitForEditor ready)
            if before.Version<>base_version then JsonFields.fail $"版本冲突，当前版本 {before.Version}。请重新读取后修改。"
            let after = Commands.apply shelf changes before
            let answer = deliver after image false
            editor.OnCommit before after
            answer)

    [<McpServerTool(Name="copy_canvas",Destructive=false,OpenWorld=false);
      Description("Make an independent editable copy of exactly the authorized version for demonstrating on a read-only drawing. Keep editId private. Tell the user that this is a copy and give only its readId and optional PNG.")>]
    member _.Copy(canvas_id:string,ct:CancellationToken,
                  [<Optional; DefaultParameterValue(true)>] image:bool) =
        run ct (fun () ->
            let source,_ = resolve canvas_id
            deliver (Scene.duplicate source) image true)

    [<McpServerTool(Name="read_canvas",ReadOnly=true,OpenWorld=false);
      Description("Read an authorized local drawing. output: both (default), objects or image (PNG). object_id limits the result to a single object. Use scale 0.5 for a thumbnail. Map a returned image pixel to original coordinates: x=(px/scale+offsetX-sourceX)/sourceScaleX. Likewise for y.")>]
    member _.Read(canvas_id:string, ct:CancellationToken,
                  [<Optional; DefaultParameterValue("both")>] output:string,
                  [<Optional; DefaultParameterValue("")>] object_id:string,
                  [<Optional; DefaultParameterValue(1.0)>] scale:float) =
        run ct (fun () ->
            let doc,editable = resolve canvas_id
            let items =
                if String.IsNullOrEmpty object_id then doc.Items
                else
                    match doc.Items |> Array.tryFind (fun o -> o.Id=object_id) with
                    | Some o -> [|o|]
                    | None -> raise(CanvasError "找不到指定对象。")
            ToolResult.render store.Bitmap doc items (if editable then "edit" else "read") output scale |> ToolResult.pack)
