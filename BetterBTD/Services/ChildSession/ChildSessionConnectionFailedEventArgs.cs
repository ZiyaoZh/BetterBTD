namespace BetterBTD.Services.ChildSession;

internal sealed class ChildSessionConnectionFailedEventArgs(
    string message,
    int errorCode,
    int extendedErrorCode = 0,
    bool credentialRejected = false) : EventArgs
{
    public string Message { get; } = message;

    public int ErrorCode { get; } = errorCode;

    public int ExtendedErrorCode { get; } = extendedErrorCode;

    public bool CredentialRejected { get; } = credentialRejected;
}
