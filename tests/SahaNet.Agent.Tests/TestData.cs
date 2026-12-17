using SahaNet.Core.Contracts;

namespace SahaNet.Agent.Tests;

internal static class TestData
{
    public static readonly Guid Boot = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static Snapshot Snapshot(long seq, string siteId = "test-saha") =>
        new(siteId, Boot, seq, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(seq * 5), 5, LinkType.Fiber,
            new PingResult("10.0.0.1", 4, 4, 1.0, 0.5, 2.0, 0.3), [], [], [],
            new UploadStatus(0, null, null), null, null);

    public static AgentInfo Info() => new("1.0.0", "test", "host", Boot, DateTimeOffset.UnixEpoch);

    public static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sahanet-agent-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void Cleanup(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
    }
}
