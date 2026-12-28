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

    let render lookup (doc:Document) access output scale =
        if not (List.contains output ["image";"objects";"both"]) then
            raise(CanvasError "output 可选 image、objects 或 both。")
        let bounds = Rendering.extent doc.Items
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
        if output<>"image" then
            let rec clean (node:JsonNode) =
                node.AsObject().Remove("asset") |> ignore
                for child in node["children"].AsArray() do clean child
            let items = JsonSerializer.SerializeToNode(doc.Items,options)
            for item in items.AsArray() do clean item
            info["items"] <- items
        let picture =
            if output="objects" then None
            else
                use bitmap = Rendering.bitmap lookup doc.Items bounds scale
                Some (Rendering.png bitmap)
        info,picture

    let pack (info:JsonObject,picture:byte array option) =
        let parts = ResizeArray<ContentBlock>()
        parts.Add(TextContentBlock(Text=info.ToJsonString()))
        picture |> Option.iter (fun image ->
            parts.Add(ImageContentBlock.FromBytes(ReadOnlyMemory<byte>(image),"image/png")))
        CallToolResult(Content=parts)

/// Limit outstanding renders; all reads observe the same committed document as the desktop.
[<McpServerToolType>]
type CanvasTools(store:Store) =
    let slots = new SemaphoreSlim(4,4)
    let run (action:unit -> CallToolResult) = task {
        if not (slots.Wait 0) then return ToolResult.failure "画布繁忙，已有 4 个请求，请稍后重试。"
        else
            try
                try
                    let operation = Dispatcher.UIThread.InvokeAsync(Func<CallToolResult>(action))
                    let! result = (operation.GetTask() : Task<CallToolResult>)
                    return result
                with
                | CanvasError msg -> return ToolResult.failure msg
                | _ -> return ToolResult.failure "操作失败，请检查输入或本机存储。"
            finally slots.Release() |> ignore
    }

    let deliver (doc:Document) image =
        let output = if image then "both" else "objects"
        let info,picture = ToolResult.render store.Bitmap doc "read" output 1.
        store.Atomic(fun () ->
            store.Save doc
            info["readId"] <- JsonValue.Create(store.Share doc)
            ToolResult.pack(info,picture))

    [<McpServerTool(Name="create_canvas",Destructive=false,OpenWorld=false);
      Description("Create a local AgentCanvas drawing. items is an array of {kind: 'rect', x, y, width, height, stroke, fill, weight}. Return the readId to the user to open on this computer. PNG is included unless image=false.")>]
    member _.Create(items:JsonObject array,
                    [<Optional; DefaultParameterValue("Agent 画布")>] title:string,
                    [<Optional; DefaultParameterValue(true)>] image:bool) =
        run (fun () -> deliver (Commands.create title items) image)

    [<McpServerTool(Name="read_canvas",ReadOnly=true,OpenWorld=false);
      Description("Read an authorized local drawing. output: both (default), objects or image (PNG). object_id limits the result to a single object. Use scale 0.5 for a thumbnail.")>]
    member _.Read(canvas_id:string,
                  [<Optional; DefaultParameterValue("both")>] output:string,
                  [<Optional; DefaultParameterValue("")>] object_id:string,
                  [<Optional; DefaultParameterValue(1.0)>] scale:float) =
        run (fun () ->
            let doc,editable = store.Resolve canvas_id |> Option.defaultWith (fun () -> raise(CanvasError "ID 无效或已撤销。"))
            let items =
                if String.IsNullOrEmpty object_id then doc.Items
                else
                    match doc.Items |> Array.tryFind (fun o -> o.Id=object_id) with
                    | Some o -> [|o|]
                    | None -> raise(CanvasError "找不到指定对象。")
            ToolResult.render store.Bitmap {doc with Items=items} (if editable then "edit" else "read") output scale |> ToolResult.pack)
