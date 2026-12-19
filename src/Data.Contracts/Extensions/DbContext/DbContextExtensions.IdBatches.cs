namespace Reaparr.Data.Contracts;

public static partial class DbContextExtensions
{
    /// <summary>
    /// Materializes a query built per batch of <paramref name="ids"/>, avoiding SQLite's SQL-variable limit
    /// for large IN clauses. Rows from every batch are concatenated in batch order.
    /// </summary>
    public static async Task<List<TEntity>> ToListInIdBatchesAsync<TEntity, TKey>(
        this IReaparrDbContext dbContext,
        IReadOnlySet<TKey> ids,
        Func<IReaparrDbContext, TKey[], IQueryable<TEntity>> queryFactory,
        CancellationToken cancellationToken
    )
        where TKey : notnull
    {
        var rows = new List<TEntity>();
        foreach (var batch in ids.Chunk(SQLITE_IN_CLAUSE_BATCH_SIZE))
            rows.AddRange(await queryFactory(dbContext, batch).ToListAsync(cancellationToken));
        return rows;
    }

    /// <summary>
    /// Materializes a query built per batch of <paramref name="ids"/> into a hash set, avoiding SQLite's
    /// SQL-variable limit for large IN clauses.
    /// </summary>
    public static async Task<HashSet<TEntity>> ToHashSetInIdBatchesAsync<TEntity, TKey>(
        this IReaparrDbContext dbContext,
        IReadOnlySet<TKey> ids,
        Func<IReaparrDbContext, TKey[], IQueryable<TEntity>> queryFactory,
        CancellationToken cancellationToken
    )
        where TKey : notnull
    {
        var values = new HashSet<TEntity>();
        foreach (var batch in ids.Chunk(SQLITE_IN_CLAUSE_BATCH_SIZE))
        {
            var rows = await queryFactory(dbContext, batch).ToListAsync(cancellationToken);
            foreach (var row in rows)
                values.Add(row);
        }
        return values;
    }

    /// <summary>
    /// Materializes a query built per batch of <paramref name="ids"/> into a dictionary, avoiding SQLite's
    /// SQL-variable limit for large IN clauses. Duplicate keys throw, matching <c>Enumerable.ToDictionary</c>.
    /// </summary>
    public static async Task<Dictionary<TKey, TValue>> ToDictionaryInIdBatchesAsync<TEntity, TBatchKey, TKey, TValue>(
        this IReaparrDbContext dbContext,
        IReadOnlySet<TBatchKey> ids,
        Func<IReaparrDbContext, TBatchKey[], IQueryable<TEntity>> queryFactory,
        Func<TEntity, TKey> keySelector,
        Func<TEntity, TValue> valueSelector,
        CancellationToken cancellationToken
    )
        where TBatchKey : notnull
        where TKey : notnull
    {
        var entries = new Dictionary<TKey, TValue>();
        foreach (var batch in ids.Chunk(SQLITE_IN_CLAUSE_BATCH_SIZE))
        {
            var rows = await queryFactory(dbContext, batch).ToListAsync(cancellationToken);
            foreach (var row in rows)
                entries.Add(keySelector(row), valueSelector(row));
        }
        return entries;
    }
}
