using Microsoft.Extensions.Logging.Abstractions;
using SahaNet.Agent.Buffering;

namespace SahaNet.Agent.Tests;

public sealed class SqliteBufferTests : IDisposable
{
    private readonly string _dir = TestData.TempDir();
    private string DbPath => Path.Combine(_dir, "alt", "buffer.db"); // klasör yoksa oluşturulmalı

    private SqliteSnapshotBuffer Open(int max = 1000) => new(DbPath, max, NullLogger<SqliteSnapshotBuffer>.Instance);

    [Fact]
    public void Is_fifo_and_peek_does_not_delete()
    {
        using var b = Open();
        for (var i = 1; i <= 5; i++) b.Enqueue(TestData.Snapshot(i));
        var first = b.PeekOldest(3);
        Assert.Equal([1L, 2L, 3L], first.Select(x => x.Snapshot.Seq));
        Assert.Equal(5, b.Count());
        Assert.Equal([1L, 2L], b.PeekOldest(2).Select(x => x.Snapshot.Seq));
    }

    [Fact]
    public void Delete_removes_only_given_ids()
    {
        using var b = Open();
        for (var i = 1; i <= 4; i++) b.Enqueue(TestData.Snapshot(i));
        var peek = b.PeekOldest(2);
        b.Delete(peek.Select(p => p.Id));
        Assert.Equal(2, b.Count());
        Assert.Equal([3L, 4L], b.PeekOldest(10).Select(x => x.Snapshot.Seq));
    }

    [Fact]
    public void Cap_drops_oldest_rows()
    {
        using var b = Open(max: 100);
        for (var i = 1; i <= 130; i++) b.Enqueue(TestData.Snapshot(i));
        Assert.Equal(100, b.Count());
        Assert.Equal(31, b.PeekOldest(1)[0].Snapshot.Seq);
    }

    [Fact]
    public void Survives_reopen()
    {
        using (var b = Open())
        {
            b.Enqueue(TestData.Snapshot(1));
            b.Enqueue(TestData.Snapshot(2));
        }
        using var again = Open();
        Assert.Equal(2, again.Count());
        var s = again.PeekOldest(1)[0].Snapshot;
        Assert.Equal(1, s.Seq);
        Assert.Equal("test-saha", s.SiteId);
        Assert.Equal(TestData.Boot, s.BootId);
    }

    [Fact]
    public async Task Concurrent_enqueue_is_safe()
    {
        using var b = Open();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(t => Task.Run(() =>
        {
            for (var i = 0; i < 25; i++) b.Enqueue(TestData.Snapshot(t * 100 + i));
        })));
        Assert.Equal(200, b.Count());
    }

    public void Dispose() => TestData.Cleanup(_dir);
}
