module AgentCanvas.Tests.Excalidraw

open System
open System.IO
open Avalonia
open Avalonia.Controls
open Avalonia.Headless
open Avalonia.Input
open Xunit
open AgentCanvas
open AgentCanvas.Tests.Desktop
open AgentCanvas.Tests.Library

let fixture name = Path.Combine(__SOURCE_DIRECTORY__,"Fixtures","Excalidraw",name+".excalidrawlib")
let file (data:string) =
    let path = Path.Combine(newStore(),"混合图形.excalidrawlib")
    File.WriteAllText(path,data)
    path

let clickAt (w:Window) p = drag w p p

let mixed = """{"type":"excalidrawlib","version":2,"source":"https://example.invalid/",
"libraryItems":[
  {"name":"流程图","elements":[
    {"type":"rectangle","x":0,"y":0,"width":130,"height":84,"strokeColor":"#202124","backgroundColor":"#edf6f5","fillStyle":"hachure"},
    {"type":"ellipse","x":160,"y":0,"width":100,"height":80},
    {"type":"diamond","x":290,"y":0,"width":80,"height":80},
    {"type":"text","x":20,"y":27,"width":60,"height":24,"text":"入口","fontSize":20},
    {"type":"line","x":70,"y":120,"points":[[0,0],[0,44],[130,44]]},
    {"type":"arrow","x":230,"y":110,"points":[[0,0],[61,37]]},
    {"type":"freedraw","x":5,"y":182,"points":[[0,0],[26,21],[55,8]]}
  ]},
  {"name":"不完整","elements":[{"type":"rectangle","width":90,"height":20},{"type":"unknown","url":"https://example.invalid/test"}]},
  {"name":"缺坐标点","elements":[{"type":"line","points":[[3]]}]}
]}"""

[<Fact>]
let T34_mixed_items_all_or_nothing () = ui (fun () ->
    let w = show (newStore())
    let path = file mixed
    let parsed = Importer.read path
    Assert.Equal(2,parsed.Skipped.Length)
    Assert.Contains("unknown",String.concat " " parsed.Skipped)
    Assert.Contains("字体",String.concat " " parsed.Warnings)
    w.ImportFile path
    let dialog = child w
    screenshot dialog "34-mixed-preview.png"
    click dialog "acceptImport"
    let entry = Assert.Single(w.Shelf.Symbols)
    Assert.Equal("流程图",entry.Name)
    Assert.False(entry.Shared)
    place w entry.Key 495. 300.
    click w "ungroup"
    let items = w.Document.Items
    Assert.Equal<string array>([|"rect";"circle";"diamond";"text";"line";"arrow";"pen"|],items |> Array.map (fun o -> o.Kind))
    Assert.Equal(3,items[4].Points.Length)
    Assert.Equal(160.,items[1].X-items[0].X)
    let p = at w (items[3].X+12.) (items[3].Y+7.)
    clickAt w (at w 775. 439.)
    drag w p p
    editLabel w "入口二"
    Assert.Equal("入口二",w.Document.Items[3].Text)
    let ink = Scene.vertices items[6] |> Array.item 1
    clickAt w (at w ink.X ink.Y)
    press w Key.Delete RawInputModifiers.None
    Assert.Equal(6,w.Document.Items.Length)
    let endPoint = Scene.vertices items[4] |> Array.last
    let tip = at w endPoint.X endPoint.Y
    clickAt w (tip-Vector(45.,0.))
    drag w tip (tip+Vector(-5.,21.))
    Assert.Equal(3,w.Document.Items[4].Points.Length)
    Assert.Equal(endPoint.Y+21.,(Scene.vertices w.Document.Items[4] |> Array.last).Y,2)
    Assert.Equal(mixed,File.ReadAllText path)
    let malformed = file (mixed.Replace("excalidrawlib","excalidraw"))
    Assert.Throws<CanvasError>(fun () -> Importer.read malformed |> ignore) |> ignore
    Assert.Single w.Shelf.Books |> ignore
    w.Close())

[<Fact>]
let T34_official_wireframe_fixture () = ui (fun () ->
    let w = show (newStore())
    let path = fixture "wireframing-placeholders"
    let bytes = File.ReadAllBytes path
    let p = Importer.read path
    Assert.Equal(10,p.Package.Items.Length+p.Skipped.Length)
    Assert.True(p.Package.Items.Length>=8)
    w.ImportFile path
    let d = child w
    screenshot d "34-official-preview.png"
    click d "acceptImport"
    let blue = w.Shelf.Symbols |> Array.find (fun s -> s.Name="Blue Widget")
    place w blue.Key 441. 288.
    screenshot w "34-wireframes.png"
    let placed = Assert.Single w.Document.Items
    Assert.Contains(all placed,fun o -> o.Fill.Equals("#4286ef",StringComparison.OrdinalIgnoreCase))
    Assert.Equal<byte array>(bytes,File.ReadAllBytes path)
    w.Close())
