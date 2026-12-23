namespace Reaparr.Data;

public class PlexAccountConfiguration : IEntityTypeConfiguration<PlexAccount>
{
    public void Configure(EntityTypeBuilder<PlexAccount> builder)
    {
        builder.HasIndex(x => x.Uuid).IsUnique();

        builder.HasMany(x => x.PlexAccountServers).WithOne(x => x.PlexAccount).OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(x => x.PlexAccountLibraries).WithOne(x => x.PlexAccount).OnDelete(DeleteBehavior.Cascade);

        builder
            .Property(x => x.SubscriptionStatus)
            .HasMaxLength(20)
            .HasConversion(x => x.ToString(), x => Enum.Parse<PlexSubscriptionStatus>(x, true))
            .IsUnicode(false)
            .HasDefaultValue(PlexSubscriptionStatus.Unknown);
    }
}
