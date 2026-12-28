namespace AgentCanvas

open System
open Avalonia
open Avalonia.Controls
open Avalonia.Layout
open Avalonia.Platform.Storage
open Avalonia.Media

module LibraryDialogs =
    open Dialogs

    let control name label action =
        let b = button label action
        b.Name <- name
        b

    let private form owner title children actionName actionLabel action =
        let dialog = window title
        let error = TextBlock(Name="error",Foreground=Brushes.Crimson,TextWrapping=TextWrapping.Wrap)
        let submit () =
            try
                action()
                dialog.Close()
            with
            | CanvasError message -> error.Text <- message
            | :? Microsoft.Data.Sqlite.SqliteException -> error.Text <- "无法写入本机图库，请检查存储并重试。"
        let ok = control actionName actionLabel submit
        ok.Classes.Add "accent"
        dialog.KeyDown.Add(fun e ->
            if e.Key=Input.Key.Escape then dialog.Close()
            elif e.Key=Input.Key.Enter && e.KeyModifiers.HasFlag Input.KeyModifiers.Control then submit())
        show owner dialog [
            yield! children
            error
            row [control "cancel" "取消" dialog.Close;ok]
        ]

    let private rename owner title initial apply =
        let name = TextBox(Name="rename",Text=initial,MaxLength=80)
        form owner title [text title;name] "acceptName" "确定" (fun () -> apply name.Text)

    let private confirm owner name apply =
        form owner "确认删除" [text $"确定删除「{name}」？画布上已放入的图形不会受影响。"] "confirmDelete" "删除" apply

    let saveSelection owner (shelf:Shelf) items =
        let preview = LibraryNames.template items
        let books = shelf.Books |> Array.map (fun b -> b.Name)
        let current = Array.tryHead books |> Option.defaultValue "我的图库"
        let book = TextBox(Name="bookName",Text=current,MaxLength=80)
        let category = TextBox(Name="category",Text="常用",MaxLength=80)
        let name = TextBox(Name="symbolName",MaxLength=80)
        let picker = ComboBox(ItemsSource=books,HorizontalAlignment=HorizontalAlignment.Stretch)
        picker.SelectionChanged.Add(fun _ ->
            if picker.SelectedIndex>=0 then book.Text <- books[picker.SelectedIndex])
        form owner "存入我的图库" [
            Thumbnail(preview,shelf.Bitmap,330.,90.)
            if books.Length>1 then picker
            text "图库名称（新名称会创建图库）"
            book
            text "分类"
            category
            text "组件名称"
            name
            text "仅自己可见。可在管理图库中单独允许 Agent 使用。"
        ] "saveSymbol" "保存组件" (fun () ->
            shelf.SaveSelection(book.Text,category.Text,name.Text,items) |> ignore)

    let private export owner (shelf:Shelf) key =
        try
            let pack = shelf.Export key
            let dialog = window "导出图库"
            let scope = text $"{pack.Name} · {pack.Items.Length} 个组件，含 {pack.Images.Length} 张图片"
            scope.Name <- "scope"
            let status = text "仅包含所选图库、相关图片和来源说明，不包含分享权限。"
            let mutable saving = false
            let save () =
                task {
                    if not saving then
                        saving <- true
                        try
                            let format = FilePickerFileType("AgentCanvas 图形库",Patterns=[|"*.agentcanvaslib"|])
                            let title =
                                if pack.Name.IndexOfAny(IO.Path.GetInvalidFileNameChars())>=0 then "我的图库" else pack.Name
                            let options = FilePickerSaveOptions(SuggestedFileName=title+".agentcanvaslib",
                                                                DefaultExtension="agentcanvaslib",FileTypeChoices=[|format|])
                            let! file = dialog.StorageProvider.SaveFilePickerAsync options
                            if not (isNull file) then
                                let path = file.TryGetLocalPath()
                                if String.IsNullOrWhiteSpace path then raise(CanvasError "请选择本机文件。")
                                do! Threading.Tasks.Task.Run(fun () -> pack.Write path)
                                status.Text <- "已导出图库"
                        with
                        | CanvasError msg -> status.Text <- msg
                        | _ -> status.Text <- "写入失败，请确认目标位置可写且文件未被占用。"
                        saving <- false
                } |> ignore
            dialog.Closing.Add(fun e -> if saving then e.Cancel <- true)
            show owner dialog [
                scope
                status
                row [control "cancel" "取消" dialog.Close;button "选择保存位置" save]
                for item in pack.Items do
                    row [Thumbnail(item.Shape,shelf.Bitmap,74.,48.);text $"{item.Name} · {item.Category}"]
            ]
        with CanvasError msg -> message owner "无法导出" msg

    let manage owner (shelf:Shelf) =
        let dialog = window "管理图库"
        dialog.Width <- 628.
        let launch key label action =
            control key label (fun () -> dialog.Close();action())
        show owner dialog [
            launch "newBook" "＋ 新建图库" (fun () ->
                rename owner "新建图库" "" (fun value -> shelf.Create value |> ignore))
            if shelf.Books.Length=0 then text "选中画布上的对象后，点击下方的书签图标即可保存。"
            for book in shelf.Books do
                let k = book.Key
                Border(Height=1.,Background=SolidColorBrush(Color.Parse "#E4E7F1"))
                text $"{book.Name} · {book.Entries.Length} 个组件"
                row [
                    launch ("exportBook_"+k) "导出" (fun () -> export owner shelf k)
                    launch ("renameBook_"+k) "重命名图库" (fun () ->
                        rename owner "重命名图库" book.Name (fun name -> shelf.RenameBook(k,name)))
                    launch ("deleteBook_"+k) "删除图库" (fun () ->
                        confirm owner book.Name (fun () -> shelf.DeleteBook k))
                ]
                for entry in book.Entries do
                    let key = entry.Key
                    let title = text $"{entry.Name}\n{entry.Category}"
                    title.Width <- 128.
                    let share = CheckBox(Name="shared_"+key,Content="允许 Agent",IsChecked=Nullable entry.Shared)
                    share.Click.Add(fun _ ->
                        try
                            shelf.UpdateEntry(k,key,fun value -> {value with Shared=share.IsChecked.GetValueOrDefault()})
                        with _ ->
                            share.IsChecked <- Nullable(not(share.IsChecked.GetValueOrDefault()))
                            message dialog "权限未更改" "无法保存设置，请检查本机存储。")
                    row [
                        Thumbnail(entry.Shape,shelf.Bitmap,72.,51.)
                        title
                        share
                        launch ("renameSymbol_"+key) "改名" (fun () ->
                            rename owner "重命名组件" entry.Name (fun name ->
                                shelf.UpdateEntry(k,key,fun value -> {value with Name=name})))
                        launch ("deleteSymbol_"+key) "删除" (fun () ->
                            confirm owner entry.Name (fun () -> shelf.DeleteEntry(k,key)))
                    ]
        ]

    let importPreview owner (shelf:Shelf) (preview:LibraryPreview) notify =
        let pack = preview.Package
        let d = window "预览并导入图形库"
        d.Width <- 620.
        let packed = pack.Images |> Array.map (fun image -> image.Hash,image.Png) |> dict
        let bitmaps = Collections.Generic.Dictionary<string,Imaging.Bitmap>()
        let lookup key =
            match bitmaps.TryGetValue key with
            | true,image -> image
            | _ ->
                use stream = new IO.MemoryStream(packed[key],false)
                let image = new Imaging.Bitmap(stream)
                bitmaps.Add(key,image)
                image
        d.Closed.Add(fun _ -> for bitmap in bitmaps.Values do bitmap.Dispose())
        let pending = pack.Items
        let existing = shelf.Books |> Array.tryFind (fun book -> LibraryNames.same book.Name pack.Name)
        let names = existing |> Option.map (fun book -> book.Entries |> Array.map (fun e -> e.Name)) |> Option.defaultValue [||]
        let selected =
            pending |> Array.mapi (fun i entry ->
                let conflict = names |> Array.exists (LibraryNames.same entry.Name)
                let title = text (entry.Name+" · "+entry.Category+(if conflict then " · 重名" else ""))
                title.FontWeight <- FontWeight.SemiBold
                let source = text entry.Source
                source.FontSize <- 12.
                source.MaxWidth <- 388.
                let item = row [ Thumbnail(entry.Shape,lookup,92.,56.); panel [title;source] ]
                CheckBox(Name="choose"+string i,IsChecked=Nullable true,Content=item))
        let keep = CheckBox(Name="keepBoth",Content="遇到重名另存一份（不选则跳过）",IsChecked=Nullable false)
        let status = text $"{pack.Name} · 可选 {pending.Length} 项 · 已跳过 {preview.Skipped.Length} 项"
        let accept () =
            let indices = selected |> Array.indexed |> Array.choose (fun (i,b) -> if b.IsChecked.GetValueOrDefault() then Some i else None) |> Set.ofArray
            try
                if indices.IsEmpty then raise(CanvasError "请至少选择一个组件。")
                let count = shelf.Import(preview,indices,keep.IsChecked.GetValueOrDefault())
                d.Close()
                notify $"已导入 {count} 个组件，跳过 {indices.Count-count+preview.Skipped.Length} 个"
            with
            | CanvasError msg -> status.Text <- msg
            | :? Microsoft.Data.Sqlite.SqliteException -> status.Text <- "保存失败，原图库未改动。"
        let ok = control "acceptImport" "导入所选" accept
        ok.Classes.Add "accent"
        ok.IsEnabled <- selected.Length>0
        let entries : Control list = [
            for warning in preview.Warnings do text ("提示 · "+warning)
            for skip in preview.Skipped do text ("已跳过 · "+skip)
            for item in selected do item
        ]
        show owner d [
            status
            ScrollViewer(MaxHeight=335.,Content=panel entries)
            keep
            text "导入后默认仅自己可见。"
            row [control "cancel" "取消" d.Close;ok]
        ]

    let pickImport (owner:Window) onPath notify =
        task {
            try
                let format = FilePickerFileType("AgentCanvas 和 Excalidraw 图形库",Patterns=[|"*.agentcanvaslib";"*.excalidrawlib"|])
                let! files = owner.StorageProvider.OpenFilePickerAsync(FilePickerOpenOptions(Title="导入图形库",FileTypeFilter=[|format|]))
                if files.Count=1 then
                    let path = files[0].TryGetLocalPath()
                    if String.IsNullOrWhiteSpace path then notify "请选择本机文件。" else onPath path
            with _ -> notify "导入失败，请检查文件。"
        } |> ignore
