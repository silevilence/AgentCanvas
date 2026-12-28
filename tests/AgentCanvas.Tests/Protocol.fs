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
