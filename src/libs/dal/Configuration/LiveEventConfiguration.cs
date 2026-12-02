namespace TNO.DAL.Configuration;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TNO.Entities;

public class LiveEventConfiguration : BaseTypeConfiguration<LiveEvent, int>
{
    public override void Configure(EntityTypeBuilder<LiveEvent> builder)
    {
        builder.Property(m => m.Id).IsRequired().ValueGeneratedOnAdd();
        builder.Property(m => m.LiveSourceId).IsRequired();
        builder.Property(m => m.Status).IsRequired();
        builder.Property(m => m.ScheduledStartOn);
        builder.Property(m => m.ScheduledEndOn);
        builder.Property(m => m.StartedOn);
        builder.Property(m => m.EndedOn);
        builder.Property(m => m.EndReason).IsRequired().HasMaxLength(250).HasDefaultValue("");
        builder.Property(m => m.SourceId);
        builder.Property(m => m.MediaTypeId);
        builder.Property(m => m.LicenseId);
        builder.Property(m => m.SaveAsContent).IsRequired();
        builder.Property(m => m.ContentId);
        builder.Property(m => m.ReplayUntil);
        builder.Property(m => m.Settings).IsRequired().HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb");

        builder.HasOne(m => m.LiveSource).WithMany(m => m.Events).HasForeignKey(m => m.LiveSourceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(m => m.Source).WithMany().HasForeignKey(m => m.SourceId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(m => m.MediaType).WithMany().HasForeignKey(m => m.MediaTypeId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(m => m.License).WithMany().HasForeignKey(m => m.LicenseId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(m => m.Content).WithMany().HasForeignKey(m => m.ContentId).OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(m => new { m.Status, m.ScheduledStartOn });
        // A source streams to at most one live event at a time.
        builder.HasIndex(m => m.LiveSourceId, "IX_live_event_live_source_id_live").IsUnique().HasFilter("status = 1");

        base.Configure(builder);
    }
}
