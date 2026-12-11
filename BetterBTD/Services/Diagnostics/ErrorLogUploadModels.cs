namespace BetterBTD.Services.Diagnostics;

public enum ErrorLogUploadSource
{
    AutoTaskFailure,
    ScriptFailure,
    UnhandledException
}

public sealed class ErrorLogUploadRequest
{
    public required ErrorLogUploadSource Source { get; init; }

    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;

    public required string FingerprintKey { get; init; }

    public string Message { get; init; } = string.Empty;

    public required string LogText { get; init; }

    public string? ObservationImagePath { get; init; }

    public IReadOnlyDictionary<string, string>? Metadata { get; init; }
}

public sealed class ErrorLogUploadOptions
{
    public string Region { get; init; } = string.Empty;

    public string TopicId { get; init; } = string.Empty;

    public bool EnabledInCurrentBuild { get; init; } = true;

    public int MaxImageWidth { get; init; } = 1920;

    public int MaxImageHeight { get; init; } = 1080;

    public int MaxImageBase64Chars { get; init; } = 600_000;

    public int MaxLogTextChars { get; init; } = 65_536;

    public TimeSpan FingerprintCooldown { get; init; } = TimeSpan.FromMinutes(10);

    public int MaxUploadsPerHour { get; init; } = 5;

    public int MaxUploadsPerDay { get; init; } = 15;

    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(8);
}
