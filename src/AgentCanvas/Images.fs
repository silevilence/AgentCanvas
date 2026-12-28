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
                                       Background=background; Locked=background }
        match old with
        | Some item when replace && not item.Locked ->
            doc.Items |> Array.map (fun o ->
                if o.Background then { o with Asset=key; W=r.Width; H=r.Height } else o)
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
