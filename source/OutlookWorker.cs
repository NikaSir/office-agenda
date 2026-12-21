using System.IO;
using System.Text.Json;

namespace OutlookAgenda;

internal static class OutlookWorker
{
    internal const string Argument = "--outlook-worker";
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(35);

    internal static int Run()
    {
        using var deadline = new CancellationTokenSource(Lifetime);
        try
        {
            // Let this process exit even if its parent disappears during an Outlook call.
            return RunAsync(deadline.Token).WaitAsync(deadline.Token).GetAwaiter().GetResult();
        }
        catch (Exception error) when (error is IOException or JsonException or OperationCanceledException)
        {
            return 1;
        }
    }

    private static async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        var request = await JsonSerializer.DeserializeAsync<OutlookWorkerRequest>(
            input, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (request is null)
            return 1;

        OutlookWorkerResponse response;
        try
        {
            using var outlook = new OutlookCalendar();
            if (request.Appointment is { } appointment)
            {
                await outlook.OpenAsync(appointment, request.OpenSeries).ConfigureAwait(false);
                response = new OutlookWorkerResponse(null);
            }
            else
            {
                var calendar = await outlook.ReadAsync(request.Start, request.End, request.ConferenceDomains ?? [])
                    .ConfigureAwait(false);
                response = new OutlookWorkerResponse(calendar);
            }
        }
        catch (Exception error)
        {
            response = new OutlookWorkerResponse(null, error.Message);
        }

        await JsonSerializer.SerializeAsync(output, response, cancellationToken: cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        return 0;
    }
}
