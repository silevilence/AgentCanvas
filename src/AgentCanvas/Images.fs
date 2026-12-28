namespace AgentCanvas

open System
open System.IO
open Avalonia
open Avalonia.Controls
open Avalonia.Input.Platform
open Avalonia.Media.Imaging
open Avalonia.Platform.Storage

module Images =
    let insert (store:Store) (doc:Document) replace (bitmap:Bitmap) =
        let dims = bitmap.PixelSize
        let r = Rect(0.,0.,float dims.Width,float dims.Height)
        Rendering.size r 1. |> ignore
        let old = doc.Items |> Array.tryFind (fun o -> o.Background)
        let key = store.PutImage(Rendering.png bitmap)
        let create background =
            { Scene.shape "image" with W=r.Width; H=r.Height; Weight=0.; Asset=key
                                       Background=background; Locked=background; SourceW=dims.Width; SourceH=dims.Height }
        match old with
        | Some item when replace && not item.Locked ->
            doc.Items |> Array.map (fun o ->
                if o.Background then { o with Asset=key; W=r.Width; H=r.Height; SourceW=dims.Width; SourceH=dims.Height } else o)
        | None when not replace -> Array.append [|create true|] doc.Items
        | Some item when not replace ->
            let image = create false |> Scene.centered (Scene.bounds item).Center
            Array.append doc.Items [|image|]
        | _ -> raise(CanvasError "请先解锁需要更换的底图。")

    let fromFile (owner:Window) = task {
        let formats = FilePickerFileType("图片",Patterns=[|"*.png";"*.jpg";"*.jpeg";"*.bmp";"*.webp"|])
        let options = FilePickerOpenOptions(Title="插入图片",FileTypeFilter=[|formats|])
        let! files = owner.StorageProvider.OpenFilePickerAsync(options)
        if files.Count=0 then return None
        else
            use! stream = files[0].OpenReadAsync()
            if stream.Length>64L*1024L*1024L then raise(CanvasError "图片文件超过 64 MB。")
            return Some (new Bitmap(stream))
    }

    let fromClipboard (owner:Window) = task {
        let! bmp = owner.Clipboard.TryGetBitmapAsync()
        if isNull bmp then raise(CanvasError "剪贴板没有位图，请先复制一张图片。")
        return Some bmp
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
            dialog.KeyDown.Add(fun e -> if e.Key=Input.Key.Escape then dialog.Close())
            Dialogs.show owner dialog [
                Image(Name="preview",Source=bmp,MaxHeight=390.,Stretch=Media.Stretch.Uniform)
                status
                Dialogs.row [Dialogs.button "取消" dialog.Close;Dialogs.button "保存 PNG" save;ok]
            ]
        with
        | CanvasError message -> notify message
        | _ -> notify "无法生成预览，请检查图像和可用内存。"
