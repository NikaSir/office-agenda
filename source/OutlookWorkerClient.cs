using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace OutlookAgenda;

internal sealed record OutlookWorkerRequest(
    DateTime Start, DateTime End, CalendarAppointment? Appointment = null, bool OpenSeries = false,
    IReadOnlyList<string>? ConferenceDomains = null);

internal sealed record OutlookWorkerResponse(CalendarReadResult? Calendar, string? Error = null);

internal sealed class OutlookWorkerClient : IDisposable
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ExitGracePeriod = TimeSpan.FromSeconds(2);
    private static readonly UTF8Encoding PipeEncoding = new(encoderShouldEmitUTF8Identifier: false);
    private readonly object _workerGate = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly TimeSpan _timeout;
    private Process? _activeWorker;
    private bool _terminationRequested;

    internal OutlookWorkerClient(TimeSpan? timeout = null)
    {
        _timeout = timeout ?? RequestTimeout;
    }

    public async Task<CalendarReadResult> ReadAsync(DateTime start, DateTime end, IReadOnlyList<string>? conferenceDomains = null)
    {
        var response = await SendAsync(new OutlookWorkerRequest(start, end, ConferenceDomains: conferenceDomains))
            .ConfigureAwait(false);
        return response.Calendar ?? throw new InvalidOperationException("Служебный процесс Outlook не вернул данные календаря.");
    }

    public async Task OpenAsync(CalendarAppointment appointment, bool openSeries = false)
    {
        ArgumentNullException.ThrowIfNull(appointment);
        await SendAsync(new OutlookWorkerRequest(default, default, appointment, openSeries)).ConfigureAwait(false);
    }

    public void Dispose()
    {
        lock (_workerGate)
        {
            if (_shutdown.IsCancellationRequested)
                return;

            _shutdown.Cancel();
            try
            {
                // Closing the window can end the panel before the pending operation
                // resumes. Issue termination on the closing thread.
                if (_activeWorker is { } worker)
                    RequestWorkerTermination(worker);
            }
            catch (Win32Exception error)
            {
                // The operation's cleanup can retry termination.
                Debug.WriteLine(error);
            }
            finally
            {
                _shutdown.Dispose();
            }
        }
    }

    private async Task<OutlookWorkerResponse> SendAsync(OutlookWorkerRequest request)
    {
        using var deadline = StartOperation(out var process);
        using var worker = process;
        var exchange = ExchangeAsync(worker, request, deadline.Token);
        try
        {
            // Windows anonymous pipe I/O can outlive token cancellation. The deadline must
            // also bound the wait for the exchange so a blocked worker can be terminated.
            var response = await exchange.WaitAsync(deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            if (response.Error is { } message)
                throw new InvalidOperationException(message);
            return response;
        }
        catch (OperationCanceledException error) when (!_shutdown.IsCancellationRequested)
        {
            throw new TimeoutException("Outlook не ответил вовремя. Повторите попытку после закрытия диалоговых окон Outlook.", error);
        }
        catch (Exception error) when (error is JsonException or IOException)
        {
            throw new InvalidOperationException("Не удалось получить ответ от служебного процесса Outlook.", error);
        }
        finally
        {
            // Observe transport errors if cancellation returned before the exchange stopped.
            if (!exchange.IsCompletedSuccessfully)
            {
                _ = exchange.ContinueWith(task => _ = task.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            await StopWorkerAsync(worker).ConfigureAwait(false);
        }
    }

    private CancellationTokenSource StartOperation(out Process worker)
    {
        lock (_workerGate)
        {
            ObjectDisposedException.ThrowIf(_shutdown.IsCancellationRequested, this);
            if (_activeWorker is not null)
                throw new InvalidOperationException("Служебный процесс уже выполняет операцию Outlook.");

            var deadline = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
            try
            {
                deadline.CancelAfter(_timeout);
                worker = StartWorker();
                _activeWorker = worker;
                return deadline;
            }
            catch
            {
                deadline.Dispose();
                throw;
            }
        }
    }

    private static Process StartWorker()
    {
        var path = Environment.ProcessPath ??
            throw new InvalidOperationException("Не удалось определить путь к исполняемому файлу календаря.");
        var launch = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = PipeEncoding,
            StandardOutputEncoding = PipeEncoding
        };
        launch.ArgumentList.Add(OutlookWorker.Argument);

        try
        {
            return Process.Start(launch) ??
                throw new InvalidOperationException("Не удалось запустить служебный процесс Outlook.");
        }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException("Не удалось запустить служебный процесс Outlook.", error);
        }
    }

    private static async Task<OutlookWorkerResponse> ExchangeAsync(
        Process worker, OutlookWorkerRequest request, CancellationToken cancellationToken)
    {
        using var input = worker.StandardInput;
        using var output = worker.StandardOutput;
        await JsonSerializer.SerializeAsync(input.BaseStream, request, cancellationToken: cancellationToken).ConfigureAwait(false);
        input.Close();
        var response = await JsonSerializer.DeserializeAsync<OutlookWorkerResponse>(
            output.BaseStream, cancellationToken: cancellationToken).ConfigureAwait(false);
        await worker.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (worker.ExitCode != 0 || response is null)
            throw new InvalidOperationException("Служебный процесс Outlook завершился без ответа.");

        return response;
    }

    private async Task StopWorkerAsync(Process worker)
    {
        try
        {
            lock (_workerGate)
            {
                RequestWorkerTermination(worker);
            }

            await worker.WaitForExitAsync().WaitAsync(ExitGracePeriod).ConfigureAwait(false);
        }
        finally
        {
            lock (_workerGate)
            {
                _activeWorker = null;
                _terminationRequested = false;
            }
        }
    }

    private void RequestWorkerTermination(Process worker)
    {
        if (_terminationRequested || worker.HasExited)
            return;

        try
        {
            worker.Kill();
            _terminationRequested = true;
        }
        catch (Exception error) when ((error is InvalidOperationException or Win32Exception) && worker.HasExited)
        {
            // The process exited between the status check and the termination request.
        }
    }
}
