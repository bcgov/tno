namespace TNO.DAL.Configuration;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TNO.Entities;

public class LiveTranscriptConfiguration : AuditColumnsConfiguration<LiveTranscript>
{
    public override void Configure(EntityTypeBuilder<LiveTranscript> builder)
    {
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).IsRequired().ValueGeneratedOnAdd();
        builder.Property(m => m.LiveEventId).IsRequired();
        builder.Property(m => m.Sequence).IsRequired();
        builder.Property(m => m.StartedOn).IsRequired();
        builder.Property(m => m.OffsetMs).IsRequired();
        builder.Property(m => m.DurationMs).IsRequired();
        builder.Property(m => m.Text).IsRequired().HasColumnType("text");
        builder.Property(m => m.Confidence);

        builder.HasOne(m => m.LiveEvent).WithMany(m => m.Transcripts).HasForeignKey(m => m.LiveEventId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(m => new { m.LiveEventId, m.Sequence }).IsUnique();

        base.Configure(builder);
    }
}
