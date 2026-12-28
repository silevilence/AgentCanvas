namespace AgentCanvas

open Avalonia
open Avalonia.Controls
open Avalonia.Input
open Avalonia.Layout
open Avalonia.Media
open Avalonia.FuncUI
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Hosts
open Avalonia.FuncUI.Types

module Shell =
    let heading (text:string) (size:float) =
        TextBlock.create [
            TextBlock.text text
            TextBlock.fontSize size
            TextBlock.fontWeight FontWeight.SemiBold
            TextBlock.verticalAlignment VerticalAlignment.Center
        ]

    let view (doc:Document) (board:Board) : IView =
        DockPanel.create [
            DockPanel.background "White"
            DockPanel.children [
                Border.create [
                    Border.dock Dock.Top
                    Border.borderBrush "#E6E7ED"
                    Border.borderThickness (Thickness(0.,0.,0.,1.))
                    Border.height 64.
                    Border.padding (Thickness(20.,0.))
                    Border.child (StackPanel.create [
                        StackPanel.orientation Orientation.Horizontal
                        StackPanel.spacing 30.
                        StackPanel.children [heading "AgentCanvas" 20.; heading doc.Title 15.]
                    ])
                ]
                StackPanel.create [
                    StackPanel.dock Dock.Left
                    StackPanel.width 212.
                    StackPanel.spacing 14.
                    StackPanel.margin (Thickness 12.)
                    StackPanel.children [
                        heading "图形库" 16.
                        Border.create [
                            Border.name "tile_rect"
                            Border.background "#F6F6FA"
                            Border.cornerRadius 8.
                            Border.padding 12.
                            Border.onPointerPressed (fun e -> board.BeginPlace(Scene.rectangle 0. 0.,e))
                            Border.child (heading "矩形" 14.)
                        ]
                    ]
                ]
                ContentControl.create [
                    ContentControl.horizontalContentAlignment HorizontalAlignment.Stretch
                    ContentControl.verticalContentAlignment VerticalAlignment.Stretch
                    ContentControl.content (board :> obj)
                ]
            ]
        ]

type MainWindow() as this =
    inherit HostWindow()
    let mutable doc = Scene.empty "未命名画布"
    let board = Board((fun () -> doc),(fun items -> this.Commit items),(fun () -> this.Refresh()))
    do
        this.Title <- "AgentCanvas"
        this.Width <- 1280.
        this.Height <- 800.
        this.MinWidth <- 900.
        this.MinHeight <- 560.
        this.WindowStartupLocation <- WindowStartupLocation.CenterScreen
        this.Refresh()

    member _.Document = doc
    member private _.Commit items =
        doc <- { doc with Version=doc.Version+1; Items=items }
        board.InvalidateVisual()
        this.Refresh()
    member private _.Refresh() =
        (this :> IViewHost).Update(Some(Shell.view doc board))
