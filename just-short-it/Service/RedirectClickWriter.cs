using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace JustShortIt.Service;

public sealed class RedirectClickWriter(
    RedirectClickQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<RedirectClickWriter> logger) : BackgroundService
{
    private const int BatchSize = 64;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<QueuedRedirectClick>(BatchSize);
        while (await queue.Reader.WaitToReadAsync(stoppingToken))
        {
            while (batch.Count < BatchSize && queue.Reader.TryRead(out var click))
            {
                batch.Add(click);
            }

            await SaveBatchAsync(batch, stoppingToken);
            batch.Clear();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        queue.Complete();

        try
        {
            if (ExecuteTask is { } processing)
            {
                await processing.WaitAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Shutdown deadline reached before all queued clicks could be saved.");
        }
        finally
        {
            await base.StopAsync(cancellationToken);
        }
    }

    private async Task SaveBatchAsync(IReadOnlyList<QueuedRedirectClick> batch, CancellationToken stoppingToken)
    {
        while (true)
        {
            stoppingToken.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<SqliteUrlStore>();
                await store.SaveRedirectClicksAsync(batch, stoppingToken);
                return;
            }
            catch (Exception ex) when (ex is SqliteException or DbUpdateException)
            {
                logger.LogWarning("Could not save {ClickCount} queued clicks ({ExceptionType}). Retrying the batch.",
                    batch.Count, ex.GetType().Name);
            }

            await Task.Delay(RetryDelay, stoppingToken);
        }
    }
}
