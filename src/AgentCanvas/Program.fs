namespace AgentCanvas

open Avalonia
open Avalonia.Controls.ApplicationLifetimes
open Avalonia.Themes.Fluent
open Avalonia.Styling
open System
open System.IO
open System.Threading
open System.Security.Cryptography

type App(root:string, signal:EventWaitHandle option) =
    inherit Application()
    new() = App(Storage.defaultRoot(),None)
    override this.Initialize() =
        this.RequestedThemeVariant <- ThemeVariant.Light
        let theme = FluentTheme()
        theme.Palettes[ThemeVariant.Light] <- ColorPaletteResources(Accent=Media.Color.Parse Widgets.violet)
        this.Styles.Add theme
    override this.OnFrameworkInitializationCompleted() =
        match this.ApplicationLifetime with
        | :? IClassicDesktopStyleApplicationLifetime as desktop ->
            let window = MainWindow(root)
            let tray = TraySession(window)
            signal |> Option.iter (fun handle ->
                let restore = WaitOrTimerCallback(fun _ _ ->
                    Avalonia.Threading.Dispatcher.UIThread.Post(fun () -> tray.Restore()))
                let listener = ThreadPool.RegisterWaitForSingleObject(handle,restore,null,Timeout.Infinite,false)
                window.Closed.Add(fun _ -> listener.Unregister(null) |> ignore))
            desktop.ShutdownMode <- Controls.ShutdownMode.OnMainWindowClose
            desktop.MainWindow <- window
        | _ -> ()
        base.OnFrameworkInitializationCompleted()

module Program =
    let private start root signal args =
        AppBuilder.Configure<App>(fun () -> App(root,signal)).UsePlatformDetect().StartWithClassicDesktopLifetime(args)

    [<EntryPoint; System.STAThread>]
    let main args =
        let root =
            match args with
            | [|"--data-dir";folder|] -> Path.GetFullPath folder
            | _ -> Storage.defaultRoot()
        if not (OperatingSystem.IsWindows()) then start root None args
        else
            let folder = Path.TrimEndingDirectorySeparator(root).ToUpperInvariant()
            let key = Text.Encoding.UTF8.GetBytes folder |> SHA256.HashData |> Convert.ToHexString
            let mutable primary = false
            use signal = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\AgentCanvas-"+key,&primary)
            if primary then start root (Some signal) args
            else
                signal.Set() |> ignore
                0
