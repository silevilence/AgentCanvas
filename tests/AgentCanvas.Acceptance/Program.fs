module AgentCanvas.Acceptance.Program

open System
open System.IO

[<EntryPoint; STAThread>]
let main args =
    let root () =
        let isolated = Path.Combine(AppContext.BaseDirectory,"TestData",Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(isolated).FullName
    try
        match args with
        | [|"preview";exe;"--test-clipboard"|] ->
            Native.runDesktop (Path.GetFullPath exe) (root()) (fun pid hwnd -> Clipboard.verify pid hwnd ChatPreview.run)
        | [|"ime";exe;"--test-wubi"|] ->
            Native.runDesktop (Path.GetFullPath exe) (root()) Ime.verify
        | [|"native";exe|] -> Native.run (Path.GetFullPath exe) (root()) (fun _ _ -> ())
        | [|"prepare"|] ->
            let sample = Sample.prepare (root())
            printfn "Prepared %s and %s, %dx%d annotated bitmap." sample.A.Title sample.B.Title sample.Annotated.Items[0].SourceW sample.Annotated.Items[0].SourceH
            0
        | [|"host";exe;"--allow-synthetic-edit"|] -> Host.run (Path.GetFullPath exe) (root())
        | _ -> eprintfn "Pass host <codex.exe> --allow-synthetic-edit to run an isolated live test, or prepare to verify the local sample."; 1
    with e ->
        eprintfn "%s %s" (e.GetType().Name) (Text.RegularExpressions.Regex.Replace(e.Message,@"(AC-R[OW]-)?[A-Fa-f0-9]{48}","[redacted]"))
        let trace = Diagnostics.StackTrace(e,true)
        for frame in trace.GetFrames() |> Array.truncate 6 do
            if not (isNull (frame.GetMethod())) then
                eprintfn "%s:%d" (frame.GetMethod().Name) (frame.GetFileLineNumber())
        1
