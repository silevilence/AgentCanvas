module AgentCanvas.Tests.Grids

open Avalonia
open Avalonia.Headless
open Avalonia.Controls
open Avalonia.Input
open Xunit
open AgentCanvas
open AgentCanvas.Tests.Desktop

let setText (d:Window) name value =
    let input = find name d :?> TextBox
    input.Focus() |> ignore
    input.SelectAll()
    d.KeyTextInput value
    pump()

let insert (w:MainWindow) =
    click w "tool_grid"
    let p = at w 180. 146.
    drag w p p
    child w

let edit (w:MainWindow) row col value =
    let p = Images.position w (180.+64.*float col) (146.+64.*float row)
    drag w p p
    click w "editCell"
    let d = child w
    setText d "value" value
    d

[<Fact>]
let T25_edit_grid_and_boundaries () = ui (fun () ->
    let w = show (newStore())
    let dialog = insert w
    for rows,cols in ["0","5";"3","-1";"50","2"] do
        setText dialog "rows" rows
        setText dialog "columns" cols
        click dialog "acceptGrid"
        Assert.Contains("1",(find "error" dialog :?> TextBlock).Text)
        Assert.Empty w.Document.Items
    setText dialog "rows" "5"
    setText dialog "columns" "5"
    setText dialog "caption" "第 2 行第 4 列填几？\n每行都要填入 1 到 5，每个数字只出现一次。"
    click dialog "acceptGrid"
    let initial = Assert.Single w.Document.Items
    Assert.True(initial.Labels)
    Assert.Equal(25,initial.Cells.Length)
    for i,label in [1,"2";2,"3";3,"4";4,"?";5,"1"] do
        let d = edit w 2 i label
        click d (if i=4 then "swatch2" else "swatch1")
        if i=4 then click d "emphasis"
        Assert.Contains($"第 2 行 · 第 {i} 列",d.Title)
        click d "acceptGrid"
        let cells = w.Document.Items[0].Cells
        Assert.Equal(label,cells[4+i].Value)
        Assert.Equal("2",cells[5].Value)
        if i=4 then screenshot w "25-fourth.png"
    let puzzle = w.Document.Items[0]
    Assert.Equal("?",puzzle.Cells[8].Value)
    Assert.True(puzzle.Cells[8].Emphasis)
    screenshot w "25-puzzle.png"
    let answer = edit w 2 4 "5"
    click answer "acceptGrid"
    let solution = w.Document.Items[0]
    Assert.Equal("5",solution.Cells[8].Value)
    for i in 0..24 do
        if i<>8 then Assert.Equal(puzzle.Cells[i],solution.Cells[i])
    press w Key.Z RawInputModifiers.Control
    Assert.Equal(puzzle,w.Document.Items[0])
    let long = edit w 5 5 "这是一段过长的中文说明不能进入下一个格子"
    click long "acceptGrid"
    Assert.True(long.IsVisible)
    Assert.Equal(puzzle,w.Document.Items[0])
    setText long "value" "尾"
    click long "acceptGrid"
    click (edit w 1 1 "首") "acceptGrid"
    let ends = w.Document.Items[0]
    Assert.Equal("首",ends.Cells[0].Value)
    Assert.Equal("尾",ends.Cells[24].Value)
    let p = at w 244. 210.
    drag w p (p+Vector(55.,45.))
    let moved = w.Document.Items[0]
    Assert.Equal(ends.X+55.,moved.X,2)
    Assert.Equal<Cell array>(ends.Cells,moved.Cells)
    screenshot w "25-moved.png"
    w.Close())
