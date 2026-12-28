namespace AgentCanvas

open System
open Avalonia
open Avalonia.Controls
open Avalonia.Controls.Primitives
open Avalonia.Layout
open Avalonia.Media
open Avalonia.FuncUI
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Types

type PaletteState(shelf:Shelf,changed:unit -> unit) =
    let mutable query = ""
    let mutable collapsed = false
    let mutable folded = Set.empty<string>
    do shelf.Changed.Add changed
    member _.Shelf = shelf
    member _.Query = query
    member _.Search value =
        let value = if isNull value then "" else value
        if query<>value then
            query <- value
            changed()
    member _.Collapsed = collapsed
    member _.Toggle() =
        collapsed <- not collapsed
        changed()
    member _.Expanded key = not(folded.Contains key) || query<>""
    member _.Fold key =
        folded <- if folded.Contains key then folded.Remove key else folded.Add key
        changed()
    member _.Matches (text:string) = text.Contains(query.Trim(),StringComparison.OrdinalIgnoreCase)

module Palette =
    open Widgets

    let private tile (board:Board) compact key label factory (body:IView) =
        Border.create [
            Border.name ("tile_"+key)
            Border.tip (label + " · 拖到画布或点击放入中心")
            Border.width (if compact then 45. else 62.)
            Border.height (if compact then 42. else 65.)
            Border.margin (Thickness(0.,0.,5.,7.))
            Border.background "#F6F7FA"
            Border.cornerRadius 8.
            Border.onPointerPressed ((fun e -> board.BeginPlace(factory(),compact,e)),SubPatchOptions.Always)
            Border.child (StackPanel.create [
                StackPanel.horizontalAlignment HorizontalAlignment.Center
                StackPanel.verticalAlignment VerticalAlignment.Center
                StackPanel.spacing 3.
                StackPanel.children [
                    body
                    if not compact then
                        TextBlock.create [
                            TextBlock.text label
                            TextBlock.fontSize 12.
                            TextBlock.foreground "#343C54"
                            TextBlock.textAlignment TextAlignment.Center
                            TextBlock.maxWidth 58.
                            TextBlock.textTrimming TextTrimming.CharacterEllipsis
                        ]
                ]
            ])
        ] |> View.withKey ("tile_"+key)

    let private section (state:PaletteState) name (items:IView list) =
        let openNow = state.Expanded name
        StackPanel.create [
            StackPanel.margin (Thickness(0.,7.,0.,4.))
            StackPanel.children [
                Button.create [
                    Button.horizontalAlignment HorizontalAlignment.Stretch
                    Button.horizontalContentAlignment HorizontalAlignment.Stretch
                    Button.padding (Thickness(3.,8.,4.,11.))
                    Button.background "Transparent"
                    Button.borderBrush "Transparent"
                    Button.content (DockPanel.create [
                        DockPanel.children [
                            ContentControl.create [
                                ContentControl.dock Dock.Right
                                ContentControl.verticalAlignment VerticalAlignment.Center
                                ContentControl.content (Glyph((if openNow then "down" else "right"),"#696C85",15.) :> obj)
                            ]
                            heading name 13.
                        ]
                    ])
                    Button.onClick ((fun _ -> state.Fold name),SubPatchOptions.Always)
                ]
                if openNow then
                    WrapPanel.create [WrapPanel.children items]
                    Border.create [
                        Border.height 1.
                        Border.margin (Thickness(0.,8.,0.,0.))
                        Border.background "#E6E8F2"
                    ]
            ]
        ] |> View.withKey ("category_"+name)

    let private content state (board:Board) =
        let primitives =
            [ for key,name in Widgets.primitives do
                if (state:PaletteState).Matches ("基础图形 "+name+" "+key) then
                    tile board true key name (fun () -> Scene.shape key) (glyph key ink 23.) :> IView ]
        let personal =
            [for book in state.Shelf.Books do
                 for entry in book.Entries do
                     {entry with Category=book.Name+" · "+entry.Category}]
        let symbols =
            personal @ Templates.builtins()
            |> List.filter (fun entry -> state.Matches (entry.Category+" "+entry.Name+" "+entry.Key))
            |> List.groupBy (fun entry -> entry.Category)
        ScrollViewer.create [
            ScrollViewer.horizontalScrollBarVisibility ScrollBarVisibility.Disabled
            ScrollViewer.verticalScrollBarVisibility ScrollBarVisibility.Auto
            ScrollViewer.content (StackPanel.create [
                StackPanel.children [
                    if not primitives.IsEmpty then section state "基础图形" primitives
                    for category,entries in symbols do
                        section state category [
                            for entry in entries do
                                let preview = ContentControl.create [
                                    ContentControl.content (Thumbnail(entry.Shape,board.Lookup,46.,31.) :> obj)
                                ]
                                tile board false entry.Key entry.Name (fun () -> Scene.clone entry.Shape) preview
                        ]
                    if primitives.IsEmpty && symbols.IsEmpty then
                        TextBlock.create [TextBlock.text "没有匹配的图形";TextBlock.margin 12.]
                ]
            ])
        ] |> View.withKey ("list_"+state.Query)

    let view (board:Board) (state:PaletteState) (background:IView list) importFile manage =
        Border.create [
            Border.dock Dock.Left
            Border.width (if state.Collapsed then 51. else 236.)
            Border.padding (if state.Collapsed then Thickness(7.,13.) else Thickness(16.,13.,14.,12.))
            Border.borderBrush "#E6E7ED"
            Border.borderThickness (Thickness(0.,0.,1.,0.))
            Border.child (DockPanel.create [
                DockPanel.children [
                    DockPanel.create [
                        DockPanel.dock Dock.Top
                        DockPanel.margin (Thickness(0.,0.,0.,9.))
                        DockPanel.children [
                            if not state.Collapsed then
                                TextBlock.create [
                                    TextBlock.dock Dock.Left
                                    TextBlock.fontSize 16.
                                    TextBlock.fontWeight FontWeight.SemiBold
                                    TextBlock.verticalAlignment VerticalAlignment.Center
                                    TextBlock.text "图形库"
                                ]
                            StackPanel.create [
                                StackPanel.horizontalAlignment HorizontalAlignment.Right
                                StackPanel.children [
                                    icon "toggleSidebar" "side" "展开或收起图形库" state.Toggle
                                ]
                            ]
                        ]
                    ]
                    if not state.Collapsed then
                        TextBox.create [
                            TextBox.dock Dock.Top
                            TextBox.name "search"
                            TextBox.placeHolderText "搜索图形"
                            TextBox.borderBrush "#E6E8F2"
                            TextBox.innerLeftContent (Glyph("search","#727890",16.,Margin=Thickness(9.,0.,0.,0.)) :> obj)
                            TextBox.background "#F5F6FA"
                            TextBox.cornerRadius 9.
                            TextBox.height 36.
                            TextBox.margin (Thickness(0.,0.,0.,3.))
                            TextBox.verticalContentAlignment VerticalAlignment.Center
                            TextBox.text state.Query
                            TextBox.onTextChanged state.Search
                        ] |> View.withKey "search"
                        Border.create [
                            Border.dock Dock.Bottom
                            Border.padding (Thickness(0.,8.,0.,0.))
                            Border.borderBrush "#E5E8F1"
                            Border.borderThickness (Thickness(0.,1.,0.,0.))
                            Border.child (row 6. [
                                Button.create [
                                    Button.name "import"
                                    Button.background "White"
                                    Button.borderBrush "#D8DEEE"
                                    Button.cornerRadius 8.
                                    Button.width 160.
                                    Button.height 36.
                                    Button.horizontalContentAlignment HorizontalAlignment.Center
                                    Button.content (row 6. [glyph "upload" ink 19.;heading "导入图形库" 13.])
                                    Button.onClick ((fun _ -> importFile()),SubPatchOptions.Always)
                                ] |> View.withKey "import"
                                icon "libraries" "more" "管理图库" manage
                            ])
                        ]
                        yield! background
                        content state board
                    else Border.create []
                ]
            ])
        ]
