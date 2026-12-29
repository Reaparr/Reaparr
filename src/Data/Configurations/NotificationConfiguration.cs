namespace Reaparr.Data;

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        // Dismissal keeps the incident open until recovery so retries cannot recreate it.
        builder.HasIndex(x => new { x.PlexServerId, x.FailureStatus }).IsUnique();
        builder
            .Property(b => b.Level)
            .HasMaxLength(20)
            .HasConversion(x => x.ToNotificationLevelString(), x => x.ToNotificationLevel())
            .IsUnicode(false);
    }
}
