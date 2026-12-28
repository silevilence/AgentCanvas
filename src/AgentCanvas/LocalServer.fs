namespace AgentCanvas

open System
open System.Security.Cryptography
open System.Text
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Http
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Logging
open ModelContextProtocol.Protocol
open Avalonia.Controls
open Avalonia.Input.Platform

/// Pairing authenticates a local MCP client, distinct from access to any canvas.
type LocalServer(store:Store,?editor:EditorHooks,?shelf:Shelf) =
    let pairingKey =
        match store.GetSetting("pairing","") with
        | "" ->
            let key = Secrets.token()
            store.SetSetting("pairing",key)
            key
        | key -> key
    let expected = Encoding.UTF8.GetBytes("Bearer " + pairingKey)
    let mutable app : (WebApplication * Threading.CancellationTokenSource) option = None
    let changed = Event<unit>()
    let mutable endpoint = Uri("http://127.0.0.1:" + store.GetSetting("port","37861") + "/mcp")

    let authorize (context:HttpContext) (next:RequestDelegate) =
        let request = context.Request
        let host = request.Host
        let origin = request.Headers.Origin.ToString()
        let local =
            (host.Host="127.0.0.1" || host.Host="localhost") &&
            host.Port=Nullable context.Connection.LocalPort
        let deny status =
            context.Response.StatusCode <- status
            Task.CompletedTask
        if not local || (origin<>"" && origin<>("http://" + host.Value)) then deny 403
        elif not (CryptographicOperations.FixedTimeEquals(expected,Encoding.UTF8.GetBytes(request.Headers.Authorization.ToString()))) then deny 401
        else next.Invoke context

    member _.PairingKey = pairingKey
    member _.Endpoint = endpoint
    member _.Running = app.IsSome
    member _.Changed = changed.Publish
    member _.Start(port:int) = task {
        if app.IsSome then invalidOp "服务已启动"
        let builder = WebApplication.CreateSlimBuilder(WebApplicationOptions(ContentRootPath=AppContext.BaseDirectory,Args=[||]))
        // A desktop application has no ambient web-server endpoints. Ignore
        // ASP.NET host configuration inherited from the launching directory.
        builder.Configuration.Sources.Clear()
        builder.Configuration.AddInMemoryCollection() |> ignore
        builder.Logging.ClearProviders() |> ignore
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}").PreferHostingUrls(true) |> ignore
        builder.WebHost.ConfigureKestrel(fun k ->
            k.Limits.MaxRequestBodySize <- Nullable 4194304L) |> ignore
        let stop = new Threading.CancellationTokenSource()
        builder.Services.AddMcpServer()
            .WithHttpTransport(fun o -> o.Stateless <- true)
            .WithTools<CanvasTools>(CanvasTools(store,Option.defaultWith (fun () -> Shelf store) shelf,defaultArg editor EditorHooks.NoWindow,stop.Token))
            |> ignore
        let web = builder.Build()
        web.Use(Func<HttpContext,RequestDelegate,Task>(authorize)) |> ignore
        web.MapMcp("/mcp") |> ignore
        try
            do! web.StartAsync()
            endpoint <- Uri((Seq.head web.Urls) + "/mcp")
            app <- Some(web,stop)
        with ex ->
            stop.Dispose()
            do! web.DisposeAsync().AsTask()
            return raise ex
        changed.Trigger()
    }

    member _.Stop() : Task =
        match app with
        | None -> Task.CompletedTask
        | Some(web,stop) ->
            app <- None
            changed.Trigger()
            // Closing the last native window waits for port release. Hosting
            // callbacks must not need the dispatcher's synchronization context.
            Task.Run(Func<Task>(fun () -> task {
                use _lifetime = stop
                stop.Cancel()
                do! web.StopAsync()
                do! web.DisposeAsync().AsTask()
            }))

module Connection =
    let settings (owner:Window) (store:Store) (server:LocalServer) changed =
        let dialog = Dialogs.window "本机 MCP"
        dialog.Width <- 486.
        let status = Dialogs.text ""
        let port = TextBox(Name="port",Text=string server.Endpoint.Port, MaxLength=5)
        let config isCodex () =
            let url = server.Endpoint.AbsoluteUri
            let auth = "Bearer "+server.PairingKey
            let data =
                if isCodex then
                    "[mcp_servers.agentcanvas]\nurl = \""+url+"\"\nhttp_headers = { Authorization = \""+auth+"\" }\n"
                else Storage.encode {| url=url; headers=Map ["Authorization",auth] |}
            task {
                try
                    do! dialog.Clipboard.SetTextAsync data
                    do! dialog.Clipboard.FlushAsync()
                    status.Text <-
                        if isCodex then "已复制。请粘贴到 Codex 的 config.toml，勿发到对话。"
                        else "已复制。请粘贴到客户端设置，勿发到对话。"
                with _ -> status.Text <- "剪贴板不可用，请重试。"
            } |> ignore
        let copy = Dialogs.button "复制 JSON" (config false)
        copy.Name <- "jsonConfig"
        let codex = Dialogs.button "复制 Codex 配置" (config true)
        codex.Name <- "codexConfig"
        codex.Classes.Add "accent"
        let toggle = Button(Name="toggleServer",Padding=Avalonia.Thickness(14.,9.),CornerRadius=Avalonia.CornerRadius(7.))
        let update () =
            status.Text <- if server.Running then "已开启 · " + server.Endpoint.AbsoluteUri else "服务已关闭"
            port.IsEnabled <- not server.Running
            copy.IsEnabled <- server.Running
            codex.IsEnabled <- server.Running
            toggle.Content <- if server.Running then "停止服务" else "开启服务"
            toggle.IsEnabled <- true
            changed()
        toggle.Click.Add(fun _ ->
            task {
                match Int32.TryParse(port.Text) with
                | true,n when n>=1024 && n<=65535 ->
                    toggle.IsEnabled <- false
                    try
                        if server.Running then
                            do! server.Stop()
                            store.SetSetting("enabled","0")
                        else
                            do! server.Start n
                            store.SetSetting("port",string n)
                            store.SetSetting("enabled","1")
                        update()
                    with _ ->
                        update()
                        status.Text <- "无法启停服务，请检查端口占用与本机存储后重试。"
                | _ -> status.Text <- "端口应在 1024 到 65535 之间。"
            } |> ignore)
        update()
        Dialogs.show owner dialog [
            status; Dialogs.text "监听端口  ·  仅本机 127.0.0.1"; port
            Dialogs.row [toggle;copy;codex]
            Dialogs.text "最小化到托盘后服务继续运行。退出应用后停止监听。"
            Dialogs.text "连接配置包含配对密钥，请勿粘贴到对话。使用远程模型时，分享的图像和文字可能发送给该模型。"
        ]
