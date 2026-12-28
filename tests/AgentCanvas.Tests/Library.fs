module AgentCanvas.Tests.Library

open System
open Avalonia
open Avalonia.Controls
open Avalonia.Input
open Avalonia.Headless
open Avalonia.VisualTree
open Xunit
open AgentCanvas
open AgentCanvas.Tests.Desktop

let search (w:MainWindow) value =
    let field = find "search" w :?> TextBox
    field.Focus() |> ignore
    field.SelectAll()
    if value="" then press w Key.Back RawInputModifiers.None
    else w.KeyTextInput value
    pump()

let tile (w:MainWindow) name =
    let control = find ("tile_"+name) w
    control.BringIntoView()
    pump()
    center w control

let exists (w:Window) name =
    w.GetVisualDescendants() |> Seq.exists (function :? Control as c -> c.Name=name | _ -> false)

let place w key x y = drag w (tile w key) (at w x y)

let editLabel (w:MainWindow) label =
    click w "editText"
    let d = child w
    d.KeyTextInput label
    click d "commitText"

let rec all (o:Item) =
    seq {
        yield o
        for child in o.Children do yield! all child
    }
let labelOf (item:Item) = all item |> Seq.find (fun a -> a.Kind="text")

[<Fact>]
let T28_build_login_and_edit_component_labels () = ui (fun () ->
    let w = show (newStore())
    screenshot w "28-palette.png"
    let required = ["window";"phone";"titlebar";"sidebar";"button";"input";"check";"list";"dialog";"picture";"tabs";"toggle"]
    for key in required do
        place w key 472. 310.
        let shape = Assert.Single w.Document.Items
        Assert.Equal("group",shape.Kind)
        Assert.NotEmpty(shape.Children)
        press w Key.Z RawInputModifiers.Control
        Assert.Empty w.Document.Items
    search w "按钮"
    Assert.True(exists w "tile_button")
    Assert.False(exists w "tile_rect")
    drag w (tile w "button") (Point(48.,470.))
    Assert.Empty(w.Document.Items)
    search w ""
    Assert.True(exists w "tile_rect")
    place w "window" 497. 328.
    place w "input" 497. 254.
    place w "input" 497. 326.
    place w "button" 416. 412.
    editLabel w "登录"
    place w "button" 578. 412.
    editLabel w "取消"
    screenshot w "28-login-aligned.png"
    let initial = w.Document.Items
    Assert.Equal("登录",(labelOf initial[3]).Text)
    Assert.Equal("取消",(labelOf initial[4]).Text)
    Assert.NotEqual<string>(initial[3].Children[0].Id,initial[4].Children[0].Id)
    let item = initial[3]
    let corner = at w (item.X+item.W) (item.Y+item.H)
    drag w (at w 416. 412.) (at w 416. 412.)
    drag w corner (corner+Vector(14.,6.))
    let scaled = w.Document.Items[3]
    Assert.True(scaled.W>item.W)
    Assert.True((Scene.bounds scaled).Contains(Scene.bounds (labelOf scaled)))
    let mid = at w 426. 426.
    drag w mid (mid+Vector(-31.,25.))
    Assert.Equal(initial[4],w.Document.Items[4])
    let moved = w.Document.Items[3]
    Assert.NotEqual(scaled.X,moved.X)
    Assert.Equal(moved.X-scaled.X,(labelOf moved).X-(labelOf scaled).X,3)
    screenshot w "28-login.png"
    click w "ungroup"
    Assert.True(w.Document.Items.Length>initial.Length)
    place w "button" 775. 232.
    let last = Array.last w.Document.Items |> labelOf
    Assert.Equal("按钮",last.Text)
    w.Close())
