module AgentCanvas.Tests.Library

open System
open Avalonia
open Avalonia.Controls
open Avalonia.Input
open Avalonia.Headless
open Avalonia.VisualTree
open Xunit
open AgentCanvas
open AgentCanvas.Tests.Desktop

let search (w:MainWindow) value =
    let field = find "search" w :?> TextBox
    field.Focus() |> ignore
    field.SelectAll()
    if value="" then press w Key.Back RawInputModifiers.None
    else w.KeyTextInput value
    pump()

let tile (w:MainWindow) name =
    let control = find ("tile_"+name) w
    control.BringIntoView()
    pump()
    center w control

let exists (w:Window) name =
    w.GetVisualDescendants() |> Seq.exists (function :? Control as c -> c.Name=name | _ -> false)

let place w key x y = drag w (tile w key) (at w x y)

let editLabel (w:MainWindow) label =
    click w "editText"
    let d = child w
    d.KeyTextInput label
    click d "commitText"

let rec all (o:Item) =
    seq {
        yield o
        for child in o.Children do yield! all child
    }
let labelOf (item:Item) = all item |> Seq.find (fun a -> a.Kind="text")

[<Fact>]
let T28_build_login_and_edit_component_labels () = ui (fun () ->
    let w = show (newStore())
    screenshot w "28-palette.png"
    let required = ["window";"phone";"titlebar";"sidebar";"button";"input";"check";"list";"dialog";"picture";"tabs";"toggle"]
    for key in required do
        place w key 472. 310.
        let shape = Assert.Single w.Document.Items
        Assert.Equal("group",shape.Kind)
        Assert.NotEmpty(shape.Children)
        press w Key.Z RawInputModifiers.Control
        Assert.Empty w.Document.Items
    search w "按钮"
    Assert.True(exists w "tile_button")
    Assert.False(exists w "tile_rect")
    drag w (tile w "button") (Point(48.,470.))
    Assert.Empty(w.Document.Items)
    search w ""
    Assert.True(exists w "tile_rect")
    place w "window" 497. 328.
    place w "input" 497. 254.
    place w "input" 497. 326.
    place w "button" 416. 412.
    editLabel w "登录"
    place w "button" 578. 412.
    editLabel w "取消"
    screenshot w "28-login-aligned.png"
    let initial = w.Document.Items
    Assert.Equal("登录",(labelOf initial[3]).Text)
    Assert.Equal("取消",(labelOf initial[4]).Text)
    Assert.NotEqual<string>(initial[3].Children[0].Id,initial[4].Children[0].Id)
    let item = initial[3]
    let corner = at w (item.X+item.W) (item.Y+item.H)
    drag w (at w 416. 412.) (at w 416. 412.)
    drag w corner (corner+Vector(14.,6.))
    let scaled = w.Document.Items[3]
    Assert.True(scaled.W>item.W)
    Assert.True((Scene.bounds scaled).Contains(Scene.bounds (labelOf scaled)))
    let mid = at w 426. 426.
    drag w mid (mid+Vector(-31.,25.))
    Assert.Equal(initial[4],w.Document.Items[4])
    let moved = w.Document.Items[3]
    Assert.NotEqual(scaled.X,moved.X)
    Assert.Equal(moved.X-scaled.X,(labelOf moved).X-(labelOf scaled).X,3)
    screenshot w "28-login.png"
    click w "ungroup"
    Assert.True(w.Document.Items.Length>initial.Length)
    place w "button" 775. 232.
    let last = Array.last w.Document.Items |> labelOf
    Assert.Equal("按钮",last.Text)
    w.Close())

[<Fact>]
let T29_sketch_palette_move_split_and_remove_a_stroke () = ui (fun () ->
    let w = show (newStore())
    search w "简笔画"
    for key in ["person";"home";"laptop";"bubble";"folder";"file";"mobile";"sky";"data"] do
        Assert.True(exists w ("tile_"+key),key)
    screenshot w "29-sketches.png"
    place w "person" 224. 265.
    place w "person" 516. 265.
    place w "laptop" 763. 318.
    let a,b = w.Document.Items[0],w.Document.Items[1]
    Assert.Contains(a.Children,fun item -> item.Kind="pen")
    let head = a.Children[0]
    let p x y = at w x y
    let mid = p (head.X+head.W/2.) (head.Y+head.H/2.)
    drag w mid (mid+Vector(32.,41.))
    let moved = w.Document.Items[0]
    Assert.Equal(a.X+32.,moved.X,2)
    let edge = p (moved.X+moved.W) (moved.Y+moved.H)
    drag w edge (edge+Vector(40.,80.))
    let first = w.Document.Items[0]
    Assert.True(first.H>moved.H)
    click w "ungroup"
    let arm = first.Children |> Array.find (fun o -> o.Kind="pen")
    let path = Scene.vertices arm
    let pick = p ((path[0].X+path[1].X)/2.) ((path[0].Y+path[1].Y)/2.)
    drag w (p 100. 500.) (p 100. 500.)
    drag w pick pick
    Assert.Equal<string list>([arm.Id],selection w)
    let split = w.Document
    press w Key.Delete RawInputModifiers.None
    Assert.Equal(split.Items.Length-1,w.Document.Items.Length)
    Assert.Contains(b,w.Document.Items)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal<Item array>(split.Items,w.Document.Items)
    let before = w.Document
    search w "人物"
    drag w (tile w "person") (Point(25.,220.))
    search w ""
    Assert.Equal(before,w.Document)
    w.Close())

let storeSelection (w:MainWindow) book category name =
    click w "store"
    let form = child w
    Grids.setText form "bookName" book
    Grids.setText form "category" category
    Grids.setText form "symbolName" name
    click form "saveSymbol"
    form

let manage (w:MainWindow) button =
    click w "libraries"
    let d = child w
    click d button
    child w

[<Fact>]
let T30_save_templates_restart_and_delete_library () = ui (fun () ->
    let root = newStore()
    let w = show root
    Assert.False(exists w "store")
    for x in [180.;366.] do place w "rect" x 220.
    drag w (at w 100. 128.) (at w 497. 350.)
    click w "group"
    let form = storeSelection w "我的控件" "导航" "双按钮"
    Assert.False(form.IsVisible)
    let duplicate = storeSelection w "我的控件" "导航" "双按钮"
    Assert.True(duplicate.IsVisible)
    Assert.Contains("重名",(find "error" duplicate :?> TextBlock).Text)
    duplicate.Close()
    w.Close()
    let r = show root
    let book = Assert.Single r.Shelf.Books
    let template = Assert.Single book.Entries
    Assert.Equal("导航",template.Category)
    Assert.False(template.Shared)
    r.NewDocument "二次放置"
    search r "导航"
    screenshot r "30-private.png"
    place r template.Key 292. 220.
    place r template.Key 703. 336.
    let a,b = r.Document.Items[0],r.Document.Items[1]
    Assert.NotEqual<string>(a.Children[0].Id,b.Children[0].Id)
    let loc = at r (a.X+30.) (a.Y+36.)
    drag r loc (loc+Vector(30.,66.))
    click r "color1"
    Assert.Equal(b,r.Document.Items[1])
    Assert.Equal(template,(Assert.Single r.Shelf.Books).Entries[0])
    let rename button value =
        let d = manage r button
        Grids.setText d "rename" value
        click d "acceptName"
    rename ("renameBook_"+book.Key) "改名的图库"
    rename ("renameSymbol_"+template.Key) "双入口"
    Assert.Equal("双入口",r.Shelf.Books[0].Entries[0].Name)
    let cancel = manage r ("deleteBook_"+book.Key)
    click cancel "cancel"
    Assert.Equal("改名的图库",r.Shelf.Books[0].Name)
    let remove = manage r ("deleteBook_"+book.Key)
    click remove "confirmDelete"
    Assert.Empty r.Shelf.Books
    let now = r.Document
    r.Close()
    let again = show root
    Assert.Equal(now,again.Document)
    Assert.Empty again.Shelf.Books
    let first = again.Document.Items[0]
    let p = Images.position again (first.X+20.) (first.Y+15.)
    drag again p p
    click again "ungroup"
    Assert.Equal(3,again.Document.Items.Length)
    again.Close())

[<Fact>]
let T30_create_empty_library_and_remove_entry () = ui (fun () ->
    let w = show (newStore())
    let create = manage w "newBook"
    Grids.setText create "rename" "我的画笔"
    click create "acceptName"
    Assert.Empty((Assert.Single w.Shelf.Books).Entries)
    place w "circle" 340. 260.
    storeSelection w "我的画笔" "基础" "椭圆" |> ignore
    let entry = Assert.Single w.Shelf.Symbols
    let deletion = manage w ("deleteSymbol_"+entry.Key)
    click deletion "confirmDelete"
    Assert.Empty w.Shelf.Symbols
    Assert.Single w.Document.Items |> ignore
    w.Close())

let packedLibrary (w:MainWindow) =
    use image = Images.synthetic 360 190 "#F8F8F9"
    Images.paste w image
    click w "toggleLock"
    let imageItem = w.Document.Items[0]
    let _ = w.Shelf.SaveSelection("配图","背景","配图一",[|imageItem|])
    place w "rect" 426. 270.
    let _ = w.Shelf.SaveSelection("配图","组合","配图二",w.Document.Items)
    let other = Templates.text 16. Templates.navy "另一本库不导出的文字"
    w.Shelf.SaveSelection("私人","注释","草稿",[|other|]) |> ignore
    w.Shelf.Books[0]

[<Fact>]
let T31_pack_selected_library_offline () = ui (fun () ->
    let root = newStore()
    let w = show root
    let book = packedLibrary w
    let token = w.Share()
    w.Shelf.UpdateEntry(book.Key,book.Entries[0].Key,fun entry -> {entry with Shared=true})
    let d = manage w ("exportBook_"+book.Key)
    Assert.Contains("2 个组件",(find "scope" d :?> TextBlock).Text)
    Assert.Contains("1 张",(find "scope" d :?> TextBlock).Text)
    click d "cancel"
    let path = IO.Path.Combine(root,"pair.agentcanvaslib")
    IO.File.WriteAllText(path,"旧文件")
    let packed = w.Shelf.Export book.Key
    do
        use blocked = new IO.FileStream(path,IO.FileMode.Open,IO.FileAccess.Read,IO.FileShare.None)
        let failure = Record.Exception(Action(fun () -> packed.Write path))
        Assert.True((failure :? IO.IOException) || (failure :? UnauthorizedAccessException))
    Assert.Equal("旧文件",IO.File.ReadAllText path)
    packed.Write path
    let payload = IO.File.ReadAllText path
    for forbidden in ["另一本库";token;w.Server.PairingKey;"Shared";"shared";root;w.Document.Id;book.Key] do
        Assert.DoesNotContain(forbidden,payload)
    let json = Text.Json.Nodes.JsonNode.Parse payload
    Assert.Equal("agentcanvas-library",json["format"].GetValue<string>())
    Assert.Equal(1,json["version"].GetValue<int>())
    let entries = json["items"].AsArray()
    Assert.Equal(2,entries.Count)
    Assert.Equal("本机自建",entries[0].["source"].GetValue<string>())
    Assert.Equal("组合",entries[1].["category"].GetValue<string>())
    let image = Assert.Single(json["images"].AsArray())
    let png = image["png"].GetValue<string>() |> Convert.FromBase64String
    use decoded = new Avalonia.Media.Imaging.Bitmap(new IO.MemoryStream(png))
    Assert.Equal(PixelSize(360,190),decoded.PixelSize)
    evidence "31-static.agentcanvaslib" (IO.File.ReadAllBytes path)
    Assert.Equal(2,w.Shelf.Books.Length)
    w.Close())

let samplePack () =
    let dir = Environment.GetEnvironmentVariable "AGENTCANVAS_EVIDENCE"
    let existing = if isNull dir then "" else IO.Path.Combine(dir,"31-static.agentcanvaslib")
    if IO.File.Exists existing then IO.File.ReadAllBytes existing
    else
        let source = show (newStore())
        let book = packedLibrary source
        let bytes = (source.Shelf.Export book.Key).Bytes()
        source.Close()
        bytes

[<Fact>]
let T32_preview_select_and_merge_with_conflicts () = ui (fun () ->
    let file = IO.Path.Combine(newStore(),"pair.agentcanvaslib")
    let sample = samplePack()
    IO.File.WriteAllBytes(file,sample)
    let root = newStore()
    let w = show root
    let openFile () =
        w.ImportFile file
        child w
    let cancel = openFile()
    screenshot cancel "32-preview.png"
    click cancel "cancel"
    Assert.Empty w.Shelf.Books
    let partial = openFile()
    click partial "choose0"
    click partial "acceptImport"
    let second = Assert.Single w.Shelf.Symbols
    Assert.False(second.Shared)
    Assert.Equal("配图二",second.Name)
    Assert.Equal("组合",second.Category)
    Assert.Equal("本机自建",second.Source)
    let merge = openFile()
    click merge "acceptImport"
    Assert.Equal(2,w.Shelf.Symbols.Length)
    let again = openFile()
    click again "keepBoth"
    click again "acceptImport"
    Assert.Equal(4,w.Shelf.Symbols.Length)
    Assert.Equal(second,w.Shelf.Symbols[0])
    place w second.Key 300. 310.
    click w "ungroup"
    let entries = w.Document.Items
    Assert.Equal("image",entries[0].Kind)
    Assert.Equal("rect",entries[1].Kind)
    w.Close()
    let r = show root
    Assert.Equal<Item array>(entries,r.Document.Items)
    Assert.Equal<byte array>(sample,IO.File.ReadAllBytes file)
    screenshot r "32-reopened.png"
    r.Close())

[<Fact>]
let T32_reject_damaged_missing_and_limits () = ui (fun () ->
    let sample = samplePack()
    let w = show (newStore())
    w.Shelf.Create "原有库" |> ignore
    let dir = newStore()
    let file = IO.Path.Combine(dir,"invalid.agentcanvaslib")
    let read () = Text.Json.Nodes.JsonNode.Parse(sample)
    let bad (json:Text.Json.Nodes.JsonNode) =
        IO.File.WriteAllText(file,json.ToJsonString())
        w.ImportFile file
        Assert.Empty(w.OwnedWindows)
        Assert.Contains("导入",(find "notice" w :?> TextBlock).Text)
        Assert.Equal("原有库",(Assert.Single w.Shelf.Books).Name)
    let version = read()
    version["version"] <- Text.Json.Nodes.JsonValue.Create 99
    bad version
    let missing = read()
    missing["images"].AsArray().Clear()
    bad missing
    let external = read()
    external["items"].[0].["shape"].["asset"] <- Text.Json.Nodes.JsonValue.Create "https://example.invalid/hidden.png"
    bad external
    let entries = read()
    let list = entries["items"].AsArray()
    while list.Count<256 do list.Add(list[1].DeepClone())
    IO.File.WriteAllText(file,entries.ToJsonString())
    let preview = Importer.read file
    Assert.Equal(256,preview.Package.Items.Length)
    list.Add(list[1].DeepClone())
    bad entries
    let broken = read()
    broken["images"].[0].["png"] <- Text.Json.Nodes.JsonValue.Create "AAAA"
    bad broken
    IO.File.WriteAllText(file,"{broken")
    Assert.Throws<CanvasError>(fun () -> Importer.read file |> ignore) |> ignore
    w.Close())

[<Fact>]
let T32_limit_boundaries () = ui (fun () ->
    let path = IO.Path.Combine(newStore(),"limits.agentcanvaslib")
    let read () = Importer.read path |> ignore
    let rectangle = Scene.shape "rect"
    let pack shape =
        { Format="agentcanvas-library";Version=1;Name="限额"; Images=[||]
          Items=[|{Name="样本";Category="测试";Source="自制";Shape=shape}|] }
    let check create limit =
        IO.File.WriteAllBytes(path,(pack (create limit)).Bytes())
        read()
        IO.File.WriteAllBytes(path,(pack (create (limit+1))).Bytes())
        Assert.Throws<CanvasError>(fun () -> read()) |> ignore
    check (fun n -> Scene.group (Array.create (n-1) rectangle)) 4096
    check (fun n -> {Scene.shape "pen" with Points=Array.init n (fun i -> {U=float i;V=0.})}) 100000
    let baseBytes = (pack rectangle).Bytes()
    do
        use f = new IO.FileStream(path,IO.FileMode.Create)
        f.Write(baseBytes)
        let spaces = Array.create 65536 32uy
        while f.Position<int64 LibraryFormat.maxBytes do
            f.Write(spaces,0,min spaces.Length (LibraryFormat.maxBytes-int f.Position))
    read()
    do
        use stream = new IO.FileStream(path,IO.FileMode.Append)
        stream.WriteByte 32uy
    Assert.Throws<CanvasError>(fun () -> read()) |> ignore)

[<Fact>]
let T38_examples_are_native_editable_and_independent () = ui (fun () ->
    let root = newStore()
    let w = show root
    w.Width <- 1440.
    w.Height <- 900.
    pump()
    screenshot w "38-start.png"
    click w "loginDemo"
    let demo = w.Document
    Assert.Equal("登录流程设计",demo.Title)
    Assert.Contains(demo.Items,fun o -> o.Kind="note" && o.Text.Contains("重置页"))
    Assert.Contains(demo.Items,fun o -> o.Kind="arrow")
    Assert.DoesNotContain(demo.Items,fun o -> o.Kind="image")
    screenshot w "38-login.png"
    let frame = demo.Items |> Array.find (fun o -> o.Kind="group" && o.W>300.)
    let p = Images.position w (frame.X+96.) (frame.Y+16.)
    drag w p (p+Vector(0.,35.))
    let moved = w.Document.Items |> Array.find (fun o -> o.Id=frame.Id)
    Assert.True(moved.Y>frame.Y)
    press w Key.Z RawInputModifiers.Control
    Assert.Equal<Item array>(demo.Items,w.Document.Items)
    let viewId = w.Share()
    w.NewDocument "临时空白"
    pump()
    click w "gridDemo"
    let grid = w.Document.Items |> Array.find (fun o -> o.Kind="grid")
    Assert.Equal("?",grid.Cells[8].Value)
    let center = (Puzzle.rect grid 2 4).Center
    let p = Images.position w center.X center.Y
    drag w p p
    click w "showAnswer"
    Assert.Equal("5",(w.Document.Items |> Array.find (fun o -> o.Kind="grid")).Cells[8].Value)
    screenshot w "38-explained.png"
    press w Key.Z RawInputModifiers.Control
    Assert.Contains(w.Document.Items,fun o -> o.Kind="grid" && o.Cells[8].Value="?")
    w.NewDocument "通过 ID 查找"
    pump()
    click w "openById"
    let prompt = child w
    prompt.KeyTextInput viewId
    click prompt "confirm"
    Assert.True w.IsReadOnly
    Assert.Equal<Item array>(demo.Items,w.Document.Items)
    click w "help"
    let tips = child w
    screenshot tips "38-help.png"
    tips.Close()
    w.Close())

[<Fact>]
let T38_mixed_symbol_round_trip_via_selection () = ui (fun () ->
    let a = newStore()
    let w = show a
    use image = Images.synthetic 720 380 "#F2F5FB"
    Images.paste w image
    click w "toggleLock"
    let p = Images.position w
    Images.putText w (p 100. 56.) "确认这一步"
    click w "tool_pen"
    stroke w [|p 94. 102.;p 149. 110.;p 202. 92.;p 257. 101.|]
    press w Key.V RawInputModifiers.None
    press w Key.A RawInputModifiers.Control
    Assert.Equal(3,(selection w).Length)
    storeSelection w "我的交互" "自制" "批注按钮" |> ignore
    let entry = Assert.Single w.Shelf.Books
    let path = IO.Path.Combine(a,"mixed.agentcanvaslib")
    (w.Shelf.Export entry.Key).Write path
    w.Close()
    let b = newStore()
    let r = show b
    r.ImportFile path
    click (child r) "acceptImport"
    let symbol = Assert.Single r.Shelf.Symbols
    Assert.False(symbol.Shared)
    Assert.DoesNotContain(r.Shelf.Available,fun s -> s.Key=symbol.Key)
    r.ZoomAt(0.65,Point(500.,314.))
    for x in [268.;766.] do place r symbol.Key x 314.
    r.Fit()
    pump()
    let first,second = r.Document.Items[0],r.Document.Items[1]
    Assert.Equal(first.W,second.W)
    Assert.Equal(first.H,second.H)
    let point = Images.position r (first.X+30.) (first.Y+50.)
    drag r point point
    editLabel r "换成我的文字"
    let changed = r.Document.Items[0]
    Assert.Equal("换成我的文字",(labelOf changed).Text)
    Assert.Equal("确认这一步",(labelOf second).Text)
    Assert.Equal(second,r.Document.Items[1])
    let verify kind = Assert.Single(all changed |> Seq.filter (fun o -> o.Kind=kind))
    Assert.Equal(4,(verify "pen").Points.Length)
    Assert.False((verify "image").Background)
    screenshot r "38-mixed.png"
    let png = Rendering.png (Images.copyImage r)
    let remove = manage r ("deleteBook_"+r.Shelf.Books[0].Key)
    click remove "confirmDelete"
    r.Close()
    let reopened = show b
    Assert.Empty reopened.Shelf.Books
    Assert.Equal<byte array>(png,Rendering.png (Images.copyImage reopened))
    reopened.Close())

[<Fact>]
let T28_multiline_label_stays_inside_button () = ui (fun () ->
    let w = show (newStore())
    place w "button" 452. 295.
    let before = Assert.Single w.Document.Items
    click w "editText"
    let d = child w
    d.KeyTextInput "确认"
    for line in ["继续";"提交"] do
        press d Key.Enter RawInputModifiers.None
        d.KeyTextInput line
    click d "commitText"
    let edited = Assert.Single w.Document.Items
    let label = labelOf edited
    Assert.Equal("确认\n继续\n提交",label.Text)
    Assert.Equal(before.Children[0],edited.Children[0])
    Assert.True((Scene.bounds before.Children[0]).Contains(Scene.bounds label))
    Assert.True((Scene.bounds before).Contains(Scene.bounds label))
    screenshot w "28-lines.png"
    w.Close())

[<Fact>]
let T32_grid_import_rejects_multiline_cells () = ui (fun () ->
    let path = IO.Path.Combine(newStore(),"grid.agentcanvaslib")
    let grid = Puzzle.create 1 2 true "" 60.
    let read text =
        let cells = Array.create 2 {Puzzle.emptyCell with Value=text}
        let pack =
            { Format="agentcanvas-library";Version=1;Name="格子";Images=[||]
              Items=[|{Name="演示";Category="填格";Source="自制";Shape={grid with Cells=cells}}|] }
        IO.File.WriteAllBytes(path,pack.Bytes())
        Importer.read path |> ignore
    read "12345678"
    for text in ["1\n2";"a\rb";"123456789"] do
        Assert.Throws<CanvasError>(fun () -> read text) |> ignore)
