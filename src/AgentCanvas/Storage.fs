namespace AgentCanvas

open System
open System.IO
open System.Security.Cryptography
open System.Text.Json
open Microsoft.Data.Sqlite
open Avalonia.Media.Imaging

module Storage =
    let defaultRoot () =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AgentCanvas")

    let encode value = JsonSerializer.Serialize value
    let decode<'T> (value:obj) = JsonSerializer.Deserialize<'T>(value :?> string)
    let readDocument value =
        let doc = decode<Document> value
        {doc with Items=Scene.stack doc.Items}

type Recent = { Key:string; Name:string }

type Access = { Token:string; Version:int; Editable:bool }

module Secrets =
    let token () = RandomNumberGenerator.GetHexString(48)

/// SQLite mutations are serialized by the editor's UI dispatcher.
type Store(root:string) =
    let db =
        Directory.CreateDirectory root |> ignore
        let config = SqliteConnectionStringBuilder()
        config.DataSource <- Path.Combine(root,"canvas.db")
        config.Pooling <- false
        config.DefaultTimeout <- 1
        let connection = new SqliteConnection(config.ToString())
        connection.Open()
        connection

    let images = Collections.Generic.Dictionary<string,Bitmap>()
    let fifo = Collections.Generic.Queue<string>()
    let mutable pixels = 0L
    let cost (b:Bitmap) = int64 b.PixelSize.Width * int64 b.PixelSize.Height

    let mutable transaction : SqliteTransaction = null
    let command sql (args:(string*obj) list) =
        let cmd = db.CreateCommand()
        cmd.Transaction <- transaction
        cmd.CommandText <- sql
        for k,v in args do cmd.Parameters.AddWithValue(k,v) |> ignore
        cmd

    let execute sql args =
        use cmd = command sql args
        cmd.ExecuteNonQuery() |> ignore

    do
        execute """
          PRAGMA journal_mode=WAL;
          CREATE TABLE IF NOT EXISTS grants(
            token TEXT PRIMARY KEY, canvas TEXT NOT NULL REFERENCES canvases(id),
            version INTEGER NOT NULL, snapshot TEXT NOT NULL
          );
          CREATE TABLE IF NOT EXISTS images(hash TEXT PRIMARY KEY, png BLOB NOT NULL);
          CREATE TABLE IF NOT EXISTS library(id TEXT PRIMARY KEY, data TEXT NOT NULL);
          CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
          CREATE TABLE IF NOT EXISTS canvases(
            id TEXT PRIMARY KEY, name TEXT NOT NULL, version INTEGER NOT NULL,
            updated INTEGER NOT NULL, document TEXT NOT NULL
          );
        """ []

    /// Image bytes are immutable. History and snapshots reuse the same content key.
    member _.PutImage(png:byte array) =
        let key = Convert.ToHexString(SHA256.HashData png)
        execute "INSERT OR IGNORE INTO images VALUES($key,$png)" ["$key",key;"$png",png]
        key

    member _.GetImage key =
        use cmd = command "SELECT png FROM images WHERE hash=$key" ["$key",key]
        cmd.ExecuteScalar() :?> byte array

    member this.Bitmap(key:string) =
        match images.TryGetValue key with
        | true,bitmap -> bitmap
        | _ ->
            use stream = new MemoryStream(this.GetImage key,false)
            let bitmap = new Bitmap(stream)
            while fifo.Count>0 && (pixels+cost bitmap>48000000L || fifo.Count>=48) do
                let old = fifo.Dequeue()
                pixels <- pixels-cost images[old]
                images[old].Dispose()
                images.Remove old |> ignore
            pixels <- pixels + cost bitmap
            images.Add(key,bitmap)
            fifo.Enqueue key
            bitmap

    member internal _.LibraryData =
        use cmd = command "SELECT data FROM library ORDER BY rowid" []
        use rows = cmd.ExecuteReader()
        [| while rows.Read() do yield rows.GetString(0) |]

    member internal _.PutBook(id:string,data:string) =
        execute "INSERT INTO library VALUES($id,$data) ON CONFLICT(id) DO UPDATE SET data=$data" ["$id",id;"$data",data]

    member internal _.DeleteBook(id:string) =
        execute "DELETE FROM library WHERE id=$id" ["$id",id]

    member _.GetSetting(key,fallback) =
        use cmd = command "SELECT value FROM settings WHERE key=$key" ["$key",key]
        match cmd.ExecuteScalar() with
        | :? string as value -> value
        | _ -> fallback

    member _.SetSetting(key:string,value:string) =
        execute "INSERT OR REPLACE INTO settings VALUES($key,$value)" ["$key",key; "$value",value]

    member _.Recent =
        use cmd = command "SELECT id,name FROM canvases ORDER BY updated DESC" []
        use rows = cmd.ExecuteReader()
        [| while rows.Read() do yield { Key=rows.GetString(0); Name=rows.GetString(1) } |]

    member _.Load(id:string) =
        use cmd = command "SELECT document FROM canvases WHERE id=$id" ["$id",id]
        Storage.readDocument (cmd.ExecuteScalar())

    member _.Save(doc:Document) =
        execute """
            INSERT INTO canvases VALUES($id,$title,$v,$time,$data)
            ON CONFLICT(id) DO UPDATE SET name=$title, version=$v, updated=$time, document=$data
        """ ["$id",doc.Id; "$title",doc.Title; "$v",doc.Version
             "$time",DateTime.UtcNow.Ticks; "$data",Storage.encode doc]

    member _.Share(doc:Document,?editable:bool) =
        let writable = defaultArg editable false
        let token = (if writable then "AC-RW-" else "AC-RO-") + Secrets.token()
        let snapshot = if writable then "" else Storage.encode doc
        execute """INSERT INTO grants(token,canvas,version,snapshot)
                   VALUES($token,$id,$v,$doc)"""
            ["$token",token; "$id",doc.Id; "$v",doc.Version; "$doc",snapshot]
        token

    member _.Atomic(f:unit -> 'a) =
        use tx = db.BeginTransaction()
        transaction <- tx
        try
            let result = f()
            tx.Commit()
            result
        finally
            transaction <- null

    /// A non-empty snapshot is frozen. An edit grant reads the committed canvas
    /// through the same SQL statement, including a fresh revocation check.
    member _.Resolve(token:string) =
        if String.IsNullOrWhiteSpace token || token.Length<>54 then None
        else
            let sql = """
                SELECT g.snapshot='', CASE WHEN g.snapshot='' THEN c.document ELSE g.snapshot END
                FROM grants g JOIN canvases c ON g.canvas=c.id WHERE g.token=$token
            """
            use cmd = command sql ["$token",token]
            use row = cmd.ExecuteReader()
            if row.Read() then Some(Storage.readDocument (row.GetString 1),row.GetBoolean 0)
            else None

    member _.Grants(id:string) =
        use cmd = command "SELECT token,version,snapshot='' FROM grants WHERE canvas=$id ORDER BY rowid DESC" ["$id",id]
        use rows = cmd.ExecuteReader()
        [| while rows.Read() do yield {Token=rows.GetString 0; Version=rows.GetInt32 1; Editable=rows.GetBoolean 2} |]

    member _.Revoke(id:string,token:string) =
        execute "DELETE FROM grants WHERE token=$token AND canvas=$id" ["$token",token;"$id",id]

    interface IDisposable with
        member _.Dispose() =
            for bitmap in images.Values do bitmap.Dispose()
            db.Dispose()
