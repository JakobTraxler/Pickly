using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using UltraFastRawCuller.Core.Models;

namespace UltraFastRawCuller.Core.Storage;

/// <summary>
/// Bewertungen in SQLite (WAL). Schreiben passiert gebündelt auf einem Hintergrund-Thread,
/// damit ein Tastendruck nie auf die Festplatte wartet.
/// </summary>
public sealed class RatingStore : IDisposable
{
    private abstract record Op;
    private sealed record SetOp(string Path, PhotoRating Rating) : Op;
    private sealed record MoveOp(string OldPath, string NewPath) : Op;
    private sealed record RemoveOp(string Path) : Op;

    private readonly string _connectionString;
    private readonly BlockingCollection<Op> _queue = new();
    private readonly Thread _writer;
    private int _pending;

    public RatingStore(string databasePath, string? legacyDatabasePath = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        bool isNew = !File.Exists(databasePath);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = true,
        }.ToString();

        using (SqliteConnection connection = Open())
        {
            Execute(connection, "PRAGMA journal_mode=WAL;");
            Execute(connection, """
                CREATE TABLE IF NOT EXISTS Ratings (
                    FilePath     TEXT PRIMARY KEY COLLATE NOCASE,
                    Folder       TEXT NOT NULL COLLATE NOCASE,
                    Rating       INTEGER NOT NULL,
                    UpdatedAtUtc TEXT NOT NULL
                );
                """);
            Execute(connection, "CREATE INDEX IF NOT EXISTS IX_Ratings_Folder ON Ratings(Folder);");

            if (isNew && legacyDatabasePath is not null && File.Exists(legacyDatabasePath))
                ImportLegacy(connection, legacyDatabasePath);
        }

        _writer = new Thread(WriterLoop) { IsBackground = true, Name = "RatingWriter", Priority = ThreadPriority.BelowNormal };
        _writer.Start();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        Execute(connection, "PRAGMA synchronous=NORMAL;");
        Execute(connection, "PRAGMA busy_timeout=3000;");
        return connection;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Übernimmt einmalig die Bewertungen der alten Version (nur lesend).</summary>
    private static void ImportLegacy(SqliteConnection target, string legacyPath)
    {
        try
        {
            using var legacy = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = legacyPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            legacy.Open();

            using SqliteCommand read = legacy.CreateCommand();
            read.CommandText = "SELECT FilePath, Rating FROM Photos WHERE Rating <> 0;";
            using SqliteDataReader reader = read.ExecuteReader();

            using SqliteTransaction tx = target.BeginTransaction();
            using SqliteCommand insert = target.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "INSERT OR IGNORE INTO Ratings (FilePath, Folder, Rating, UpdatedAtUtc) VALUES ($p, $f, $r, $u);";
            SqliteParameter p = insert.Parameters.Add("$p", SqliteType.Text);
            SqliteParameter f = insert.Parameters.Add("$f", SqliteType.Text);
            SqliteParameter r = insert.Parameters.Add("$r", SqliteType.Integer);
            insert.Parameters.AddWithValue("$u", DateTime.UtcNow.ToString("O"));

            while (reader.Read())
            {
                string path = reader.GetString(0);
                p.Value = path;
                f.Value = Path.GetDirectoryName(path) ?? "";
                r.Value = reader.GetInt32(1);
                insert.ExecuteNonQuery();
            }
            tx.Commit();
        }
        catch
        {
            // Import ist ein Bonus – ohne alte Daten geht es auch.
        }
    }

    // ------------------------------------------------------------------ Lesen

    public Dictionary<string, PhotoRating> LoadFolder(string folder)
    {
        Flush();
        var result = new Dictionary<string, PhotoRating>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using SqliteConnection connection = Open();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT FilePath, Rating FROM Ratings WHERE Folder = $f;";
            cmd.Parameters.AddWithValue("$f", NormalizeFolder(folder));
            using SqliteDataReader reader = cmd.ExecuteReader();
            while (reader.Read())
                result[reader.GetString(0)] = (PhotoRating)reader.GetInt32(1);
        }
        catch
        {
            // Lesefehler -> ohne Bewertungen starten.
        }
        return result;
    }

    // ------------------------------------------------------------------ Schreiben (asynchron)

    public void Set(string filePath, PhotoRating rating) => Enqueue(new SetOp(filePath, rating));

    public void Move(string oldPath, string newPath) => Enqueue(new MoveOp(oldPath, newPath));

    public void Remove(string filePath) => Enqueue(new RemoveOp(filePath));

    private void Enqueue(Op op)
    {
        Interlocked.Increment(ref _pending);
        if (!_queue.TryAdd(op))
            Interlocked.Decrement(ref _pending);
    }

    /// <summary>Wartet, bis alle Schreibaufträge auf der Platte sind.</summary>
    public void Flush(int timeoutMs = 5000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (Volatile.Read(ref _pending) > 0 && sw.ElapsedMilliseconds < timeoutMs)
            Thread.Sleep(2);
    }

    private void WriterLoop()
    {
        SqliteConnection? connection = null;
        try
        {
            connection = Open();
            var batch = new List<Op>(256);

            foreach (Op first in _queue.GetConsumingEnumerable())
            {
                batch.Clear();
                batch.Add(first);
                while (batch.Count < 2000 && _queue.TryTake(out Op? more))
                    batch.Add(more);

                try
                {
                    WriteBatch(connection, batch);
                }
                catch
                {
                    // Einzelne fehlerhafte Schreibvorgänge dürfen die App nicht stoppen.
                }
                finally
                {
                    Interlocked.Add(ref _pending, -batch.Count);
                }
            }
        }
        catch
        {
            Volatile.Write(ref _pending, 0);
        }
        finally
        {
            connection?.Dispose();
        }
    }

    private static void WriteBatch(SqliteConnection connection, List<Op> batch)
    {
        using SqliteTransaction tx = connection.BeginTransaction();
        string now = DateTime.UtcNow.ToString("O");

        foreach (Op op in batch)
        {
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.Transaction = tx;

            switch (op)
            {
                case SetOp { Rating: PhotoRating.Unrated } set:
                    cmd.CommandText = "DELETE FROM Ratings WHERE FilePath = $p;";
                    cmd.Parameters.AddWithValue("$p", set.Path);
                    break;

                case SetOp set:
                    cmd.CommandText = """
                        INSERT INTO Ratings (FilePath, Folder, Rating, UpdatedAtUtc) VALUES ($p, $f, $r, $u)
                        ON CONFLICT(FilePath) DO UPDATE SET Rating = excluded.Rating, UpdatedAtUtc = excluded.UpdatedAtUtc;
                        """;
                    cmd.Parameters.AddWithValue("$p", set.Path);
                    cmd.Parameters.AddWithValue("$f", NormalizeFolder(Path.GetDirectoryName(set.Path) ?? ""));
                    cmd.Parameters.AddWithValue("$r", (int)set.Rating);
                    cmd.Parameters.AddWithValue("$u", now);
                    break;

                case MoveOp move:
                    cmd.CommandText = """
                        INSERT OR REPLACE INTO Ratings (FilePath, Folder, Rating, UpdatedAtUtc)
                        SELECT $n, $f, Rating, $u FROM Ratings WHERE FilePath = $o;
                        DELETE FROM Ratings WHERE FilePath = $o AND $o <> $n COLLATE NOCASE;
                        """;
                    cmd.Parameters.AddWithValue("$o", move.OldPath);
                    cmd.Parameters.AddWithValue("$n", move.NewPath);
                    cmd.Parameters.AddWithValue("$f", NormalizeFolder(Path.GetDirectoryName(move.NewPath) ?? ""));
                    cmd.Parameters.AddWithValue("$u", now);
                    break;

                case RemoveOp remove:
                    cmd.CommandText = "DELETE FROM Ratings WHERE FilePath = $p;";
                    cmd.Parameters.AddWithValue("$p", remove.Path);
                    break;

                default:
                    continue;
            }

            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static string NormalizeFolder(string folder) =>
        folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    public void Dispose()
    {
        _queue.CompleteAdding();
        _writer.Join(5000);
        _queue.Dispose();
    }
}
