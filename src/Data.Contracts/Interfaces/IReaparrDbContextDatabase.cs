namespace Reaparr.Data.Contracts;

public interface IReaparrDbContextDatabase : IDbContextDatabaseHelpers
{
    /// <summary>Removes the shared EF lock row while holding exclusive database setup ownership.</summary>
    Result<int> ClearAbandonedMigrationLock();
}
