namespace AgentCanvas

open System
open Avalonia

type LibraryBook = { Key:string; Name:string; Entries:Symbol array }

module LibraryNames =
    let normalized (s:string) =
        if String.IsNullOrWhiteSpace s || s.Trim().Length>80 then raise(CanvasError "名称和分类长度应为 1 至 80 个字符。")
        s.Trim()

    let same a b = String.Equals(a,b,StringComparison.OrdinalIgnoreCase)

    let template (items:Item array) =
        let shape =
            match items with
            | [||] -> raise(CanvasError "请先选择要保存的内容。")
            | [|o|] -> o
            | _ -> Scene.group items
        if Scene.depth shape>16 then raise(CanvasError "组合层数不能超过 16。")
        Scene.clone shape
        |> Scene.leaves (fun o -> {o with Background=false;Locked=false})
        |> Scene.at (Point(0.,0.))

open LibraryNames

/// Components are stored as independent templates, never references to canvas history.
type Shelf(store:Store) =
    let mutable books = store.LibraryData |> Array.map Storage.decode<LibraryBook>
    let changed = Event<unit>()
    let refresh () =
        books <- store.LibraryData |> Array.map Storage.decode<LibraryBook>
        changed.Trigger()
    let byKey key =
        books |> Array.tryFind (fun b -> b.Key=key)
        |> Option.defaultWith (fun () -> raise(CanvasError "找不到图库。"))
    let checkUnique (book:LibraryBook) =
        if books |> Array.exists (fun b -> b.Key<>book.Key && same b.Name book.Name) then
            raise(CanvasError "图库重名，请换一个名字。")
        let seen = Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
        for entry in book.Entries do
            if not (seen.Add entry.Name) then raise(CanvasError "组件重名，请换一个名字。")
    let save book =
        checkUnique book
        store.PutBook(book.Key,Storage.encode book)
        refresh()

    member _.Books = books
    member _.Changed = changed.Publish
    member _.Symbols = books |> Array.collect (fun book -> book.Entries)
    member _.Bitmap = store.Bitmap

    member _.Create name =
        let book = {Key=Scene.id();Name=normalized name;Entries=[||]}
        save book
        book

    member _.SaveSelection(bookName,category,name,items) =
        let title = normalized bookName
        let book =
            books |> Array.tryFind (fun book -> same book.Name title)
            |> Option.defaultWith (fun () -> {Key=Scene.id();Name=title;Entries=[||]})
        let entry =
            { Key=Scene.id(); Name=normalized name; Category=normalized category
              Shape=template items; Source="本机自建"; Shared=false }
        save {book with Entries=Array.append book.Entries [|entry|]}
        entry

    member _.RenameBook(key,name) = save {byKey key with Name=normalized name}

    member _.UpdateEntry(bookKey,entryKey,change:Symbol->Symbol) =
        let book = byKey bookKey
        let index = book.Entries |> Array.findIndex (fun entry -> entry.Key=entryKey)
        let updated = change book.Entries[index]
        let validated = {updated with Name=normalized updated.Name;Category=normalized updated.Category}
        save {book with Entries=Array.updateAt index validated book.Entries}

    member _.DeleteEntry(bookKey,entryKey) =
        let book = byKey bookKey
        save {book with Entries=Array.filter (fun e -> e.Key<>entryKey) book.Entries}

    member _.DeleteBook key =
        let book = byKey key
        store.DeleteBook book.Key
        refresh()

    member _.Export key =
        let book = byKey key
        if book.Entries.Length=0 then raise(CanvasError "图库为空，请先存入组件。")
        let items : PortableSymbol array =
            book.Entries
            |> Array.map (fun entry ->
                {Name=entry.Name;Source=entry.Source;Category=entry.Category;Shape=Scene.clone entry.Shape})
        let images =
            items
            |> Seq.collect (fun item -> LibraryFormat.resources item.Shape)
            |> Seq.distinct
            |> Seq.map (fun hash -> {Hash=hash;Png=store.GetImage hash})
            |> Array.ofSeq
        let pack = {Format="agentcanvas-library";Version=1;Name=book.Name;Items=items;Images=images}
        PackageRules.validate pack
        pack

    member _.Import(preview:LibraryPreview, selection:Set<int>, keepBoth:bool) =
        let pack = preview.Package
        let existing = books |> Array.tryFind (fun b -> same b.Name pack.Name)
        let book = existing |> Option.defaultWith (fun () -> {Key=Scene.id();Name=normalized pack.Name;Entries=[||]})
        let names = Collections.Generic.HashSet<string>(book.Entries |> Array.map (fun e -> e.Name),StringComparer.OrdinalIgnoreCase)
        let additions = ResizeArray<Symbol>()
        for i in selection do
            if i<0 || i>=pack.Items.Length then raise(CanvasError "组件编号无效。")
            let item = pack.Items[i]
            let label = normalized item.Name
            if keepBoth || not(names.Contains label) then
                let mutable name = label
                let mutable n = 2
                while not(names.Add name) do
                    name <- label.Substring(0,min label.Length 72) + $" ({n})"
                    n <- n+1
                additions.Add { Key=Scene.id();Name=name;Category=normalized item.Category;Shared=false
                                Source=item.Source;Shape=template [|item.Shape|] }
        if additions.Count>0 then
            let needed = additions |> Seq.collect (fun entry -> LibraryFormat.resources entry.Shape) |> Set.ofSeq
            let updated = {book with Entries=Array.append book.Entries (additions.ToArray())}
            checkUnique updated
            store.Atomic(fun () ->
                for image in pack.Images do
                    if needed.Contains image.Hash then store.PutImage image.Png |> ignore
                store.PutBook(updated.Key,Storage.encode updated))
            refresh()
        additions.Count

    member this.Available =
        Seq.append (Templates.builtins()) (this.Symbols |> Seq.filter (fun e -> e.Shared))

    member this.Instantiate key =
        this.Available
        |> Seq.tryFind (fun entry -> entry.Key=key)
        |> Option.map (fun entry -> Scene.clone entry.Shape)
        |> Option.defaultWith (fun () -> raise(CanvasError "组件不可用或未开放。"))
