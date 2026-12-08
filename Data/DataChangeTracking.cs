using System.Collections.Concurrent;
using System.Data.Common;
using Erms.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;

namespace Erms.Data;

/// <summary>Tables and users touched by one SaveChanges (or one committed transaction).</summary>
public sealed class DataChangeSet
{
    public HashSet<string> Tables { get; } = new(StringComparer.Ordinal);
    public HashSet<int> UserIds { get; } = [];

    public bool IsEmpty => Tables.Count == 0 && UserIds.Count == 0;

    public void MergeFrom(DataChangeSet other)
    {
        Tables.UnionWith(other.Tables);
        UserIds.UnionWith(other.UserIds);
    }
}

/// <summary>
/// Monotonic per-table version stamps. Report and lookup caches include the stamp of their
/// source tables in the cache key, so any committed write makes old entries unreachable at once.
/// </summary>
public interface ITableVersionStore
{
    long GetVersion(string table);

    /// <summary>e.g. "LeaveApplications:4|Users:17".</summary>
    string GetStamp(params string[] tables);

    void Bump(string table);
}

public sealed class TableVersionStore : ITableVersionStore
{
    private readonly ConcurrentDictionary<string, long> _versions = new(StringComparer.Ordinal);

    public long GetVersion(string table) => _versions.TryGetValue(table, out var v) ? v : 0;

    public string GetStamp(params string[] tables) =>
        string.Join('|', tables.Order(StringComparer.Ordinal).Select(t => $"{t}:{GetVersion(t)}"));

    public void Bump(string table) => _versions.AddOrUpdate(table, 1, (_, v) => v + 1);
}

/// <summary>Publishes committed changes: bumps table versions and drops cached session state of changed users.</summary>
public interface IDataChangeNotifier
{
    void Publish(DataChangeSet changes);
}

public sealed class DataChangeNotifier(ITableVersionStore versions, IMemoryCache cache) : IDataChangeNotifier
{
    public void Publish(DataChangeSet changes)
    {
        foreach (var table in changes.Tables)
        {
            versions.Bump(table);
        }

        foreach (var userId in changes.UserIds)
        {
            cache.Remove(CacheKeys.UserSession(userId));
        }
    }
}

/// <summary>
/// Defers change notifications made inside an explicit IDbContextTransaction until it commits,
/// and discards them on rollback.
/// </summary>
public sealed class TransactionNotificationInterceptor : DbTransactionInterceptor
{
    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        (eventData.Context as ErmsDbContext)?.PublishPendingChanges();
        base.TransactionCommitted(transaction, eventData);
    }

    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        (eventData.Context as ErmsDbContext)?.PublishPendingChanges();
        return base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
    }

    public override void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData)
    {
        (eventData.Context as ErmsDbContext)?.DiscardPendingChanges();
        base.TransactionRolledBack(transaction, eventData);
    }

    public override Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        (eventData.Context as ErmsDbContext)?.DiscardPendingChanges();
        return base.TransactionRolledBackAsync(transaction, eventData, cancellationToken);
    }
}
