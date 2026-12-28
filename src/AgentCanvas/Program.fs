namespace AgentCanvas

open Avalonia
open Avalonia.Controls.ApplicationLifetimes
open Avalonia.Themes.Fluent
open Avalonia.Styling

type App() =
    inherit Application()
    override this.Initialize() =
        this.RequestedThemeVariant <- ThemeVariant.Light
        let theme = FluentTheme()
        theme.Palettes[ThemeVariant.Light] <- ColorPaletteResources(Accent=Media.Color.Parse Widgets.violet)
        this.Styles.Add theme
    override this.OnFrameworkInitializationCompleted() =
        match this.ApplicationLifetime with
        | :? IClassicDesktopStyleApplicationLifetime as desktop ->
            let window = MainWindow(Storage.defaultRoot())
            TraySession(window) |> ignore
            desktop.ShutdownMode <- Controls.ShutdownMode.OnMainWindowClose
            desktop.MainWindow <- window
        | _ -> ()
        base.OnFrameworkInitializationCompleted()

module Program =
    [<EntryPoint; System.STAThread>]
    let main args =
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args)
