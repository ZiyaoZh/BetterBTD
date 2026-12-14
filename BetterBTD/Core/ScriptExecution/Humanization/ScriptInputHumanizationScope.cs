namespace BetterBTD.Core.ScriptExecution.Humanization;

internal static class ScriptInputHumanizationScope
{
    private static readonly AsyncLocal<IScriptHumanizationPolicy?> CurrentPolicy = new();

    public static IScriptHumanizationPolicy Current => CurrentPolicy.Value ?? ScriptHumanizationPolicy.Off;

    public static IDisposable Push(IScriptHumanizationPolicy? policy)
    {
        var previous = CurrentPolicy.Value;
        CurrentPolicy.Value = policy ?? ScriptHumanizationPolicy.Off;
        return new PopWhenDisposed(previous);
    }

    private sealed class PopWhenDisposed(IScriptHumanizationPolicy? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CurrentPolicy.Value = previous;
        }
    }
}
