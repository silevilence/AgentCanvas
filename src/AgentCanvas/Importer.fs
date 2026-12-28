namespace AgentCanvas

open System
open System.IO
open System.Security.Cryptography
open System.Text.Json
open Avalonia.Media
open Avalonia.Media.Imaging

module PackageRules =
    let private check ok message = if not ok then raise(CanvasError message)
    let private color value = Color.TryParse(value:string) |> fst
    let private valid f = Double.IsFinite f && abs f<=1000000.
    let private tags =
        set ["group";"image";"pen";"rect";"circle";"diamond";"tri";"star";"hex";"chat";"cylinder";"cloud"
             "line";"arrow";"both";"grid";"text";"num";"note";"high"]

    let validate (pack:PackedLibrary) =
        check (pack.Format="agentcanvas-library" && pack.Version=1) "只支持 AgentCanvas 图形库 v1。"
        check (not (String.IsNullOrWhiteSpace pack.Name) && pack.Name.Length<=80) "图库名称无效。"
        check (pack.Items.Length>=1 && pack.Items.Length<=256) "每个文件应有 1 到 256 个组件。"
        check (pack.Images.Length<=256) "每个库最多包含 256 张图片。"
        let mutable pixels = 0L
        let pictures = Collections.Generic.Dictionary<string,Picture>()
        for image in pack.Images do
            let data = image.Png
            check (data.Length>=33 && data[..7]=[|137uy;80uy;78uy;71uy;13uy;10uy;26uy;10uy|]) "图片不是有效的 PNG。"
            check (Convert.ToHexString(SHA256.HashData data)=image.Hash) "图片摘要校验失败。"
            check (pictures.TryAdd(image.Hash,image)) "存在重复的图片资源。"
            let size offset = Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset,4))
            let w,h = size 16,size 20
            check (w>0 && h>0 && w<=16384 && h<=16384) "图片边长不得超过 16384。"
            pixels <- pixels+int64 w*int64 h
            check (pixels<=32000000L) "图库图片总计不能超过 3200 万像素。"
            use input = new MemoryStream(data,false)
            use decoded = new Bitmap(input)
            check (decoded.PixelSize.Width=w && decoded.PixelSize.Height=h) "PNG 尺寸不一致。"
        let mutable total,points,cells = 0,0,0
        let used = Collections.Generic.HashSet<string>()
        let rec validateItem level (o:Item) =
            total <- total+1
            points <- points+o.Points.Length
            cells <- cells+o.Cells.Length
            check (total<=4096 && level<=16) "只支持 4096 个对象、16 层组合。"
            check (points<=100000 && cells<=16000) "图库最多 10 万个路径点和 16000 个单元格。"
            check (tags.Contains o.Kind && not o.Background && not o.Locked) "图形类型或锁定状态不受支持。"
            check (valid o.X && valid o.Y && valid o.W && valid o.H && o.W>=0. && o.H>=0.) "图形坐标无效。"
            check (o.Angle=0. || (valid o.Angle && List.contains o.Kind ["rect";"circle";"diamond";"text";"note"])) "旋转参数无效。"
            check (color o.Stroke && color o.Fill && o.Weight>=0. && o.Weight<=10000.) "图形颜色或线宽无效。"
            check (o.Text.Length<=4096 && o.FontSize>0. && o.FontSize<=10000.) "文字过长或字号无效。"
            check ((o.Kind="group") = (o.Children.Length>0)) "组合中的成员无效。"
            check ((o.Kind="image") = (o.Asset<>"")) "只允许图片对象引用内部资源。"
            check ((o.Kind="grid") = (o.Cells.Length>0)) "单元格数据无效。"
            check (o.Points |> Array.forall (fun p -> valid p.U && valid p.V)) "笔迹点无效。"
            if Scene.isSegment o then check (o.Points.Length>=2) "线段至少要有两个点。"
            elif o.Kind="pen" then check (o.Points.Length>0) "不允许空笔迹。"
            else check (o.Points.Length=0 && o.W>0. && o.H>0.) "对象的尺寸或点数据不正确。"
            if o.Kind="image" then
                check (pictures.ContainsKey o.Asset) "缺少图片或包含外部引用。"
                used.Add o.Asset |> ignore
            if o.Kind="grid" then
                check (o.Rows>0 && o.Rows<=40 && o.Columns>0 && o.Columns<=40 &&
                       o.Rows*o.Columns=o.Cells.Length) "网格大小不正确。"
                for c in o.Cells do check (c.Value.Length<=8 && color c.Fill) "格内数据无效。"
                Puzzle.describe o.Text o.Labels o |> ignore
            for child in o.Children do validateItem (level+1) child
        for entry in pack.Items do
            for value in [entry.Name;entry.Category] do
                check (not (String.IsNullOrWhiteSpace value) && value.Length<=80) "名称或分类不能为空或超过 80 个字符。"
            check (entry.Source.Length<=1024 && not(Path.IsPathRooted entry.Source)) "请使用简短的来源说明，不能包含本机路径。"
            validateItem 1 entry.Shape
        check (pictures.Count=used.Count) "包内含未引用的图片。"

module Importer =
    let read path =
        try
            use file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)
            if file.Length<=0L || file.Length>int64 LibraryFormat.maxBytes then raise(CanvasError "文件为空或超过 64 MiB。")
            let preview =
                if String.Equals(Path.GetExtension(path),".excalidrawlib",StringComparison.OrdinalIgnoreCase) then
                    let root = Nodes.JsonNode.Parse(file).AsObject()
                    if JsonFields.str root "type" ""<>"excalidrawlib" then raise(CanvasError "文件类型不是 Excalidraw 图形库。")
                    Excalidraw.convert (Path.GetFileNameWithoutExtension path) root
                else
                    let pack = JsonSerializer.Deserialize<PackedLibrary>(file,LibraryFormat.options)
                    {Package=pack;Warnings=[||];Skipped=[||]}
            if preview.Package.Items.Length>0 || preview.Skipped.Length=0 then PackageRules.validate preview.Package
            preview
        with
        | CanvasError _ -> reraise()
        | _ -> raise(CanvasError "图形库格式错误、数据损坏或文件不可读。")
