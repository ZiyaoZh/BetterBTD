namespace BetterBTD.Services.Diagnostics;

public interface IErrorLogUploadService
{
    void QueueUpload(ErrorLogUploadRequest request);

    Task<bool> UploadAsync(ErrorLogUploadRequest request, CancellationToken cancellationToken = default);

    Task FlushAsync(TimeSpan timeout);

    void SetTestApiMode(bool enabled);
}

internal sealed class NullErrorLogUploadService : IErrorLogUploadService
{
    public static NullErrorLogUploadService Instance { get; } = new();

    private NullErrorLogUploadService()
    {
    }

    public void QueueUpload(ErrorLogUploadRequest request)
    {
    }

    public Task<bool> UploadAsync(ErrorLogUploadRequest request, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(false);
    }

    public Task FlushAsync(TimeSpan timeout)
    {
        return Task.CompletedTask;
    }

    public void SetTestApiMode(bool enabled)
    {
    }
}
