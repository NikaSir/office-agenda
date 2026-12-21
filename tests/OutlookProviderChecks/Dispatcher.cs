namespace System.Windows.Threading;

public enum DispatcherPriority { Send }

public sealed class Dispatcher
{
    public static Dispatcher CurrentDispatcher => throw new PlatformNotSupportedException();
    public static void Run() => throw new PlatformNotSupportedException();
    public void BeginInvokeShutdown(DispatcherPriority priority) => throw new PlatformNotSupportedException();
    public DispatcherOperation<T> InvokeAsync<T>(Func<T> action) => throw new PlatformNotSupportedException();
}

public sealed class DispatcherOperation<T>
{
    public Task<T> Task => throw new PlatformNotSupportedException();
}
