namespace AgentCanvas

open System
open System.IO
open System.Text.Json
open Microsoft.Data.Sqlite

module Storage =
    let defaultRoot () =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AgentCanvas")

    let encode value = JsonSerializer.Serialize value
    let decode<'T> (value:obj) = JsonSerializer.Deserialize<'T>(value :?> string)

type Recent = { Key:string; Name:string }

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

    let command sql (args:(string*obj) list) =
        let cmd = db.CreateCommand()
        cmd.CommandText <- sql
        for k,v in args do cmd.Parameters.AddWithValue(k,v) |> ignore
        cmd

    let execute sql args =
        use cmd = command sql args
        cmd.ExecuteNonQuery() |> ignore

    do
        execute """
          PRAGMA journal_mode=WAL;
          CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
          CREATE TABLE IF NOT EXISTS canvases(
            id TEXT PRIMARY KEY, name TEXT NOT NULL, version INTEGER NOT NULL,
            updated INTEGER NOT NULL, document TEXT NOT NULL
          );
        """ []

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
        Storage.decode<Document> (cmd.ExecuteScalar())

    member _.Save(doc:Document) =
        execute """
            INSERT INTO canvases VALUES($id,$title,$v,$time,$data)
            ON CONFLICT(id) DO UPDATE SET name=$title, version=$v, updated=$time, document=$data
        """ ["$id",doc.Id; "$title",doc.Title; "$v",doc.Version
             "$time",DateTime.UtcNow.Ticks; "$data",Storage.encode doc]

    interface IDisposable with
        member _.Dispose() = db.Dispose()
