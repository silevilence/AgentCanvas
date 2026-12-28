namespace AgentCanvas

open System
open Avalonia
open Avalonia.Controls
open Avalonia.Layout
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
                    launch ("renameBook_"+k) "重命名图库" (fun () ->
                        rename owner "重命名图库" book.Name (fun name -> shelf.RenameBook(k,name)))
                    launch ("deleteBook_"+k) "删除图库" (fun () ->
                        confirm owner book.Name (fun () -> shelf.DeleteBook k))
                ]
                for entry in book.Entries do
                    let key = entry.Key
                    let title = text $"{entry.Name}\n{entry.Category}"
                    title.Width <- 148.
                    row [
                        Thumbnail(entry.Shape,shelf.Bitmap,72.,51.)
                        title
                        launch ("renameSymbol_"+key) "改名" (fun () ->
                            rename owner "重命名组件" entry.Name (fun name ->
                                shelf.UpdateEntry(k,key,fun value -> {value with Name=name})))
                        launch ("deleteSymbol_"+key) "删除" (fun () ->
                            confirm owner entry.Name (fun () -> shelf.DeleteEntry(k,key)))
                    ]
        ]
