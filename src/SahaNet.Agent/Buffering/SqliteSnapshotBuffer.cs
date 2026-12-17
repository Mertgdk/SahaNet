using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SahaNet.Core;
using SahaNet.Core.Contracts;

namespace SahaNet.Agent.Buffering;

public sealed record BufferedSnapshot(long Id, Snapshot Snapshot);

public interface ISnapshotBuffer
{
    void Enqueue(Snapshot snapshot);
    /// <summary>En eski N kaydı (id sırasıyla) verir; silmez.</summary>
    IReadOnlyList<BufferedSnapshot> PeekOldest(int count);
    void Delete(IEnumerable<long> ids);
    long Count();
}

/// <summary>Ölçümleri yerel SQLite dosyasında (WAL) FIFO kuyruğu olarak tutar; yeniden başlatmada kalıcıdır.</summary>
public sealed class SqliteSnapshotBuffer : ISnapshotBuffer, IDisposable
{
    private readonly object _gate = new();
    private readonly SqliteConnection _db;
    private readonly int _maxRows;
    private readonly ILogger _log;
    private long _dropped;

    public SqliteSnapshotBuffer(string path, int maxRows, ILogger<SqliteSnapshotBuffer> log)
    {
        _maxRows = maxRows;
        _log = log;
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = full, Pooling = false }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL;");
        Exec("PRAGMA synchronous=NORMAL;");
        Exec("CREATE TABLE IF NOT EXISTS snapshots (id INTEGER PRIMARY KEY AUTOINCREMENT, payload TEXT NOT NULL);");
    }

    public void Enqueue(Snapshot snapshot)
    {
        var json = JsonSerializer.Serialize(snapshot, SahaNetJson.Options);
        lock (_gate)
        {
            using (var insert = _db.CreateCommand())
            {
                insert.CommandText = "INSERT INTO snapshots (payload) VALUES ($p)";
                insert.Parameters.AddWithValue("$p", json);
                insert.ExecuteNonQuery();
            }
            // Üst sınır aşılırsa en eski kayıtlar düşer
            using var trim = _db.CreateCommand();
            trim.CommandText = """
                DELETE FROM snapshots WHERE id IN (
                  SELECT id FROM snapshots ORDER BY id LIMIT MAX(0, (SELECT COUNT(*) FROM snapshots) - $max))
                """;
            trim.Parameters.AddWithValue("$max", _maxRows);
            var removed = trim.ExecuteNonQuery();
            if (removed > 0)
            {
                var before = _dropped;
                _dropped += removed;
                if (before == 0 || before / 100 != _dropped / 100)
                    _log.LogWarning("Tampon dolu (üst sınır {Max} kayıt): en eski ölçümler siliniyor, şu ana kadar {Dropped} ölçüm düştü.", _maxRows, _dropped);
            }
        }
    }

    public IReadOnlyList<BufferedSnapshot> PeekOldest(int count)
    {
        var result = new List<BufferedSnapshot>();
        var corrupt = new List<long>();
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT id, payload FROM snapshots ORDER BY id LIMIT $n";
            cmd.Parameters.AddWithValue("$n", count);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0);
                try
                {
                    var s = JsonSerializer.Deserialize<Snapshot>(r.GetString(1), SahaNetJson.Options);
                    if (s is null) corrupt.Add(id); else result.Add(new BufferedSnapshot(id, s));
                }
                catch (JsonException) { corrupt.Add(id); }
            }
        }
        if (corrupt.Count > 0)
        {
            _log.LogWarning("Tamponda okunamayan {Count} kayıt silindi.", corrupt.Count);
            Delete(corrupt);
        }
        return result;
    }

    public void Delete(IEnumerable<long> ids)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            foreach (var id in ids)
            {
                using var cmd = _db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM snapshots WHERE id = $id";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public long Count()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM snapshots";
            return (long)cmd.ExecuteScalar()!;
        }
    }

    private void Exec(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        lock (_gate) _db.Dispose();
    }
}
