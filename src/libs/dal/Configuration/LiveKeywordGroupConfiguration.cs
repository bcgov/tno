namespace TNO.DAL.Configuration;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TNO.Entities;

public class LiveKeywordGroupConfiguration : BaseTypeConfiguration<LiveKeywordGroup, int>
{
    public override void Configure(EntityTypeBuilder<LiveKeywordGroup> builder)
    {
        builder.Property(m => m.Id).IsRequired().ValueGeneratedOnAdd();
        builder.Property(m => m.OwnerId).IsRequired();
        builder.Property(m => m.Keywords).IsRequired().HasColumnType("text[]");
        builder.Property(m => m.Color).IsRequired().HasMaxLength(7).HasDefaultValue(LiveKeywordGroup.DefaultColor);
        builder.Property(m => m.NotificationId).IsRequired();

        builder.HasOne(m => m.Owner).WithMany().HasForeignKey(m => m.OwnerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(m => m.Notification).WithMany().HasForeignKey(m => m.NotificationId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(m => m.NotificationId).IsUnique();
        builder.HasIndex(m => new { m.OwnerId, m.Name }).IsUnique();

        base.Configure(builder);
    }
}
