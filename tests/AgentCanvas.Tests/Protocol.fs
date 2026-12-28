module AgentCanvas.Tests.Protocol

open System
open System.Net
open System.Net.Http
open System.Threading.Tasks
open System.Collections.Generic
open ModelContextProtocol.Client
open Xunit
open AgentCanvas

let client (server:LocalServer) =
    let options = HttpClientTransportOptions(Endpoint=server.Endpoint, TransportMode=HttpTransportMode.StreamableHttp)
    options.AdditionalHeaders <- Dictionary<string,string>(dict ["Authorization","Bearer " + server.PairingKey])
    McpClient.CreateAsync(new HttpClientTransport(options))

[<Fact>]
let T03_pairing_and_loopback () = task {
    use store = new Store(Desktop.newStore())
    let server = LocalServer(store)
    do! server.Start(0)
    let url = server.Endpoint
    Assert.Equal("127.0.0.1",url.Host)
    use http = new HttpClient()
    let status key host origin = task {
        use req = new HttpRequestMessage(HttpMethod.Get,url)
        if key<>"" then req.Headers.Add("Authorization","Bearer " + key)
        if host<>"" then req.Headers.Host <- host
        if origin<>"" then req.Headers.Add("Origin",origin)
        use! response = http.SendAsync req
        return response.StatusCode
    }
    let! missing = status "" "" ""
    let! wrong = status "invalid" "" ""
    let! host = status server.PairingKey "wrong.invalid" ""
    let! origin = status server.PairingKey "" "https://wrong.invalid"
    Assert.Equal(HttpStatusCode.Unauthorized,missing)
    Assert.Equal(HttpStatusCode.Unauthorized,wrong)
    Assert.Equal(HttpStatusCode.Forbidden,host)
    Assert.Equal(HttpStatusCode.Forbidden,origin)
    use! paired = client server
    let! tools = paired.ListToolsAsync()
    Assert.NotNull(tools)
    let other = LocalServer(store)
    let! conflict = Record.ExceptionAsync(fun () -> other.Start(url.Port))
    Assert.NotNull(conflict)
    Assert.False(other.Running)
    do! server.Stop()
    let! closed = Record.ExceptionAsync(fun () -> paired.ListToolsAsync().AsTask())
    Assert.NotNull(closed)
    do! server.Start(url.Port)
    use! second = client server
    let! _ = second.ListToolsAsync()
    do! server.Stop()
}

open System.Text.Json.Nodes
open ModelContextProtocol.Protocol
open AgentCanvas.Tests.Desktop
open Avalonia.Headless

let call (c:McpClient) name (args:(string*obj) list) =
    c.CallToolAsync(name,Dictionary<string,obj>(dict args)).AsTask()

let body (result:CallToolResult) = (result.Content[0] :?> TextContentBlock).Text
let json r = JsonNode.Parse(body r)
let good (r:CallToolResult) = Assert.False(r.IsError.GetValueOrDefault(),body r)
let rejected (r:CallToolResult) = Assert.True(r.IsError.GetValueOrDefault())

let scenarioAt root f =
    DesktopSession.Instance.Dispatch<int>(Func<Task<int>>(fun () -> task {
        let w = show root
        let server = w.Server
        do! server.Start 0
        use! c = client server
        let! failure = Record.ExceptionAsync(fun () -> f w c)
        do! server.Stop()
        w.Close()
        if not (isNull failure) then Runtime.ExceptionServices.ExceptionDispatchInfo.Throw failure
        return 0
    }), Threading.CancellationToken.None) :> Task

let scenario f = scenarioAt (newStore()) f

[<Fact>]
let T05_read_by_id () = scenario (fun w c -> task {
    let tile = find "tile_rect" w |> center w
    drag w tile (Avalonia.Point(540.,260.))
    let token = w.Share()
    let first = w.Document.Items[0]
    drag w tile (Avalonia.Point(810.,490.))
    let! r = call c "read_canvas" ["canvas_id",token]
    good r
    let data = json r
    Assert.Equal(1,data["items"].AsArray().Count)
    Assert.Equal(first.Id,data["items"].[0].["id"].GetValue<string>())
    Assert.DoesNotContain(w.Document.Id, body r)
    Assert.DoesNotContain(token,body r)
    let image = (r.Content[1] :?> ImageContentBlock).DecodedData.ToArray()
    evidence "05-read.png" image
    use bitmap = new Avalonia.Media.Imaging.Bitmap(new IO.MemoryStream(image))
    Assert.Equal(data["width"].GetValue<int>(),bitmap.PixelSize.Width)
    Assert.Equal(130,bitmap.PixelSize.Width)
    let! single = call c "read_canvas" ["canvas_id",token;"object_id",first.Id;"output","objects"]
    good single
    Assert.Single(single.Content) |> ignore
    let! denied = call c "read_canvas" ["canvas_id",token;"object_id",w.Document.Items[1].Id]
    rejected denied
    let! big = call c "read_canvas" ["canvas_id",token;"scale",100]
    rejected big
    let! png = call c "read_canvas" ["canvas_id",token;"output","image"]
    good png
    Assert.DoesNotContain(first.Id,body png)
    let! available = c.ListToolsAsync()
    Assert.DoesNotContain(available,fun tool -> tool.Name="list_canvases")
    w.NewDocument("其他画布")
    drag w tile (Avalonia.Point(600.,360.))
    let! foreign = call c "read_canvas" ["canvas_id",token;"object_id",w.Document.Items[0].Id]
    rejected foreign
    w.OpenDocument(w.Recent |> Array.find (fun d -> d.Name<>"其他画布") |> fun d -> d.Key)
    w.Revoke token
    let! revoked = call c "read_canvas" ["canvas_id",token]
    rejected revoked
})

let rect (x:int) (y:int) (width:int) = {| kind="rect"; x=x; y=y; width=width; height=80 |}

[<Fact>]
let T06_create_and_open () = scenario (fun w c -> task {
    let mine = w.Document
    let before = w.Recent.Length
    let! bad = call c "create_canvas" ["items",[|rect 0 0 10;rect 1 2 -50|]]
    rejected bad
    Assert.Equal(before,w.Recent.Length)
    let! created = call c "create_canvas" ["title","两张卡片";"items",[|rect 0 0 140;rect 240 50 170|]]
    good created
    Assert.Equal(2,created.Content.Count)
    Assert.Equal(mine,w.Document)
    Assert.Equal(before+1,w.Recent.Length)
    let id = (json created).["readId"].GetValue<string>()
    Assert.True(w.OpenId id)
    Assert.Equal(2,w.Document.Items.Length)
    Assert.Equal(240.,w.Document.Items[1].X)
    Assert.Equal("两张卡片",w.Document.Title)
})

[<Fact>]
let T06_failed_storage_and_restart () = task {
    let root = newStore()
    let mutable id = ""
    do! scenarioAt root (fun w c -> task {
        use locked = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={root}/canvas.db;Pooling=False")
        locked.Open()
        use tx = locked.BeginTransaction()
        let args = ["items",box [|rect 30 50 30|];"image",box false]
        let! bad = call c "create_canvas" args
        rejected bad
        Assert.Single(w.Recent) |> ignore
        tx.Rollback()
        let! ok = call c "create_canvas" args
        good ok
        Assert.Single(ok.Content) |> ignore
        id <- (json ok).["readId"].GetValue<string>()
    })
    do! ui (fun () ->
        let w = show root
        Assert.True(w.OpenId id)
        Assert.Equal(30.,w.Document.Items[0].X)
        w.Close())
}

let readId c token = call c "read_canvas" ["canvas_id",token;"output","objects"]

[<Fact>]
let T20_independent_grants_restart_revocation () = task {
    let root = newStore()
    let mutable a,b,d = "","",""
    do! scenarioAt root (fun w c -> task {
        let tile = find "tile_rect" w |> center w
        drag w tile (at w 230. 222.)
        a <- w.Share()
        b <- w.ShareEditable()
        let key = w.Document.Id
        drag w tile (at w 460. 338.)
        d <- w.Share()
        drag w tile (at w 680. 446.)
        Assert.Equal(3,w.Grants.Length)
        Assert.Single(w.Grants |> Array.filter (fun g -> g.Editable)) |> ignore
        for token,access,count in [a,"read",1;b,"edit",3;d,"read",2] do
            let! r = readId c token
            good r
            Assert.Equal(count,(json r).["items"].AsArray().Count)
            Assert.Equal(access,(json r).["access"].GetValue<string>())
            for forbidden in [a;b;d;key;w.Server.PairingKey] do Assert.DoesNotContain(forbidden,body r)
        Assert.True(w.OpenId b)
        Assert.False(w.IsReadOnly)
        w.Revoke b
        Assert.Equal(2,w.Grants.Length)
        for token in [w.Server.PairingKey;key;b] do
            let! denied = readId c token
            rejected denied
    })
    do! scenarioAt root (fun w c -> task {
        let! denied = readId c b
        rejected denied
        Assert.False(w.OpenId b)
        for token in [a;d] do
            let! r = readId c token
            good r
            Assert.True(w.OpenId token)
            Assert.True(w.IsReadOnly)
            Assert.Throws<InvalidOperationException>(fun () -> w.ShareEditable() |> ignore) |> ignore
    })
}

let change c token version (ops:obj array) =
    call c "apply_changes" ["canvas_id",token; "base_version",version; "changes",ops]

let addRect x = box {| op="add"; kind="rect"; x=x; y=306; width=117; height=82 |}
let moveRect id x = box {| op="update"; id=id; x=x |}
let del id = box {| op="delete"; id=id |}

[<Fact>]
let T21_atomic_edits_match_desktop_and_undo () = scenario (fun w c -> task {
    let tile = find "tile_rect" w |> center w
    for x in [260.;500.] do drag w tile (at w x 280.)
    let original = w.Document
    let a,b = original.Items[0],original.Items[1]
    let editor,viewer,v = w.ShareEditable(),w.Share(),original.Version
    let submit = change c editor v
    let! invalid = submit [|del b.Id;moveRect a.Id 15;del "wrong"|]
    rejected invalid
    let! ro = change c viewer v [|del b.Id|]
    rejected ro
    Assert.Equal(original,w.Document)
    let! ok = submit [|addRect 622;moveRect a.Id 10;del b.Id|]
    good ok
    let after = w.Document
    Assert.Equal(2,after.Items.Length)
    Assert.Equal(a.Id,after.Items[0].Id)
    Assert.Equal(10.,after.Items[0].X)
    Assert.Equal(622.,after.Items[1].X)
    Assert.Equal(v+1,after.Version)
    Assert.Equal(after.Version,(json ok).["version"].GetValue<int>())
    Assert.DoesNotContain(editor,body ok)
    let frozen = (json ok).["readId"].GetValue<string>()
    let png = (ok.Content[1] :?> ImageContentBlock).DecodedData.ToArray()
    let clipboard = Images.copyImage w
    Assert.Equal<byte array>(png,Rendering.png clipboard)
    press w Avalonia.Input.Key.Z Avalonia.Input.RawInputModifiers.Control
    Assert.Equal<Item array>(original.Items,w.Document.Items)
    Assert.Equal(v+2,w.Document.Version)
    let! stale = submit [|del b.Id|]
    rejected stale
    Assert.Contains(string w.Document.Version,body stale)
    let! fresh = readId c editor
    good fresh
    let! retry = change c editor ((json fresh).["version"].GetValue<int>()) [|del b.Id|]
    good retry
    w.Revoke editor
    let! denied = change c editor w.Document.Version [|del a.Id|]
    rejected denied
    Assert.Equal(a,Assert.Single(w.Document.Items))
    Assert.True(w.OpenId frozen)
    Assert.True(w.IsReadOnly)
    Assert.Equal(after,w.Document)
})

[<Fact>]
let T21_storage_failure_and_creator_credential () =
    let dir = newStore()
    scenarioAt dir (fun w c -> task {
        let create more =
            call c "create_canvas" (["items",box [|rect 10 10 100|]] @ more)
        let! ro = create []
        good ro
        Assert.DoesNotContain("editId",body ro)
        let! edit = create ["editable",box true]
        good edit
        let key = (json edit).["editId"].GetValue<string>()
        Assert.True(w.OpenId key)
        let before = w.Document
        let grants = w.Grants.Length
        use locked = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dir}/canvas.db;Pooling=False")
        locked.Open()
        use tx = locked.BeginTransaction()
        let! failed = change c key before.Version [|addRect 600|]
        rejected failed
        tx.Rollback()
        Assert.Equal(before,w.Document)
        Assert.Equal(grants,w.Grants.Length)
        let! read = readId c key
        Assert.Single((json read).["items"].AsArray()) |> ignore
        let! accepted = change c key before.Version [|addRect 600|]
        good accepted
        Assert.Equal(2,w.Document.Items.Length)
    })

[<Fact>]
let T21_wait_for_human_then_serialize_two_clients () = scenario (fun w first -> task {
    use! second = client w.Server
    let p,q = at w 322. 233.,at w 410. 280.
    drag w (find "tile_rect" w |> center w) p
    let editor = w.ShareEditable()
    let v = w.Document.Version
    w.MouseDown(p,Avalonia.Input.MouseButton.Left)
    w.MouseMove q
    let during = change first editor v [|addRect 500|]
    do! Task.Delay 200
    Assert.False(during.IsCompleted)
    w.MouseUp(q,Avalonia.Input.MouseButton.Left)
    let! delayed = during
    rejected delayed
    Assert.Single(w.Document.Items) |> ignore
    let current = w.Document.Version
    let! race = Task.WhenAll [|change first editor current [|addRect 660|];change second editor current [|addRect 810|]|]
    Assert.Single(race |> Array.filter (fun r -> r.IsError.GetValueOrDefault())) |> ignore
    Assert.Equal(current+1,w.Document.Version)
    Assert.Equal(2,w.Document.Items.Length)
})

[<Fact>]
let T22_annotation_coordinates_and_composition () = scenario (fun w c -> task {
    use img = Images.synthetic 1920 1080 "#E2EFF7"
    do
        use ctx = img.CreateDrawingContext(false)
        ctx.DrawEllipse(Avalonia.Media.Brushes.Navy,null,Avalonia.Point(1440.,810.),16.,16.)
    Images.paste w img
    let background = Assert.Single w.Document.Items
    let editor = w.ShareEditable()
    let version = w.Document.Version
    let! small = call c "read_canvas" ["canvas_id",editor;"scale",0.5]
    good small
    evidence "22-half.png" ((small.Content[1] :?> ImageContentBlock).DecodedData.ToArray())
    let data = json small
    Assert.Equal(1920,data["sourceWidth"].GetValue<int>())
    Assert.Equal(1080,data["sourceHeight"].GetValue<int>())
    Assert.Equal(960,data["width"].GetValue<int>())
    Assert.Equal(540,data["height"].GetValue<int>())
    Assert.DoesNotContain(background.Asset,body small)
    let sx = (720. / data["scale"].GetValue<float>() + data["offsetX"].GetValue<float>() - data["sourceX"].GetValue<float>()) / data["sourceScaleX"].GetValue<float>()
    Assert.Equal(1440.,sx)
    let point x y = [|x;y|]
    let arrow = box {| op="add"; kind="arrow"; x=1000; y=665; x2=1440; y2=810; stroke="#FE4747"; weight=6 |}
    let text = box {| op="add"; kind="text"; x=855; y=594; text="确认这一步"; fontSize=36 |}
    let pen = box {| op="add"; kind="pen"; points=[|point 1510 810;point 1440 740;point 1370 810;point 1440 880;point 1510 810|]; weight=5 |}
    let submit = change c editor version
    for invalid in [|del background.Id;moveRect background.Id 120;addRect 2000000;box {|op="add";kind="pen";points=[|[|4|]|]|}|] do
        let! bad = submit [|text;invalid|]
        rejected bad
        Assert.Equal(version,w.Document.Version)
    let! drawn = submit [|arrow;text;pen|]
    good drawn
    let edited = w.Document
    Assert.Equal(background,edited.Items[0])
    let tip = Scene.vertices edited.Items[1] |> Array.last
    Assert.Equal(Avalonia.Point(1440.,810.),tip)
    Assert.Equal("确认这一步",edited.Items[2].Text)
    Assert.Equal("pen",edited.Items[3].Kind)
    evidence "22-annotated.png" ((drawn.Content[1] :?> ImageContentBlock).DecodedData.ToArray())
    press w Avalonia.Input.Key.Z Avalonia.Input.RawInputModifiers.Control
    Assert.Equal(background,Assert.Single w.Document.Items)
    press w Avalonia.Input.Key.Y Avalonia.Input.RawInputModifiers.Control
    w.ZoomAt(0.60,Avalonia.Point(500.,320.))
    let pt = Images.position w
    for index,x,y in [1,1220.,737.5;3,1440.,880.;2,925.,610.] do
        drag w (pt x y) (pt x y)
        Assert.Equal<string list>([edited.Items[index].Id],selection w)
        click w "color5"
        press w Avalonia.Input.Key.Delete Avalonia.Input.RawInputModifiers.None
    Assert.Equal(background,Assert.Single w.Document.Items)
    click w "tool_text"
    drag w (pt 435. 480.) (pt 435. 480.)
    let dialog = child w
    dialog.KeyTextInput "文字尚未提交"
    let pending = change c editor w.Document.Version [|arrow|]
    do! Task.Delay 180
    Assert.False(pending.IsCompleted)
    press dialog Avalonia.Input.Key.Escape Avalonia.Input.RawInputModifiers.None
    let! accepted = pending
    good accepted
    Assert.Equal(2,w.Document.Items.Length)
    click w "toggleLock"
    let source = pt 330. 340.
    drag w source (source+Avalonia.Vector(48.,24.))
    click w "toggleLock"
    let moved = w.Document.Items[0]
    Assert.Equal(80.,moved.X,3)
    Assert.Equal(40.,moved.Y,3)
    let! extra = change c editor w.Document.Version [|arrow|]
    good extra
    let endPoint = Scene.vertices w.Document.Items[2] |> Array.last
    Assert.Equal(moved.X+1440.,endPoint.X,3)
    Assert.Equal(moved.Y+810.,endPoint.Y,3)
})

[<Fact>]
let T23_copy_frozen_without_later_objects () =
    let root = newStore()
    scenarioAt root (fun w c -> task {
        let tile = find "tile_rect" w |> center w
        drag w tile (at w 200. 200.)
        let old = w.Share()
        let a = w.Document.Items[0]
        drag w tile (at w 550. 280.)
        let original = w.Document
        let duplicate () = call c "copy_canvas" ["canvas_id",old]
        use locked = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={root}/canvas.db;Pooling=False")
        locked.Open()
        use tx = locked.BeginTransaction()
        let! failure = duplicate()
        rejected failure
        tx.Rollback()
        Assert.Single(w.Recent) |> ignore
        let! reply = duplicate()
        good reply
        let info = json reply
        for forbidden in [old;original.Id;a.Id;original.Items[1].Id] do Assert.DoesNotContain(forbidden,body reply)
        let edit,view = info["editId"].GetValue<string>(),info["readId"].GetValue<string>()
        Assert.Equal(2,w.Recent.Length)
        Assert.Contains("副本",w.Recent[0].Name)
        Assert.Equal(original,w.Document)
        let! wrong = change c edit 1 [|del a.Id|]
        rejected wrong
        let! updated = change c edit 1 [|addRect 840|]
        good updated
        Assert.Equal(original,w.Document)
        w.Revoke old
        let! noMore = duplicate()
        rejected noMore
        Assert.True(w.OpenId view)
        Assert.Single(w.Document.Items) |> ignore
        Assert.Equal(a.X,w.Document.Items[0].X)
        Assert.True(w.OpenId edit)
        Assert.Equal(840.,w.Document.Items[1].X)
        let! again = change c edit w.Document.Version [|del w.Document.Items[1].Id|]
        good again
        w.OpenDocument original.Id
        Assert.Equal(original,w.Document)
    })

[<Fact>]
let T24_tray_lifecycle_preserves_service () =
    DesktopSession.Instance.Dispatch<int>(Func<Task<int>>(fun () -> task {
        let root = newStore()
        let w = show root
        let session = TraySession(w)
        do! w.Server.Start 0
        let uri = w.Server.Endpoint
        use! c = client w.Server
        session.Minimize()
        pump()
        Assert.False(w.IsVisible)
        Assert.Contains("已开启",session.Status)
        let! tools = c.ListToolsAsync()
        Assert.NotEmpty tools
        session.Restore()
        pump()
        Assert.True(w.IsVisible)
        Assert.Equal(uri,w.Server.Endpoint)
        do! w.Server.Stop()
        session.Minimize()
        pump()
        Assert.Contains("已关闭",session.Status)
        Assert.False(w.Server.Running)
        session.Restore()
        do! w.Server.Start uri.Port
        session.Exit()
        pump()
        Assert.False(w.Server.Running)
        Assert.False(w.IsVisible)
        Assert.False(session.Active)
        let again = show root
        do! again.Server.Start uri.Port
        do! again.Server.Stop()
        again.Close()
        return 0
    }),Threading.CancellationToken.None) :> Task

let puzzleOps (row:int) col text =
    box {| row=row; column=col; text=text; fill=(if col=4 then "#00786D" else "#D6F5ED"); emphasis=(col=4) |}

[<Fact>]
let T26_grid_step_and_non_square () = scenario (fun w c -> task {
    let grid rows cols cells = box {|kind="grid";rows=rows;columns=cols;labels=true;cellSize=90;caption="第 2 行第 4 列填几？";cells=cells|}
    let create item = call c "create_canvas" ["items",[|item|];"editable",true]
    let cells = [|"2";"3";"4";"?";"1"|] |> Array.mapi (fun i label -> puzzleOps 2 (i+1) label)
    let! prompt = create (grid 5 5 cells)
    good prompt
    let info = json prompt
    let starter = info["readId"].GetValue<string>()
    let editor = info["editId"].GetValue<string>()
    let key = info["items"].[0].["id"].GetValue<string>()
    let setCell row col = box {|op="set_cell";id=key;row=row;column=col;text="5"|}
    let explain = box {|op="update";id=key;caption="第 2 行已有 2、3、4、1，只缺 5。"|}
    for row,col in [0,3;1,6] do
        let! invalid = change c editor 1 [|explain;setCell row col|]
        rejected invalid
        let! unchanged = readId c editor
        Assert.Equal(1,(json unchanged).["version"].GetValue<int>())
    let! answer = change c editor 1 [|setCell 2 4;explain|]
    good answer
    let! stale = change c editor 1 [|setCell 3 5|]
    rejected stale
    evidence "26-puzzle.png" ((prompt.Content[1] :?> ImageContentBlock).DecodedData.ToArray())
    evidence "26-answer.png" ((answer.Content[1] :?> ImageContentBlock).DecodedData.ToArray())
    Assert.True(w.OpenId starter)
    let puzzle = w.Document.Items[0]
    Assert.Equal("?",puzzle.Cells[8].Value)
    Assert.True(w.OpenId editor)
    let solved = w.Document.Items[0]
    Assert.Contains("只缺 5",solved.Text)
    for i in 0..24 do
        let expected = if i=8 then {puzzle.Cells[i] with Value="5"} else puzzle.Cells[i]
        Assert.Equal(expected,solved.Cells[i])
    let! live = readId c editor
    let cell = (json live).["items"].[0].["cells"].[8]
    Assert.Equal(2,cell["row"].GetValue<int>())
    Assert.Equal(4,cell["column"].GetValue<int>())
    Assert.Equal("5",cell["text"].GetValue<string>())
    click w "fit"
    let loc = Images.position w 360. 180.
    drag w loc loc
    click w "editCell"
    let dlg = child w
    Grids.setText dlg "value" "人"
    click dlg "acceptGrid"
    Assert.Equal("人",w.Document.Items[0].Cells[8].Value)
    let! wide = create (grid 2 3 [|puzzleOps 2 3 "末"|])
    good wide
    Assert.True(w.OpenId ((json wide).["readId"].GetValue<string>()))
    let last = w.Document.Items[0]
    Assert.Equal(6,last.Cells.Length)
    Assert.Equal("末",last.Cells[5].Value)
})

[<Fact>]
let T27_relative_layout_and_connectors () = scenario (fun w c -> task {
    let create items = call c "create_canvas" ["items",box items;"editable",box true]
    let below reference = {|below=reference;align="right";gap=16|}
    let field left width = box {|key="A";kind="rect";x=left;y=80;width=width;height=60|}
    let button reference = box {|key="B";kind="rect";width=80;height=38;place=below reference|}
    let link a b = box {|kind="arrow"; from= {|target=a;edge="bottom"|}; ``to``= {|target=b;edge="top"|} |}
    let before = w.Recent.Length
    for items in
        [ [|button "missing"|]
          [|field 0 180;button "B"|]
          [|field 0 180;box {|key="B";x=20;place=below "A"|}|]
          [|field 0 180;link "A" "missing"|] ] do
        let! bad = create items
        rejected bad
        Assert.Contains("第",body bad)
        Assert.Equal(before,w.Recent.Length)
    for x,width in [120,240;412,340] do
        let! result = create [|field x width;button "A";link "A" "B"|]
        good result
        let edit = (json result).["editId"].GetValue<string>()
        Assert.True(w.OpenId edit)
        let a,b,l = w.Document.Items[0],w.Document.Items[1],w.Document.Items[2]
        Assert.Equal(float x,a.X)
        Assert.Equal(a.X+a.W,b.X+b.W)
        Assert.Equal(a.Y+a.H+16.,b.Y)
        let points = Scene.vertices l
        Assert.Equal(Avalonia.Point(a.X+a.W/2.,a.Y+a.H),points[0])
        Assert.Equal(Avalonia.Point(b.X+b.W/2.,b.Y),points[1])
        let png = (result.Content[1] :?> ImageContentBlock).DecodedData.ToArray()
        Assert.Equal<byte array>(png,Rendering.png (Images.copyImage w))
        let! more = change c edit 1 [|box {|op="add";kind="diamond";place={|rightOf=a.Id;gap=24;align="center"|}|}|]
        good more
        Assert.Equal(a.X+a.W+24.,w.Document.Items[3].X)
})

[<Fact>]
let T33_lookup_authorized_components_and_recheck () = scenario (fun w c -> task {
    let t = Templates.builtins() |> List.find (fun e -> e.Key="button")
    let privateEntry = w.Shelf.SaveSelection("甲库","导航","未公开按钮",[|t.Shape|])
    let entry = w.Shelf.SaveSelection("甲库","导航","可用按钮",[|t.Shape|])
    let search query category = call c "find_components" ["query",query;"category",category]
    let! builtin = search "按钮" "UI 线框"
    good builtin
    Assert.Contains("button",body builtin)
    let! none = search "" "导航"
    good none
    Assert.Empty((json none).["components"].AsArray())
    let toggle () =
        click w "libraries"
        let d = child w
        click d ("shared_"+entry.Key)
        d.Close()
    toggle()
    let! visible = search "按钮" "导航"
    good visible
    let exposed = Assert.Single((json visible).["components"].AsArray())
    Assert.DoesNotContain(privateEntry.Key,body visible)
    Assert.DoesNotContain("甲库",body visible)
    Assert.Equal(entry.Key,exposed["componentId"].GetValue<string>())
    let symbol key x text = box {|kind="component";componentId=key;x=x;y=160;text=text|}
    let create key = call c "create_canvas" ["items",[|symbol key 90 "确定";symbol key 335 "返回"|];"editable",true]
    let! denied = create privateEntry.Key
    rejected denied
    let! pair = create entry.Key
    good pair
    let edit = (json pair).["editId"].GetValue<string>()
    Assert.True(w.OpenId edit)
    let a,b = w.Document.Items[0],w.Document.Items[1]
    Assert.Equal("确定",(Library.labelOf a).Text)
    Assert.Equal("返回",(Library.labelOf b).Text)
    Assert.NotEqual<string>(a.Id,b.Id)
    let add () = change c edit w.Document.Version [|box {|op="add";kind="component";componentId=entry.Key;x=660;y=245|}|]
    let! added = add()
    good added
    toggle()
    let! hidden = search "" "导航"
    Assert.Empty((json hidden).["components"].AsArray())
    let! stale = create entry.Key
    rejected stale
    let! refused = add()
    rejected refused
    let p = Images.position w (a.X+32.) (a.Y+20.)
    drag w p (p+Avalonia.Vector(50.,30.))
    Library.editLabel w "单独修改"
    Assert.Equal("单独修改",(Library.labelOf w.Document.Items[0]).Text)
    Assert.Equal(b,w.Document.Items[1])
    Assert.Equal(3,w.Document.Items.Length)
})

open Avalonia.Input.Platform

[<Fact>]
let T37_loopback_only_reopen_conflict_revoke_preserve_images () = task {
    let root = newStore()
    let mutable original,edit,first,later,clone,cloneView = "","","","","",""
    let mutable oldAsset,newAsset = "",""
    let mutable endpoint = Unchecked.defaultof<Uri>
    let picture c id = task {
        let! result = call c "read_canvas" ["canvas_id",id;"output","image"]
        good result
        return (result.Content[1] :?> ImageContentBlock).DecodedData.ToArray()
    }
    let assertStopped () =
        let listeners = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
        Assert.False(listeners |> Array.exists (fun a -> a.Port=endpoint.Port && a.Address=IPAddress.Loopback))
    do! scenarioAt root (fun w c -> task {
        endpoint <- w.Server.Endpoint
        Assert.Equal("127.0.0.1",endpoint.Host)
        let tray = TraySession w
        use a = Images.synthetic 1280 720 "#C9EDFB"
        use b = Images.synthetic 1280 720 "#FCE3BD"
        Images.paste w a
        original <- w.Document.Id
        oldAsset <- w.Document.Items[0].Asset
        first <- w.Share()
        edit <- w.ShareEditable()
        let! reply = call c "copy_canvas" ["canvas_id",first;"image",false]
        good reply
        clone <- (json reply).["editId"].GetValue<string>()
        cloneView <- (json reply).["readId"].GetValue<string>()
        click w "toggleLock"
        do! w.Clipboard.SetBitmapAsync b
        click w "replaceImage"
        click w "toggleLock"
        later <- w.Share()
        newAsset <- w.Document.Items[0].Asset
        Assert.NotEqual<string>(oldAsset,newAsset)
        tray.Minimize()
        let! live = readId c edit
        good live
        tray.Restore()
        Assert.Equal(endpoint,w.Server.Endpoint)
    })
    assertStopped()
    do! scenarioAt root (fun w c -> task {
        endpoint <- w.Server.Endpoint
        let! frozen = picture c first
        let! duplicate = picture c cloneView
        let! current = picture c edit
        Assert.Equal<byte array>(frozen,duplicate)
        Assert.False((frozen=current))
        evidence "37-frozen.png" frozen
        evidence "37-current.png" current
        let! independent = change c clone 1 [|addRect 400|]
        good independent
        let! modified = picture c clone
        evidence "37-copy.png" modified
        Assert.False((frozen=modified))
        for token,asset,n in [clone,oldAsset,2;first,oldAsset,1;later,newAsset,1;edit,newAsset,1] do
            Assert.True(w.OpenId token)
            Assert.Equal<string>(asset,w.Document.Items[0].Asset)
            Assert.Equal(n,w.Document.Items.Length)
        Assert.Equal(original,w.Document.Id)
        pump()
        screenshot w "37-reopened.png"
        let stale = w.Document.Version
        drag w (find "tile_rect" w |> center w) (Images.position w 406. 314.)
        let version = w.Document.Version
        Assert.Equal(stale+1,version)
        let afterGesture = w.Document
        let! refused = change c edit stale [|addRect 702;addRect 744|]
        rejected refused
        Assert.Contains(string version,body refused)
        Assert.Equal(afterGesture,w.Document)
        w.Revoke edit
        let! denied = change c edit version [|addRect 702|]
        rejected denied
        Assert.Equal(afterGesture,w.Document)
        w.Revoke first
        let! deniedView = readId c first
        rejected deniedView
        let! active = readId c later
        good active
        evidence "37-versions.txt" (Text.Encoding.UTF8.GetBytes($"stale={stale} current={version} rejected=true unchanged=true"))
    })
    assertStopped()
    do! scenarioAt root (fun w c -> task {
        endpoint <- w.Server.Endpoint
        w.OpenDocument original
        pump()
        let! denied = change c edit w.Document.Version [|addRect 255|]
        rejected denied
        let! invalid = readId c first
        rejected invalid
        let! active = readId c later
        good active
        w.Revoke later
        let! closed = readId c later
        rejected closed
        for token in [cloneView;clone] do
            let! own = readId c token
            good own
        do! w.Server.Stop()
        assertStopped()
        let n = w.Document.Items.Length
        drag w (find "tile_circle" w |> center w) (Images.position w 875. 340.)
        Assert.Equal(n+1,w.Document.Items.Length)
        let logs = IO.Directory.GetFiles(root,"*.log",IO.SearchOption.AllDirectories)
        Assert.Empty logs
    })
    assertStopped()
}

[<Fact>]
let T38_tray_restart_and_copy_codex_config () =
    DesktopSession.Instance.Dispatch<int>(Func<Task<int>>(fun () -> task {
        let root = newStore()
        let port =
            use l = new System.Net.Sockets.TcpListener(IPAddress.Loopback,0)
            l.Start()
            (l.LocalEndpoint :?> IPEndPoint).Port
        do
            use data = new Store(root)
            data.SetSetting("port",string port)
            data.SetSetting("enabled","1")
        let w = show root
        let tray = TraySession w
        let start = Diagnostics.Stopwatch.StartNew()
        while not w.Server.Running && start.ElapsedMilliseconds<3000L do do! Task.Delay 20
        Assert.True(w.Server.Running)
        use! agent = client w.Server
        w.ZoomAt(1.7,Avalonia.Point(430.,205.))
        let before = w.OnScreen(Avalonia.Point(44.,40.))
        tray.Minimize()
        tray.Restore()
        pump()
        Assert.Equal(before,w.OnScreen(Avalonia.Point(44.,40.)))
        let! items = agent.ListToolsAsync()
        Assert.Equal(5,items.Count)
        click w "mcp"
        let settings = child w
        screenshot settings "38-connection.png"
        click settings "codexConfig"
        let! config = settings.Clipboard.TryGetTextAsync()
        Assert.Contains("[mcp_servers.agentcanvas]",config)
        Assert.Contains(w.Server.Endpoint.AbsoluteUri,config)
        // Never include the copied authorization header in a failure message.
        Assert.True(config.Contains("Bearer "+w.Server.PairingKey))
        settings.Close()
        pump()
        let startPoint = at w 350. 250.
        drag w (find "tile_rect" w |> center w) startPoint
        let grant = w.ShareEditable()
        w.MouseDown(startPoint,Avalonia.Input.MouseButton.Left)
        let waiting = change agent grant w.Document.Version [|addRect 750|]
        do! Task.Delay 100
        Assert.False(waiting.IsCompleted)
        let exit = Diagnostics.Stopwatch.StartNew()
        tray.Exit()
        pump()
        Assert.False(w.Server.Running)
        Assert.True(exit.Elapsed < TimeSpan.FromSeconds 5.)
        let! _ = Task.WhenAny(waiting :> Task,Task.Delay 2500)
        Assert.True(waiting.IsCompleted)
        if waiting.IsCompletedSuccessfully then rejected waiting.Result
        use stored = new Store(root)
        Assert.Single((stored.Load w.Document.Id).Items) |> ignore
        return 0
    }),Threading.CancellationToken.None) :> Task

[<Fact>]
let T05_fifth_request_is_declined_and_slot_is_released () = scenario (fun w c -> task {
    let p = at w 322. 233.
    drag w (find "tile_rect" w |> center w) p
    let editor = w.ShareEditable()
    let read = w.Share()
    let v = w.Document.Version
    w.MouseDown(p,Avalonia.Input.MouseButton.Left)
    w.MouseMove(at w 340. 235.)
    let writes = [|for i in 1..4 -> change c editor v [|addRect (i*145)|]|]
    try
        do! Task.Delay 400
        Assert.All(writes,fun job -> Assert.False(job.IsCompleted))
        let! busy = (readId c read).WaitAsync(TimeSpan.FromSeconds 4.)
        rejected busy
        Assert.Contains("4",body busy)
    finally
        w.MouseUp(at w 340. 235.,Avalonia.Input.MouseButton.Left)
    let! stale = Task.WhenAll writes
    for result in stale do rejected result
    let! back = readId c read
    good back
    Assert.Single w.Document.Items |> ignore
    let! tooLarge = call c "create_canvas" ["items",box [|{|kind="rect";width=6400;height=5000|}|]]
    rejected tooLarge
    Assert.Contains("3200",body tooLarge)
    let! ok = readId c editor
    good ok
})

[<Fact>]
let T22_pen_cannot_mix_two_origins () = scenario (fun w c -> task {
    let token = w.ShareEditable()
    let snapshot = w.Document
    for x in [42;2000000] do
        let! failed = change c token snapshot.Version [|addRect 5;box {|op="add";kind="pen";x=x;points=[|[|60;25|];[|80;85|]|]|}|]
        rejected failed
        Assert.Equal(snapshot,w.Document)
})

[<Fact>]
let T10_named_stroke_roundtrips_after_fill () = scenario (fun w c -> task {
    let! created = call c "create_canvas" ["items",box [|{|kind="rect";stroke="Orange"|}|];"editable",box true]
    good created
    Assert.True(w.OpenId ((json created).["editId"].GetValue<string>()))
    pump()
    let point = Images.position w 50. 45.
    drag w point point
    click w "fill"
    let color = Avalonia.Media.Color.Parse w.Document.Items[0].Fill
    Assert.Equal(56uy,color.A)
    Assert.Equal(255uy,color.R)
    Assert.Equal(165uy,color.G)
    Assert.Equal(0uy,color.B)
    let! stillReadable = call c "read_canvas" ["canvas_id",w.Share()]
    good stillReadable
})

[<Fact>]
let T33_update_one_component_after_instantiation () = scenario (fun w c -> task {
    let button x = {|kind="component";componentId="button";x=x;y=120;text="提交"|}
    let! created = call c "create_canvas" ["items",[|button 10;button 300|];"editable",true]
    good created
    let token = (json created).["editId"].GetValue<string>()
    Assert.True(w.OpenId token)
    let before,other = w.Document.Items[0],w.Document.Items[1]
    let! updated = change c token 1 [|box {|op="update";id=before.Id;x=60;width=180;text="重新提交"|}|]
    good updated
    let edited = w.Document.Items[0]
    Assert.Equal("重新提交",(Library.labelOf edited).Text)
    Assert.Equal(60.,edited.X,4)
    Assert.Equal(before.Y,edited.Y,4)
    Assert.Equal(180.,edited.W,4)
    Assert.Equal(before.H*180./before.W,edited.H,4)
    Assert.Equal(before.Id,edited.Id)
    Assert.Equal(before.Layer,edited.Layer)
    Assert.Equal(other,w.Document.Items[1])
})

[<Fact>]
let T05_limit_expanded_content_and_require_numeric_axes () = scenario (fun w c -> task {
    let before = w.Recent.Length
    let grid = {|kind="grid";rows=40;columns=40;cellSize=16|}
    let! result = call c "create_canvas" ["items",Array.create 21 grid;"image",false]
    rejected result
    Assert.Contains("单元格",body result)
    let! invalid = call c "create_canvas" ["items",[|{|kind="rect";x="1,000"|}|]]
    rejected invalid
    Assert.Equal(before,w.Recent.Length)
    let! next = call c "create_canvas" ["items",[|grid|];"image",false]
    good next
    Assert.Equal(before+1,w.Recent.Length)
})

[<Fact>]
let T38_readme_examples_open_question_and_answer () = scenario (fun w c -> task {
    let readme = IO.File.ReadAllText(IO.Path.Combine(__SOURCE_DIRECTORY__, "..", "..", "README.md"))
    let examples = Text.RegularExpressions.Regex.Matches(readme, @"(?s)```json\s*(.*?)```")
    let invoke name (parameters:string) =
        let args = JsonNode.Parse(parameters).AsObject() |> Seq.map (fun kv -> kv.Key,box kv.Value) |> List.ofSeq
        call c name args
    let! first = invoke "create_canvas" examples[0].Groups[1].Value
    good first
    let info = json first
    let change =
        examples[1].Groups[1].Value
            .Replace("<editId>",info["editId"].GetValue<string>())
            .Replace("<网格对象 ID>",info["items"].[0].["id"].GetValue<string>())
    let! second = invoke "apply_changes" change
    good second
    for response,expected in [first,"?";second,"5"] do
        Assert.IsType<ImageContentBlock>(response.Content[1]) |> ignore
        Assert.True(w.OpenId((json response).["readId"].GetValue<string>()))
        Assert.True(w.IsReadOnly)
        Assert.Equal(expected,w.Document.Items[0].Cells[8].Value)
})
