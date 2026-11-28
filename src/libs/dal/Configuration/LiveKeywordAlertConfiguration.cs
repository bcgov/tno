namespace TNO.DAL.Configuration;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TNO.Entities;

public class LiveKeywordAlertConfiguration : AuditColumnsConfiguration<LiveKeywordAlert>
{
    public override void Configure(EntityTypeBuilder<LiveKeywordAlert> builder)
    {
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).IsRequired().ValueGeneratedOnAdd();
        builder.Property(m => m.LiveKeywordGroupId).IsRequired();
        builder.Property(m => m.LiveEventId).IsRequired();
        builder.Property(m => m.LiveTranscriptId).IsRequired();
        builder.Property(m => m.Keyword).IsRequired().HasMaxLength(250);
        builder.Property(m => m.Excerpt).IsRequired().HasColumnType("text");

        builder.HasOne(m => m.LiveKeywordGroup).WithMany(m => m.Alerts).HasForeignKey(m => m.LiveKeywordGroupId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(m => m.LiveEvent).WithMany().HasForeignKey(m => m.LiveEventId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(m => m.LiveTranscript).WithMany().HasForeignKey(m => m.LiveTranscriptId).OnDelete(DeleteBehavior.Cascade);

        // One notification per keyword group per live event.
        builder.HasIndex(m => new { m.LiveKeywordGroupId, m.LiveEventId }).IsUnique();

        base.Configure(builder);
    }
}
