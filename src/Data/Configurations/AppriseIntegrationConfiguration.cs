namespace Reaparr.Data;

public class AppriseIntegrationConfiguration : IEntityTypeConfiguration<AppriseIntegration>
{
    public void Configure(EntityTypeBuilder<AppriseIntegration> builder)
    {
        builder.ToTable("IntegrationsApprise");
    }
}
