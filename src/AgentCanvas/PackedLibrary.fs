namespace AgentCanvas

open System
open System.IO
open System.Text.Json

type PortableSymbol = { Name:string; Category:string; Source:string; Shape:Item }
type Picture = { Hash:string; Png:byte array }

module LibraryFormat =
    let options =
        let settings = JsonSerializerOptions(PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=50)
        settings.Encoder <- Text.Encodings.Web.JavaScriptEncoder.Create(Text.Unicode.UnicodeRanges.All)
        settings.UnmappedMemberHandling <- Serialization.JsonUnmappedMemberHandling.Disallow
        settings

    let maxBytes = 64 * 1024 * 1024

    let rec resources (shape:Item) = seq {
        if shape.Kind="image" then yield shape.Asset
        for child in shape.Children do yield! resources child
    }

type PackedLibrary =
    { Format:string
      Version:int
      Name:string
      Items:PortableSymbol array
      Images:Picture array }

    member pack.Bytes() =
        let bytes = JsonSerializer.SerializeToUtf8Bytes(pack,LibraryFormat.options)
        if bytes.Length>LibraryFormat.maxBytes then raise(CanvasError "图库超过 64 MiB，请分成较小的库。")
        bytes

    /// Stage beside the chosen file, so a failed export never truncates a good copy.
    member pack.Write(path:string) =
        let target = Path.GetFullPath path
        let dir = Path.GetDirectoryName target
        let temporary = Path.Combine(dir,Scene.id()+".tmp")
        let data = pack.Bytes()
        let mutable created = false
        try
            do
                use output = new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)
                created <- true
                output.Write data
                output.Flush(true)
            File.Move(temporary,target,true)
            created <- false
        finally
            if created then File.Delete temporary

type LibraryPreview =
    { Package: PackedLibrary
      Warnings: string array
      Skipped: string array }
