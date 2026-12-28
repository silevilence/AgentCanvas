namespace AgentCanvas

open System
open System.IO
open Avalonia
open Avalonia.Media
open Avalonia.Media.Imaging

exception CanvasError of string

module Rendering =
    let extent (items:Item array) =
        if items.Length=0 then Rect(0.,0.,1.,1.)
        else
            items
            |> Array.map (fun o -> (Scene.bounds o).Inflate(o.Weight/2.))
            |> Array.reduce (fun a b -> a.Union(b))

    let size (r:Rect) scale =
        let w,h = ceil(r.Width*scale), ceil(r.Height*scale)
        if not (scale>0. && scale<=4. && w>=1. && h>=1. && w<=16384. && h<=16384. && w*h<=32000000.) then
            raise(CanvasError "图像超限。比例应大于 0 且不超过 4，边长最多 16384，总计最多 3200 万像素。")
        PixelSize(int w,int h)

    let bitmap items (r:Rect) scale =
        let pixels = size r scale
        let bmp = new RenderTargetBitmap(pixels,Vector(96.,96.))
        try
            use ctx = bmp.CreateDrawingContext()
            ctx.DrawRectangle(Brushes.White,null,Rect(0.,0.,float pixels.Width,float pixels.Height))
            use _view = ctx.PushTransform(Matrix.CreateTranslation(-r.X,-r.Y) * Matrix.CreateScale(scale,scale))
            Array.iter (Draw.item ctx) items
            bmp
        with _ ->
            bmp.Dispose()
            reraise()

    let png (bmp:Bitmap) =
        use buffer = new MemoryStream()
        bmp.Save(buffer,PngBitmapEncoderOptions())
        buffer.ToArray()
