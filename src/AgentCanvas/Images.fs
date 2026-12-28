namespace AgentCanvas

open System
open System.IO
open Avalonia
open Avalonia.Controls
open Avalonia.Input.Platform
open Avalonia.Media.Imaging
open Avalonia.Platform.Storage

module Images =
    type Input = Picture of Bitmap | CanvasId of string
    type Destination = NewDrawing | Background | UnlockedReplacement | Movable

    let destination (owner:Window) (doc:Document) replace (bitmap:Bitmap) =
        let p = bitmap.PixelSize
        Rendering.size (Rect(0.,0.,float p.Width,float p.Height)) 1. |> ignore
        if replace then Threading.Tasks.Task.FromResult(Some UnlockedReplacement)
        elif doc.Items.Length=0 then Threading.Tasks.Task.FromResult(Some Background)
        else
            let d = Dialogs.window "插入截图"
            let button key label result =
                let b = Dialogs.button label (fun () -> d.Close(result:Destination option))
                b.Name <- key
                b.HorizontalAlignment <- Layout.HorizontalAlignment.Stretch
                b
            let create = button "pasteNew" "新建批注画布" (Some NewDrawing)
            create.Classes.Add "accent"
            let title = if doc.Items |> Array.exists _.Background then "更换当前底图" else "设为当前底图"
            let panel = Dialogs.panel [
                Image(Source=bitmap,MaxHeight=165.,Stretch=Media.Stretch.Uniform)
                Dialogs.text $"{p.Width} × {p.Height} px  ·  选择截图的放置方式"
                create
                button "pasteBackground" title (Some Background)
                Dialogs.text "设为底图后自动锁定，已有标注留在原位。"
                button "pasteMovable" "作为可移动的图片插入" (Some Movable)
                button "cancelPaste" "取消" None
            ]
            d.Content <- ScrollViewer(Content=panel,Padding=Thickness 22.)
            d.KeyDown.Add(fun e -> if e.Key=Avalonia.Input.Key.Escape then d.Close())
            d.ShowDialog<Destination option> owner

    let insert (store:Store) (doc:Document) destination (bitmap:Bitmap) =
        let dims = bitmap.PixelSize
        let r = Rect(0.,0.,float dims.Width,float dims.Height)
        Rendering.size r 1. |> ignore
        let old = doc.Items |> Array.tryFind _.Background
        if destination=UnlockedReplacement && not (old |> Option.exists (fun o -> not o.Locked)) then
            raise(CanvasError "请先解锁需要更换的底图。")
        let key = store.PutImage(Rendering.png bitmap)
        let image =
            { Scene.shape "image" with W=r.Width; H=r.Height; Weight=0.; Asset=key
                                       Background=true; Locked=true; SourceW=dims.Width; SourceH=dims.Height }
        match destination,old with
        | NewDrawing,_ -> [|image|]
        | Movable,_ ->
            let center = (Rendering.extent doc.Items).Center
            let item = Scene.centered center {image with Background=false;Locked=false}
            Array.append doc.Items [|item|]
        | _,Some _ ->
            doc.Items |> Array.map (fun o ->
                if o.Background then
                    { image with Id=o.Id; X=o.X; Y=o.Y; Layer=o.Layer; Locked=(destination=Background) }
                else o)
        | _,None -> Array.append [|image|] doc.Items

    let decodeFile (stream:Stream) =
        if stream.Length>64L*1024L*1024L then raise(CanvasError "图片文件超过 64 MiB。")
        use codec = SkiaSharp.SKCodec.Create(new SkiaSharp.SKManagedStream(stream,false))
        if isNull codec then raise(CanvasError "无法识别此图片。")
        let size = codec.Info
        Rendering.size (Rect(0.,0.,float size.Width,float size.Height)) 1. |> ignore
        stream.Position <- 0L
        new Bitmap(stream)

    let fromFile (owner:Window) = task {
        let formats = FilePickerFileType("图片",Patterns=[|"*.png";"*.jpg";"*.jpeg";"*.bmp";"*.webp"|])
        let options = FilePickerOpenOptions(Title="插入图片",FileTypeFilter=[|formats|])
        let! files = owner.StorageProvider.OpenFilePickerAsync(options)
        if files.Count=0 then return None
        else
            use! stream = files[0].OpenReadAsync()
            return Some (Picture(decodeFile stream))
    }

    let fromClipboard (owner:Window) = task {
        let! bmp = owner.Clipboard.TryGetBitmapAsync()
        if not (isNull bmp) then return Some (Picture bmp)
        else
            let! text = owner.Clipboard.TryGetTextAsync()
            if not (isNull text) && text.Trim().StartsWith("AC-",StringComparison.Ordinal) then
                return Some (CanvasId(text.Trim()))
            else
                return raise(CanvasError "剪贴板没有位图或画布 ID，请先复制。")
    }

    let saveFile (dialog:Window) (bitmap:Bitmap) title =
        task {
            let name =
                if (title:string).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 then "AgentCanvas" else title
            let picker = FilePickerSaveOptions(Title="保存图片",SuggestedFileName=name+".png",DefaultExtension="png",
                                                FileTypeChoices=[|FilePickerFileType("PNG",Patterns=[|"*.png"|])|])
            let! file = dialog.StorageProvider.SaveFilePickerAsync picker
            if isNull file then return false
            else
                let bytes = Rendering.png bitmap
                use! output = file.OpenWriteAsync()
                if output.CanSeek then output.SetLength 0L
                do! output.WriteAsync(bytes,0,bytes.Length)
                return true
        }

    let preview (owner:Window) (store:Store) (doc:Document) retain notify =
        try
            if Array.isEmpty doc.Items then raise(CanvasError "空画布无法复制，请先放入图形或图片。")
            let r = Rendering.extent doc.Items
            let bmp = Rendering.bitmap store.Bitmap doc.Items r 1.
            let size = bmp.PixelSize
            let dialog = Dialogs.window "复制图片"
            dialog.Width <- 630.
            let mutable accepted = false
            let mutable busy = false
            let status = Dialogs.text $"PNG    {size.Width} × {size.Height} px    ·    不含选择框和辅助线"
            let copy () =
                task {
                    if not busy then
                        busy <- true
                        try
                            let handle = owner.TryGetPlatformHandle()
                            if OperatingSystem.IsWindows() && not(isNull handle) && handle.HandleDescriptor="HWND" then
                                do! WinClipboard.publish handle.Handle bmp
                            else
                                do! owner.Clipboard.SetBitmapAsync bmp
                                accepted <- true
                                retain (bmp :> Bitmap)
                                do! owner.Clipboard.FlushAsync()
                            busy <- false
                            dialog.Close()
                            notify "已复制图片，可粘贴到对话中"
                        with _ ->
                            busy <- false
                            status.Text <- "剪贴板不可用，请重试或保存 PNG。"
                } |> ignore
            let save () =
                task {
                    if not busy then
                        busy <- true
                        try
                            let! saved = saveFile dialog bmp doc.Title
                            if saved then status.Text <- "已保存 PNG"
                        with _ -> status.Text <- "保存失败，请检查目标文件和剩余空间。"
                        busy <- false
                } |> ignore
            let ok = Dialogs.button "复制到剪贴板" copy
            ok.Classes.Add "accent"
            ok.Name <- "copyToClipboard"
            dialog.Closing.Add(fun e -> if busy then e.Cancel <- true)
            dialog.Closed.Add(fun _ -> if not accepted then bmp.Dispose())
            dialog.KeyDown.Add(fun e -> if e.Key=Avalonia.Input.Key.Escape then dialog.Close())
            Dialogs.show owner dialog [
                Image(Name="preview",Source=bmp,MaxHeight=390.,Stretch=Media.Stretch.Uniform)
                status
                Dialogs.row [Dialogs.button "取消" dialog.Close;Dialogs.button "保存 PNG" save;ok]
            ]
        with
        | CanvasError message -> notify message
        | _ -> notify "无法生成预览，请检查图像和可用内存。"
