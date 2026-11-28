namespace TNO.DAL.Configuration;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TNO.Entities;

public class LiveSourceConfiguration : BaseTypeConfiguration<LiveSource, int>
{
    public override void Configure(EntityTypeBuilder<LiveSource> builder)
    {
        builder.Property(m => m.Id).IsRequired().ValueGeneratedOnAdd();
        builder.Property(m => m.IngestKeyHash).IsRequired().HasMaxLength(100);
        builder.Property(m => m.Language).IsRequired().HasMaxLength(20).HasDefaultValue("en-CA");
        builder.Property(m => m.LastAudioOn);
        builder.Property(m => m.Settings).IsRequired().HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb");

        builder.HasIndex(m => m.Name).IsUnique();
        builder.HasIndex(m => m.IngestKeyHash).IsUnique();

        base.Configure(builder);
    }
}
