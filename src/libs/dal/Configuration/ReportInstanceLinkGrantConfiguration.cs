namespace TNO.DAL.Configuration;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TNO.Entities;

public class ReportInstanceLinkGrantConfiguration : AuditColumnsConfiguration<ReportInstanceLinkGrant>
{
    public override void Configure(EntityTypeBuilder<ReportInstanceLinkGrant> builder)
    {
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).IsRequired().ValueGeneratedOnAdd();
        builder.Property(m => m.ReportInstanceId).IsRequired();
        builder.Property(m => m.TokenHash).IsRequired().HasMaxLength(64);
        builder.Property(m => m.ExpiresOn).IsRequired();
        builder.Property(m => m.RevokedOn);

        // A grant belongs to one report instance and is removed with it.
        builder.HasOne(m => m.ReportInstance).WithMany().HasForeignKey(m => m.ReportInstanceId).OnDelete(DeleteBehavior.Cascade);

        // A token identifies exactly one grant.
        builder.HasIndex(m => m.TokenHash).IsUnique();

        base.Configure(builder);
    }
}
