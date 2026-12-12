using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace Reaparr.Data;

public sealed partial class ReaparrDbContext : DbContext, IReaparrDbContext, IReaparrDbContextDatabase
{
    private readonly ILogger _log;
    private readonly IPathProvider _pathProvider;
    private readonly IAppRuntimeInfo _appRuntimeInfo;

    public string DatabaseName { get; }

    public ReaparrDbContext(ILogger log, IPathProvider pathProvider, IAppRuntimeInfo appRuntimeInfo)
    {
        _log = log.ForContext<ReaparrDbContext>();
        _pathProvider = pathProvider;
        _appRuntimeInfo = appRuntimeInfo;
        DatabaseName = pathProvider.DatabaseName;
    }

    /// <summary>
    /// Constructor for DbContextFactory - accepts pre-configured options.
    /// This is required for AddDbContextFactory to work properly.
    /// </summary>
    [ActivatorUtilitiesConstructor]
    public ReaparrDbContext(
        DbContextOptions<ReaparrDbContext> options,
        ILogger log,
        IPathProvider pathProvider,
        IAppRuntimeInfo appRuntimeInfo
    )
        : base(options)
    {
        _log = log.ForContext<ReaparrDbContext>();
        _pathProvider = pathProvider;
        _appRuntimeInfo = appRuntimeInfo;
        DatabaseName = pathProvider.DatabaseName;
    }

    /// <summary>
    /// Constructor for DbContextFactory with explicit database name - accepts pre-configured options used in unit and integration testing.
    /// </summary>
    public ReaparrDbContext(
        DbContextOptions<ReaparrDbContext> options,
        ILogger log,
        IPathProvider pathProvider,
        IAppRuntimeInfo appRuntimeInfo,
        string databaseName
    )
        : base(options)
    {
        _log = log.ForContext<ReaparrDbContext>();
        _pathProvider = pathProvider;
        _appRuntimeInfo = appRuntimeInfo;
        DatabaseName = databaseName;

        Database.OpenConnection();
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            optionsBuilder.DefaultConfiguration(_pathProvider, _appRuntimeInfo, typeof(ReaparrDbContext));
        }

        optionsBuilder.UseSeeding(ReaparrDBContextSeed.Seed(_pathProvider));

        optionsBuilder.UseAsyncSeeding(ReaparrDBContextSeed.SeedAsync(_pathProvider));
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);

        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.UseCollation(OrderByNaturalExtensions.CollationName);

        builder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());

        builder.AddQuartzTables(Database.ProviderName);

        base.OnModelCreating(builder);
    }
}
