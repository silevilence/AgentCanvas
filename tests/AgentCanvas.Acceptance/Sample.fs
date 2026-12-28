module AgentCanvas.Acceptance.Sample

open System
open System.IO
open System.Net
open System.Net.Sockets
open System.Threading
open System.Threading.Tasks
open Avalonia.Media.Imaging
open AgentCanvas
open AgentCanvas.Tests
open AgentCanvas.Tests.Desktop

type Data =
    { Root:string; Port:int; Pair:string
      A:Document; B:Document; Original:Document; Annotated:Document
      Old:string; Latest:string; Write:string; Copy:string
      First:string; Second:string; Revoked:string }

let evidencePath name =
    let dir = Environment.GetEnvironmentVariable "AGENTCANVAS_EVIDENCE"
    if String.IsNullOrWhiteSpace dir then failwith "Set AGENTCANVAS_EVIDENCE to the test output folder"
    Path.Combine(dir,name)

let prepare root =
    let build () =
        let w = show root
        let rectangle name x =
            w.NewDocument name
            pump()
            click w "tool_rect"
            drag w (at w x 188.) (at w (x+155.) 270.)
            let doc = w.Document
            if doc.Items.Length<>1 || doc.Items[0].X<>x then failwith "Unable to prepare sketch"
            doc,w.Share()
        try
            w.Rename "底图切换"
            use a = Images.synthetic 1280 720 "#C9EDFB"
            use b = Images.synthetic 1280 720 "#FCE3BD"
            Images.paste w a
            let edit,old = w.ShareEditable(),w.Share()
            if not (w.OpenId old) then failwith "Can't open old snapshot"
            pump()
            click w "copyDocument"
            w.Rename "独立副本"
            let clone = w.ShareEditable()
            if not (w.OpenId edit) then failwith "Can't open original"
            pump()
            Images.paste w b
            click (child w) "pasteBackground"
            let original = w.Document
            let latest,revoked = w.Share(),w.ShareEditable()
            w.Revoke revoked
            let first,t1 = rectangle "草图甲" 145.
            let second,t2 = rectangle "草图乙" 463.
            w.NewDocument "批注演示"
            pump()
            use image = new Bitmap(evidencePath "19-annotated.png")
            if image.PixelSize.Width<>3840 || image.PixelSize.Height<>2160 then failwith "Need Release T19 fixture"
            Images.paste w image
            let annotated = w.Document
            let copied = Images.copyImage w
            Images.markers image copied
            w.NewDocument "文字输入"
            use probe = new TcpListener(IPAddress.Loopback,0)
            probe.Start()
            let port = (probe.LocalEndpoint :?> IPEndPoint).Port
            { Root=root;Port=port;Pair=w.Server.PairingKey;A=first;B=second;Original=original;Annotated=annotated
              Old=old;Latest=latest;Write=edit;Copy=clone;First=t1;Second=t2;Revoked=revoked }
        finally w.Close()
    let result =
        DesktopSession.Instance.Dispatch<Data>(Func<Task<Data>>(fun () -> Task.FromResult(build())),CancellationToken.None).GetAwaiter().GetResult()
    use store = new Store(root)
    store.SetSetting("port",string result.Port)
    store.SetSetting("enabled","1")
    result
