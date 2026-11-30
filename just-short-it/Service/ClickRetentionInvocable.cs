using Coravel.Invocable;

namespace JustShortIt.Service;

public sealed class ClickRetentionInvocable(SqliteMaintenanceRepository repository, TimeProvider clock) : IInvocable
{
    public Task Invoke() => repository.ArchiveClicksBeforeAsync(clock.GetUtcNow().AddMonths(-12).ToUnixTimeSeconds());
}
