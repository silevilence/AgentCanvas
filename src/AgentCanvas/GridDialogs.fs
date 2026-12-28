namespace AgentCanvas

open System
open Avalonia
open Avalonia.Controls
open Avalonia.Media

module GridDialogs =
    let private openForm owner title controls focus read finish =
        let dialog = Dialogs.window title
        let mutable updated = None
        let error = TextBlock(Name="error",Foreground=Brushes.Crimson,TextWrapping=TextWrapping.Wrap)
        let confirm () =
            try
                updated <- Some(read())
                dialog.Close()
            with CanvasError message -> error.Text <- message
        let ok = Dialogs.button "确定" confirm
        ok.Name <- "acceptGrid"
        ok.Classes.Add "accent"
        dialog.KeyDown.Add(fun e ->
            if e.Key=Input.Key.Escape then dialog.Close()
            elif e.Key=Input.Key.Enter && e.KeyModifiers.HasFlag Input.KeyModifiers.Control then confirm())
        dialog.Opened.Add(fun _ -> focus())
        dialog.Closed.Add(fun _ -> finish updated)
        Dialogs.show owner dialog [
            Dialogs.text title
            yield! controls
            error
            Dialogs.row [Dialogs.button "取消" dialog.Close;ok]
        ]

    let private select (input:TextBox) () =
        input.Focus() |> ignore
        input.SelectAll()

    let setup owner (grid:Item option) finish =
        let dim name n = TextBox(Name=name,Width=76.,Text=string n,MaxLength=4)
        let rows,cols = dim "rows" 5,dim "columns" 5
        let checkedByDefault = grid |> Option.forall (fun o -> o.Labels)
        let labels = CheckBox(Name="labels",Content="显示行列标号（从 1 开始）",IsChecked=Nullable checkedByDefault)
        let caption = TextBox(Name="caption",Text=(grid |> Option.map (fun o -> o.Text) |> Option.defaultValue ""),
                              TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,MinHeight=98.,MaxHeight=178.)
        let read () =
            let text = if isNull caption.Text then "" else caption.Text
            let show = labels.IsChecked.GetValueOrDefault()
            match grid with
            | Some o -> Puzzle.describe text show o
            | None ->
                let parse (b:TextBox) = match Int32.TryParse b.Text with true,n -> n | _ -> 0
                Puzzle.create (parse rows) (parse cols) show text 64.
        let controls : Control list = [
            if grid.IsNone then Dialogs.row [Dialogs.text "行";rows;Dialogs.text "列";cols]
            labels
            Dialogs.text "说明（可选）"
            caption
        ]
        let first = if grid.IsNone then rows else caption
        openForm owner (if grid.IsNone then "插入网格" else "网格设置") controls (select first) read finish

    let edit owner (o:Item) row col finish =
        let current = o.Cells[Puzzle.index o row col]
        let mutable fill = current.Fill
        let value = TextBox(Name="value",Text=current.Value,FontSize=19.)
        let emphasis = CheckBox(Name="emphasis",Content="强调边框",IsChecked=Nullable current.Emphasis)
        let swatches = Dialogs.row []
        let buttons =
            Puzzle.fills |> Array.mapi (fun i c ->
                let b = Button(Name="swatch"+string i,Width=36.,Height=35.,CornerRadius=CornerRadius 9.,
                               Background=SolidColorBrush(Color.Parse c),BorderThickness=Thickness 2.)
                swatches.Children.Add b
                b)
        let update () =
            buttons |> Array.iteri (fun i b -> b.BorderBrush <- if Puzzle.fills[i]=fill then Brushes.SlateBlue else Brushes.LightGray)
        buttons |> Array.iteri (fun i b -> b.Click.Add(fun _ -> fill <- Puzzle.fills[i];update()))
        update()
        let read () =
            Puzzle.change row col {Value=(if isNull value.Text then "" else value.Text)
                                   Fill=fill;Emphasis=emphasis.IsChecked.GetValueOrDefault()} o
        openForm owner $"第 {row} 行 · 第 {col} 列" [value;Dialogs.text "底色";swatches;emphasis] (select value) read finish
