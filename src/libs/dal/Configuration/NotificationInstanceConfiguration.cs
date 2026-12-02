namespace TNO.DAL.Configuration;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TNO.Entities;

public class NotificationInstanceConfiguration : AuditColumnsConfiguration<NotificationInstance>
{
    public override void Configure(EntityTypeBuilder<NotificationInstance> builder)
    {
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).IsRequired().ValueGeneratedOnAdd();
        builder.Property(m => m.NotificationId).IsRequired();
        builder.Property(m => m.ContentId);
        builder.Property(m => m.LiveKeywordAlertId);
        builder.Property(m => m.OwnerId);
        builder.Property(m => m.SentOn);
        builder.Property(m => m.Status).IsRequired();
        builder.Property(m => m.Response).IsRequired().HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb");
        builder.Property(m => m.Subject).IsRequired().HasColumnType("text");
        builder.Property(m => m.Body).IsRequired().HasColumnType("text");

        builder.HasOne(m => m.Notification).WithMany(m => m.Instances).HasForeignKey(m => m.NotificationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(m => m.Content).WithMany(m => m.NotificationsManyToMany).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(m => m.LiveKeywordAlert).WithMany().HasForeignKey(m => m.LiveKeywordAlertId).OnDelete(DeleteBehavior.Cascade);
        builder.ToTable(t => t.HasCheckConstraint("CK_notification_instance_subject", "(content_id IS NOT NULL) <> (live_keyword_alert_id IS NOT NULL)"));

        builder.HasIndex(m => new { m.Status, m.SentOn });
        builder.HasIndex(m => m.SentOn, "IX_notification_instance_sent_on");

        base.Configure(builder);
    }
}
