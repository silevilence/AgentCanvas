module AgentCanvas.Acceptance.Native

open System
open System.Diagnostics
open System.IO
open System.Net
open System.Net.Sockets
open System.Net.NetworkInformation
open System.Collections.Generic
open System.Threading
open ModelContextProtocol.Client
open ModelContextProtocol.Protocol
open AgentCanvas
open AgentCanvas.Tests.Protocol
open AgentCanvas.Acceptance.Sample
open AgentCanvas.Acceptance.Interop
open AgentCanvas.Acceptance.Automation

let private start (exe:string) folder (proxy:TcpListener) =
    let options =
        ProcessStartInfo(exe,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                         WorkingDirectory=folder,RedirectStandardError=true,RedirectStandardOutput=true)
    options.ArgumentList.Add "--data-dir"
    options.ArgumentList.Add folder
    let guard = "http://127.0.0.1:"+string (proxy.LocalEndpoint :?> IPEndPoint).Port
    for key in ["HTTP_PROXY";"HTTPS_PROXY";"ALL_PROXY"] do options.Environment[key] <- guard
    options.Environment["NO_PROXY"] <- "127.0.0.1,localhost"
    let instance = Process.Start options
    instance,instance.StandardOutput.ReadToEndAsync(),instance.StandardError.ReadToEndAsync()

let private listening port =
    IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
    |> Array.filter (fun a -> a.Port=port)

let private connect (sample:Data) =
    let uri = Uri($"http://127.0.0.1:{sample.Port}/mcp")
    let options = HttpClientTransportOptions(Endpoint=uri,TransportMode=HttpTransportMode.StreamableHttp)
    options.AdditionalHeaders <- Dictionary<string,string>(dict ["Authorization","Bearer "+sample.Pair])
    McpClient.CreateAsync(new HttpClientTransport(options)).GetAwaiter().GetResult()

let private assertTools (client:McpClient) =
    let tools = client.ListToolsAsync().AsTask().GetAwaiter().GetResult()
    check "missing tools" (tools.Count=5)

let private read client id mode =
    (call client "read_canvas" ["canvas_id",id;"output",mode]).GetAwaiter().GetResult()

let private checkSketch client (doc:Document) id =
    let r = read client id "objects"
    check "sketch read failed" (not (r.IsError.GetValueOrDefault()))
    let item = (json r).["items"].[0]
    let expected = doc.Items[0]
    check "changed rectangle"
        (item["id"].GetValue<string>()=expected.Id && item["x"].GetValue<float>()=expected.X &&
         item["y"].GetValue<float>()=expected.Y && item["width"].GetValue<float>()=expected.W &&
         item["height"].GetValue<float>()=expected.H && (json r).["title"].GetValue<string>()=doc.Title)

let private picture client id =
    let r = read client id "image"
    check "picture read failed" (not (r.IsError.GetValueOrDefault()))
    (r.Content[1] :?> ImageContentBlock).DecodedData.ToArray()

let private inspectImages (sample:Data) client =
    let old = picture client sample.Old
    let original = picture client sample.Write
    let copy = picture client sample.Copy
    check "changed original or frozen picture" (old=copy && old<>original && picture client sample.Latest=original)
    let reference name = File.ReadAllBytes(evidencePath name)
    check "unexpected pixels" (reference "37-frozen.png"=old && reference "37-current.png"=original)
    check "revocation lost" ((read client sample.Revoked "objects").IsError.GetValueOrDefault())
    let changeCopy = (change client sample.Copy 2 [|addRect 400|]).GetAwaiter().GetResult()
    check "independent edit failed" (not (changeCopy.IsError.GetValueOrDefault()))
    check "copy mutated original" (picture client sample.Copy<>old && picture client sample.Write=original)
    printfn "Old snapshot = blue, original = orange, edit of blue copy isolated. Revoked ID refused."

let private exercise exe proxy sample round pid hwnd (client:McpClient) runInteractive =
    checkSketch client sample.A sample.First
    checkSketch client sample.B sample.Second
    if round=0 then runInteractive pid hwnd
    elif round=1 then
        post hwnd 0x0112 0xf020 0
        waitFor "minimize to tray" (fun () -> not (IsWindowVisible hwnd))
        assertTools client
        let second,_,_ = start exe sample.Root proxy
        use other = second
        check "duplicate instance" (other.WaitForExit 6000 && other.ExitCode=0)
        waitFor "restore from second launch" (fun () -> IsWindowVisible hwnd)
        check "more than one main window" (windows pid |> Array.filter (fun h -> windowTitle h="AgentCanvas" && IsWindowVisible h) = [|hwnd|])
        assertTools client
        printfn "Minimize, client continuity, second launch and single-window restore passed."
    else
        for title in [sample.A.Title;sample.B.Title] do
            openDrawing pid hwnd title
            printfn "Reopened %s via the recent list, ID and geometry matched." title
        inspectImages sample client
        runInteractive pid hwnd

let private runRound exe proxy (sample:Data) round callback =
    let app,stdout,stderr = start exe sample.Root proxy
    use instance = app
    let pid = instance.Id
    printfn "Round %d. AgentCanvas PID %d." round pid
    try
        let hwnd = waitWindow pid "AgentCanvas"
        waitFor "localhost" (fun () -> (listening sample.Port).Length>0)
        check "unexpected listener" (listening sample.Port |> Array.forall (fun p -> p.Address=IPAddress.Loopback))
        let tray = findTray pid
        printfn "Windows tray entry registered, only 127.0.0.1:%d listening." sample.Port
        let client = connect sample
        try
            assertTools client
            exercise exe proxy sample round pid hwnd client callback
            dismissApp pid hwnd
            check "process did not exit" (instance.WaitForExit 7000)
            check "nonzero exit" (instance.ExitCode=0)
            waitFor "listener released" (fun () -> (listening sample.Port).Length=0)
            waitFor "tray icon removed" (fun () -> fst (trayInfo tray 1)<0)
            let disconnected =
                try
                    client.ListToolsAsync().AsTask().GetAwaiter().GetResult() |> ignore
                    false
                with _ -> true
            check "client still connected" disconnected
            printfn "Exit code 0, tray entry removed, port released, subsequent call failed."
        finally client.DisposeAsync().AsTask().GetAwaiter().GetResult()
        check "unexpected process output" (String.IsNullOrWhiteSpace stdout.Result && String.IsNullOrWhiteSpace stderr.Result)
        check "HTTP traffic outside loopback detected" (not(proxy.Pending()))
    finally
        if not instance.HasExited then
            try
                match byTitle pid "AgentCanvas" with
                | Some hwnd -> dismissApp pid hwnd
                | _ -> ()
            with _ -> ()
            if not (instance.WaitForExit 3000) then
                // Only the failed child created with the isolated test profile.
                instance.Kill()
                instance.WaitForExit()
            printfn "Cleanup completed for the failed test instance."

let runDesktop exe root callback =
    SetProcessDpiAwarenessContext(-4n) |> ignore
    let sample = Sample.prepare root
    use proxy = new TcpListener(IPAddress.Loopback,0)
    proxy.Start()
    runRound exe proxy sample 0 callback
    0

let run exe root callback =
    SetProcessDpiAwarenessContext(-4n) |> ignore
    let sample = Sample.prepare root
    use proxy = new TcpListener(IPAddress.Loopback,0)
    proxy.Start()
    for round in [1;2] do runRound exe proxy sample round callback
    use store = new Store(root)
    check "sketch A not persisted" (store.Load sample.A.Id=sample.A)
    check "sketch B not persisted" (store.Load sample.B.Id=sample.B)
    check "annotated image changed" (store.Load sample.Annotated.Id=sample.Annotated)
    check "unexpected log" (Directory.GetFiles(root,"*.log").Length=0)
    printfn "Persistence and silent process output passed, no outbound HTTP through isolated process proxy."
    0
