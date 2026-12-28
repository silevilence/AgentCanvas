namespace AgentCanvas

open System
open Avalonia
open Avalonia.Media

type Item =
    { Id: string
      Kind: string
      X: float
      Y: float
      W: float
      H: float
      Stroke: string
      Fill: string
      Weight: float }

type Document =
    { Id: string
      Title: string
      Version: int
      Items: Item array }

module Scene =
    let id () = Guid.NewGuid().ToString("N")
    let empty title = { Id = id(); Title = title; Version = 1; Items = [||] }
    let rectangle x y =
        { Id = id(); Kind = "rect"; X = x; Y = y; W = 128.; H = 80.
          Stroke = "#292A3A"; Fill = "#FFFFFF"; Weight = 2. }
    let bounds (o:Item) = Rect(o.X,o.Y,o.W,o.H)
    let move dx dy (o:Item) = { o with X=o.X+dx; Y=o.Y+dy }

/// One immutable scene per completed gesture. Panning and selection never enter history.
type History() =
    let mutable past : Item array list = []
    let mutable future : Item array list = []

    member _.Record items =
        past <- items :: (past |> List.truncate 79)
        future <- []

    member _.Step(redo,current) =
        match redo,past,future with
        | false,h::rest,_ ->
            past <- rest
            future <- current::future
            Some h
        | true,_,h::rest ->
            future <- rest
            past <- current::past
            Some h
        | _ -> None

    member _.CanUndo = not past.IsEmpty
    member _.CanRedo = not future.IsEmpty

module Draw =
    let brush (s:string) = SolidColorBrush(Color.Parse s)
    let item (ctx:DrawingContext) (o:Item) =
        let pen = Pen(brush o.Stroke, o.Weight)
        ctx.DrawRectangle(brush o.Fill,pen,Scene.bounds o,5.,5.)
