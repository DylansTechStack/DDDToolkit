using System.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using IsolationLevel = System.Data.IsolationLevel;

namespace DTS.DDD.EntityFramework;

/// <summary>Reads that need several SQL queries and one state of the database.</summary>
public static class SnapshotReads
{
    /// <summary>
    /// Runs <paramref name="read"/> in a transaction in which every query reads the same state of the database. Use <c>InSnapshotAsync</c>
    /// for a list with <c>AsSplitQuery()</c>, which sends one SQL query for the list and one for each collection:
    /// <code>
    /// var orders = await context.Database.InSnapshotAsync(
    ///     token => context.Orders.AsNoTracking().AsSplitQuery().Where(order => order.CustomerId == customer).ToListAsync(token),
    ///     cancellationToken);
    /// </code>
    /// <para>
    /// Without the transaction, a row that someone else adds between two of those queries is in the second query and missing in the
    /// first. Entity Framework 11 then throws a <c>DbQueryConcurrencyException</c>. Entity Framework 10 returns an entity
    /// with an empty collection.
    /// </para>
    /// <para>
    /// The isolation level is <see cref="IsolationLevel.RepeatableRead"/> on PostgreSQL, where that level is a snapshot, and
    /// <see cref="IsolationLevel.Serializable"/> on every other relational database. When the context already has a
    /// transaction, <paramref name="read"/> runs in that transaction, with the isolation level that the transaction has.
    /// </para>
    /// </summary>
    /// <typeparam name="TResult">What the read returns.</typeparam>
    /// <param name="database">The <see cref="DbContext.Database"/> of the context that <paramref name="read"/> uses.</param>
    /// <param name="read">
    /// The read. Load the rows in it, for example with <c>ToListAsync</c>, because a query that runs later runs outside the
    /// transaction. An execution strategy that retries can call it more than once.
    /// </param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>What <paramref name="read"/> returned.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="database"/> or <paramref name="read"/> is null.</exception>
    public static Task<TResult> InSnapshotAsync<TResult>(
        this DatabaseFacade database,
        Func<CancellationToken, Task<TResult>> read,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(read);

        if (!database.IsRelational() || database.CurrentTransaction is not null
            || database.GetEnlistedTransaction() is not null || Transaction.Current is not null)
        {
            return read(cancellationToken);
        }

        var isolation = database.ProviderName == DatabaseLockedHistoryRepository.NpgsqlProvider ? IsolationLevel.RepeatableRead : IsolationLevel.Serializable;
        return database.CreateExecutionStrategy().ExecuteAsync(
            async token =>
            {
                var transaction = await database.BeginTransactionAsync(isolation, token).ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    var result = await read(token).ConfigureAwait(false);
                    await transaction.CommitAsync(token).ConfigureAwait(false);
                    return result;
                }
            },
            cancellationToken);
    }
}
