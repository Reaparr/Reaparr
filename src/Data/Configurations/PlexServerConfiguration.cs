namespace Reaparr.Data;

public class PlexServerConfiguration : IEntityTypeConfiguration<PlexServer>
{
    public void Configure(EntityTypeBuilder<PlexServer> builder)
    {
        builder
            .HasQueryFilter(nameof(PlexServer.IsEnabled), x => x.IsEnabled)
            .HasQueryFilter(nameof(PlexServer.DeletionState), x => x.DeletionState == PlexServerDeletionState.Active);

        builder
            .Property(x => x.DeletionState)
            .HasMaxLength(50)
            .HasConversion(x => x.ToString(), x => Enum.Parse<PlexServerDeletionState>(x, true))
            .IsUnicode(false)
            .HasDefaultValue(PlexServerDeletionState.Active);

        builder.HasIndex(x => x.MachineIdentifier).IsUnique();

        builder
            .HasMany(x => x.PlexLibraries)
            .WithOne(x => x.PlexServer)
            .HasForeignKey(x => x.PlexServerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasMany(x => x.ServerStatus)
            .WithOne(x => x.PlexServer)
            .HasForeignKey(x => x.PlexServerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasMany(x => x.PlexServerConnections)
            .WithOne(x => x.PlexServer)
            .HasForeignKey(x => x.PlexServerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasMany(x => x.PlexAccountServers)
            .WithOne(x => x.PlexServer)
            .HasForeignKey(x => x.PlexServerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
