namespace Reaparr.Data;

public class DownloadTaskFileBaseConfiguration : IEntityTypeConfiguration<DownloadTaskFileBase>
{
    public void Configure(EntityTypeBuilder<DownloadTaskFileBase> builder)
    {
        builder.UseTpcMappingStrategy();

        builder.HasIndex(x => x.DownloadStatus);

        // TODO: Map DirectoryMeta with ToJson() once EF Core can read JSON on abstract TPC base types.
        // https://github.com/dotnet/efcore/issues/39814
        builder.Property(b => b.DirectoryMeta).HasJsonConversion().IsUnicode();

        builder.Property(b => b.DirectDownloadSnapshot).HasJsonConversion().IsUnicode();

        builder
            .Property(b => b.DownloadClientType)
            .HasMaxLength(10)
            .HasConversion(x => x.ToPlexDownloadClientTypeString(), x => x.ToPlexDownloadClientType())
            .HasDefaultValue(PlexDownloadClientType.Direct)
            .IsUnicode(false);
    }
}
