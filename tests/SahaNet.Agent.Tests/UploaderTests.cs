using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using SahaNet.Agent.Buffering;
using SahaNet.Agent.Upload;
using SahaNet.Core;
using SahaNet.Core.Contracts;

namespace SahaNet.Agent.Tests;

public sealed class UploaderTests : IDisposable
{
    private readonly string _dir = TestData.TempDir();
    private readonly SqliteSnapshotBuffer _buffer;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly UploadState _state = new();
    private readonly FakeHandler _handler = new();
    private readonly SnapshotUploader _uploader;

    public UploaderTests()
    {
        _buffer = new SqliteSnapshotBuffer(Path.Combine(_dir, "b.db"), 1000, NullLogger<SqliteSnapshotBuffer>.Instance);
        var options = new AgentOptions { SiteId = "test-saha", Server = new ServerOptions { Url = "https://merkez:8443/", BatchSize = 3 } };
        _uploader = new SnapshotUploader(_buffer, new HttpClient(_handler), _state, options, TestData.Info(), _time,
            NullLogger<SnapshotUploader>.Instance);
        for (var i = 1; i <= 7; i++) _buffer.Enqueue(TestData.Snapshot(i));
    }

    [Fact]
    public async Task Sends_oldest_first_to_the_right_url_and_deletes_after_2xx()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK);
        Assert.Equal(UploadOutcome.Sent, await _uploader.TryUploadAsync(default));

        Assert.Equal("https://merkez:8443/api/agent/v1/snapshots", _handler.Requests[0].Url);
        var batch = JsonSerializer.Deserialize<SnapshotBatch>(_handler.Requests[0].Body, SahaNetJson.Options)!;
        Assert.Equal("test-saha", batch.SiteId);
        Assert.Equal([1L, 2L, 3L], batch.Snapshots.Select(s => s.Seq));
        Assert.Equal(4, _buffer.Count());
        Assert.Equal(4, _buffer.PeekOldest(1)[0].Snapshot.Seq);
    }

    [Fact]
    public async Task Drains_the_backlog_in_batches_then_reports_idle()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.Accepted);
        var outcomes = new List<UploadOutcome>();
        for (var i = 0; i < 4; i++) outcomes.Add(await _uploader.TryUploadAsync(default));
        Assert.Equal([UploadOutcome.Sent, UploadOutcome.Sent, UploadOutcome.Sent, UploadOutcome.Idle], outcomes);
        Assert.Equal(0, _buffer.Count());
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "HTTP 403")]
    [InlineData(HttpStatusCode.InternalServerError, "HTTP 500")]
    public async Task Failure_keeps_rows_and_sets_last_error(HttpStatusCode code, string expected)
    {
        _handler.Respond = _ => new HttpResponseMessage(code);
        Assert.Equal(UploadOutcome.Failed, await _uploader.TryUploadAsync(default));
        Assert.Equal(7, _buffer.Count());
        Assert.Equal(1, _state.ConsecutiveFailures);
        Assert.Equal(expected, _state.LastError);
    }

    [Fact]
    public async Task Maps_network_exceptions_to_short_turkish_errors()
    {
        _handler.Respond = _ => throw new HttpRequestException("x", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused));
        await _uploader.TryUploadAsync(default);
        Assert.Equal("Bağlantı reddedildi", _state.LastError);

        _handler.Respond = _ => throw new TaskCanceledException();
        await _uploader.TryUploadAsync(default);
        Assert.Equal("Zaman aşımı", _state.LastError);

        _handler.Respond = _ => throw new HttpRequestException(HttpRequestError.SecureConnectionError, "tls");
        await _uploader.TryUploadAsync(default);
        Assert.Equal("TLS hatası", _state.LastError);
        Assert.Equal(3, _state.ConsecutiveFailures);
        Assert.Equal(7, _buffer.Count());
    }

    [Fact]
    public async Task Success_resets_failures_and_records_time()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        await _uploader.TryUploadAsync(default);
        await _uploader.TryUploadAsync(default);
        Assert.Equal(2, _state.ConsecutiveFailures);

        _time.Advance(TimeSpan.FromSeconds(30));
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK);
        await _uploader.TryUploadAsync(default);

        var status = _state.ToStatus();
        Assert.Equal(0, status.ConsecutiveFailures);
        Assert.Null(status.LastError);
        Assert.Equal(_time.GetUtcNow(), status.LastSuccessAt);
    }

    [Fact]
    public void Backoff_grows_exponentially_up_to_the_cap_with_20_percent_jitter()
    {
        TimeSpan B(int f, double j = 0.5) => SnapshotUploader.Backoff(f, 15, j);
        Assert.Equal(TimeSpan.FromSeconds(1), B(1));
        Assert.Equal(TimeSpan.FromSeconds(2), B(2));
        Assert.Equal(TimeSpan.FromSeconds(4), B(3));
        Assert.Equal(TimeSpan.FromSeconds(8), B(4));
        Assert.Equal(TimeSpan.FromSeconds(15), B(5));
        Assert.Equal(TimeSpan.FromSeconds(15), B(50));
        Assert.Equal(TimeSpan.FromSeconds(8 * 0.8), B(4, 0));
        Assert.Equal(TimeSpan.FromSeconds(15 * 1.2), SnapshotUploader.Backoff(9, 15, 1.0));
    }

    public void Dispose()
    {
        _buffer.Dispose();
        TestData.Cleanup(_dir);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);
        public List<(string Url, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request.RequestUri!.ToString(), await request.Content!.ReadAsStringAsync(ct)));
            return Respond(request);
        }
    }
}
