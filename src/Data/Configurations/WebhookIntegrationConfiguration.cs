namespace Reaparr.Data;

public class WebhookIntegrationConfiguration : IEntityTypeConfiguration<WebhookIntegration>
{
    public void Configure(EntityTypeBuilder<WebhookIntegration> builder)
    {
        builder.ToTable("IntegrationsWebhook");
    }
}
