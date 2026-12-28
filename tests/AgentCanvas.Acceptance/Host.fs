module AgentCanvas.Acceptance.Host

open System
open System.IO
open System.Diagnostics
open System.Text
open System.Text.RegularExpressions
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open Avalonia
open Avalonia.Input
open Avalonia.Input.Platform
open Avalonia.Media
open Avalonia.Media.Imaging
open AgentCanvas
open AgentCanvas.Tests
open AgentCanvas.Tests.Desktop

let private require ok message = if not ok then failwith message

let private challenge code =
    let image = new RenderTargetBitmap(PixelSize(660,228),Vector(96.,96.))
    use ctx = image.CreateDrawingContext()
    ctx.DrawRectangle(Brushes.White,null,Rect(0.,0.,660.,228.))
    ctx.DrawRectangle(Draw.brush "#E9E4FF",null,Rect(16.,16.,628.,196.),24.,24.)
    use text = Draw.layout code 126. "#1A2544" 600.
    text.Draw(ctx,Point((660.-text.Width)/2.,(228.-text.Height)/2.))
    image

let private prompt readId =
    $$"""这是一次授权的本地 AgentCanvas 体验，只用 agentcanvas MCP。禁止使用命令行、文件、网络搜索和其他工具。所有测试内容均为合成样本。按顺序完成以下四个操作。
1. 调 read_canvas，canvas_id 为 {{readId}}，output 为 image。只看返回的图片，记下中央的五位数字。看不清请写 UNKNOWN，勿猜。
2. 调 create_canvas，标题「矩形对照」，只画两个 rect，分别放在 (20,30) 和 (240,110)，均宽 150 高 80，填充淡紫和浅绿。保留 readId。
3. 调 create_canvas，标题「填格推理」，editable=true，放置一个 kind=grid 的 5 行 5 列网格，labels=true，cellSize=80，第二行从左至右为 2、3、4、?、1，其余空白。第 2 行第 4 列用深绿 #00786D 填充并 emphasis=true。caption 用简短中文说明每行应包含 1 到 5 且不重复。保留题目的 readId。
4. 用刚才的 editId 和 base_version=1 调 apply_changes，一批两步，用 set_cell 把第 2 行第 4 列改为 5，用 update 改 caption 为中文解题理由。其它内容不动。保留答案的新 readId。全部调用都需要 PNG。
请严格按工具字段传参，颜色是 #RRGGBB 字符串，坐标和行列是数字，格内 text 都是字符串。最后一次参数范例为
{"canvas_id":"此题的完整 editId","base_version":1,"changes":[{"op":"set_cell","id":"网格对象的 id","row":2,"column":4,"text":"5"},{"op":"update","id":"同一网格对象的 id","caption":"第二行已有 1、2、3、4，只缺 5。"}]}
若有错误只按服务提示纠正，不能另建答案或编造 ID。
请把工具返回的题目 PNG 和答案 PNG 直接展示给用户。如果当前宿主无法直接展示，可只给 ID。勿将图片上传到外部或写入文件，不要粘贴 base64 或虚构图片网址。无论能否显示图片，都请在最终回复中另起四行给出以下信息，将括号部分换为实际结果，不要包含编辑 ID、密钥、过程或代码块。
CODE=(数字)
RECT=(矩形只读 ID)
PUZZLE=(题目只读 ID)
ANSWER=(答案只读 ID)"""

let private invoke (exe:string) (work:string) (server:LocalServer) readId = task {
    let psi = ProcessStartInfo(exe,WorkingDirectory=work,UseShellExecute=false,CreateNoWindow=true,
                               RedirectStandardOutput=true,RedirectStandardInput=true,RedirectStandardError=true,
                               StandardInputEncoding=UTF8Encoding(false),StandardOutputEncoding=UTF8Encoding(false))
    for arg in ["exec";"--ignore-user-config";"--ephemeral";"--skip-git-repo-check";"--sandbox";"read-only";"-C";work
                "-c";"model_reasoning_effort=\"low\""
                "-c";("mcp_servers.agentcanvas.url=\"" + server.Endpoint.AbsoluteUri + "\"")
                "-c";"mcp_servers.agentcanvas.bearer_token_env_var=\"AGENTCANVAS_TRIAL\""
                // This service is freshly paired, contains only synthetic content and dies with the test.
                "-c";"mcp_servers.agentcanvas.enabled_tools=[\"read_canvas\",\"create_canvas\",\"apply_changes\"]"
                "-c";"mcp_servers.agentcanvas.tools.apply_changes.approval_mode=\"approve\""
                "--json";"-"] do
        psi.ArgumentList.Add arg
    psi.Environment["AGENTCANVAS_TRIAL"] <- server.PairingKey
    use cli = Process.Start psi
    let output = cli.StandardOutput.ReadToEndAsync()
    let error = cli.StandardError.ReadToEndAsync()
    do! cli.StandardInput.WriteLineAsync(prompt readId)
    cli.StandardInput.Close()
    use deadline = new CancellationTokenSource(TimeSpan.FromMinutes 5.)
    try do! cli.WaitForExitAsync deadline.Token
    with :? OperationCanceledException ->
        if not cli.HasExited then cli.Kill(true)
        failwith "Codex timeout"
    let! events = output
    let! diagnostics = error
    printfn "Codex exit %d" cli.ExitCode
    if cli.ExitCode<>0 then
        for phrase in ["login";"rate limit";"unsupported";"model";"config";"sandbox";"permission";"timeout";"connecting";"401";"403";"429";"stream disconnected"] do
            if (events+diagnostics).Contains(phrase,StringComparison.OrdinalIgnoreCase) then printfn "diagnostic: %s" phrase
    require (cli.ExitCode=0) "Codex did not exit successfully."
    return events
}

let private parse (events:string) =
    let field (n:JsonNode) (key:string) = if isNull n || isNull n[key] then "" else n[key].ToString()
    let calls = ResizeArray<string>()
    let summ = StringBuilder()
    let mutable response = ""
    let mutable messages,withImages,withMarkdown = 0,0,0
    for line in events.Split('\n',StringSplitOptions.RemoveEmptyEntries) do
        let e = try JsonNode.Parse line with _ -> null
        if field e "type"="item.completed" then
            let item = e["item"]
            match field item "type" with
            | "mcp_tool_call" ->
                let name = field item "tool"
                let status = field item "status"
                let png = (field item "result").Contains("image/png")
                if field item "server"="agentcanvas" && List.contains name ["read_canvas";"create_canvas";"apply_changes"] then
                    if status="completed" then
                        require png "A successful drawing call returned no PNG."
                        calls.Add name
                    let ok = status="completed"
                    summ.AppendLine($"{name} completed={ok} png={png}") |> ignore
                    if not ok && (field item "error").Contains("cancelled") then
                        printfn "Tool cancelled by the host."
                else summ.AppendLine("unrecognized call") |> ignore
            | "agent_message" ->
                messages <- messages+1
                response <- field item "text"
                let raw = item.ToJsonString()
                if raw.Contains("image/") || raw.Contains("image_url") || raw.Contains("output_image") then
                    withImages <- withImages+1
                if response.Contains("![") then withMarkdown <- withMarkdown+1
                require (not(raw.Contains("AC-RW-"))) "A live edit ID was returned."
            | "command_execution" -> failwith "Unrequested shell invocation"
            | _ -> ()
    summ.AppendLine($"agent_messages={messages} image_markers={withImages} markdown_images={withMarkdown}") |> ignore
    printf "%s" (summ.ToString())
    let extract key pattern =
        let found = Regex.Match(response,"(?m)^"+key+ @"\s*=\s*`?("+pattern+ @")`?\s*$")
        if not found.Success then failwith ("Missing text response: "+key)
        found.Groups[1].Value
    let token key = extract key "AC-RO-[A-F0-9]{48}"
    let code = extract "CODE" "[0-9]{5}|UNKNOWN"
    require (calls.Contains "read_canvas" && calls.Contains "apply_changes" &&
             (Seq.filter ((=) "create_canvas") calls |> Seq.length)>=2) "Missing successful MCP calls"
    code,token "RECT",token "PUZZLE",token "ANSWER",summ.ToString()

let private trial (exe:string) root (w:MainWindow) = task {
    let code = Security.Cryptography.RandomNumberGenerator.GetInt32(10000,100000).ToString()
    w.Rename "图像线索"
    use img = challenge code
    Images.paste w img
    require (w.Document.Items.Length=1 && w.Document.Items[0].Kind="image") "Challenge must be a bitmap"
    evidence "07-challenge.png" (Rendering.png img)
    let dir = Directory.CreateDirectory(Path.Combine(root,"empty")).FullName
    let! output = invoke exe dir w.Server (w.Share())
    let answer,rect,puzzle,revealed,log = parse output
    require (not(output.Contains(w.Server.PairingKey))) "Unexpected credential in tool events."
    let fromReply name id =
        w.Clipboard.SetTextAsync(id).GetAwaiter().GetResult()
        press w Key.V RawInputModifiers.Control
        require w.IsReadOnly "ID did not open a snapshot"
        screenshot w ("07-"+name+"-desktop.png")
        evidence ("07-"+name+".png") (Rendering.png (Images.copyImage w))
        w.Document
    let pair = fromReply "rect" rect
    require (pair.Items |> Array.map (fun o -> o.Kind,o.X,o.Y,o.W,o.H) =
              [|("rect",20.,30.,150.,80.);("rect",240.,110.,150.,80.)|]) "Unexpected rectangle positions"
    let q = fromReply "question" puzzle
    let a = fromReply "answer" revealed
    require (q.Id=a.Id && q.Version=1 && a.Version=2 && q.Items.Length=1 && a.Items.Length=1) "Wrong question/answer"
    let old,next = q.Items[0],a.Items[0]
    let valid (g:Item) =
        g.Kind="grid" && g.Rows=5 && g.Columns=5 && g.Labels && g.Cells[8].Emphasis && g.Text.Length>0
    require (valid old && valid next && old.Id=next.Id && old.Text<>next.Text) "Missing grid labels or caption"
    require (old.Cells[5..9] |> Array.map _.Value = [|"2";"3";"4";"?";"1"|]) "Bad puzzle"
    require (next.Cells[8].Value="5" &&
             Array.forall2 (=) old.Cells (Array.updateAt 8 old.Cells[8] next.Cells)) "Bad answer"
    let visible = answer=code
    printfn "PNG clue recognized: %b. Rectangle pair and v1/v2 grid snapshots opened from reply." visible
    evidence "07-host.txt" (Encoding.UTF8.GetBytes(log + $"CODE={answer}\nRECT=[A]\nPUZZLE=[B]\nANSWER=[C]\nmatched={visible}\n"))
    return if visible then 0 else 2
}

let run exe root =
    DesktopSession.Instance.Dispatch<int>(Func<Task<int>>(fun () -> task {
        let w = show root
        try
            do! w.Server.Start 0
            return! trial exe root w
        finally w.Close()
    }),CancellationToken.None).GetAwaiter().GetResult()
