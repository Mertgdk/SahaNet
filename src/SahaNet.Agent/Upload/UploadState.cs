using SahaNet.Core.Contracts;

namespace SahaNet.Agent.Upload;

/// <summary>Yükleyicinin durumunu ölçüm döngüsüyle paylaşır (her Snapshot'a UploadStatus olarak girer).</summary>
public sealed class UploadState
{
    private readonly object _gate = new();
    private int _failures;
    private DateTimeOffset? _lastSuccess;
    private string? _lastError;

    public int ConsecutiveFailures { get { lock (_gate) return _failures; } }
    public string? LastError { get { lock (_gate) return _lastError; } }

    public UploadStatus ToStatus()
    {
        lock (_gate) return new UploadStatus(_failures, _lastSuccess, _lastError);
    }

    public void RecordSuccess(DateTimeOffset now)
    {
        lock (_gate) { _failures = 0; _lastSuccess = now; _lastError = null; }
    }

    public void RecordFailure(string error)
    {
        lock (_gate) { _failures++; _lastError = error; }
    }
}
