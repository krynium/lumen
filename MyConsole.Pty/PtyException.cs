namespace MyConsole.Pty;

public sealed class PtyException(string message, int nativeError = 0) : Exception(nativeError == 0 ? message : $"{message} (errno {nativeError})")
{
    public int NativeError { get; } = nativeError;
}
