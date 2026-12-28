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
