using Farmacia.Domain.Products;
using Farmacia.Domain.Sales;
using Farmacia.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Farmacia.Infrastructure.Persistence.Configurations;

public class TicketNumberBlockConfiguration : IEntityTypeConfiguration<TicketNumberBlock>
{
    public void Configure(EntityTypeBuilder<TicketNumberBlock> builder)
    {
        // Every counter sale checks that its number belongs to one of its device's blocks.
        builder.HasIndex(b => new { b.PharmacyId, b.DeviceId, b.First });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(b => b.IssuedTo).OnDelete(DeleteBehavior.Restrict);
    }
}

public class SaleDiscrepancyConfiguration : IEntityTypeConfiguration<SaleDiscrepancy>
{
    public void Configure(EntityTypeBuilder<SaleDiscrepancy> builder)
    {
        builder.Property(d => d.Description).HasMaxLength(500);
        builder.Property(d => d.ReviewNote).HasMaxLength(500);
        builder.Property(d => d.Expected).HasPrecision(18, 2);
        builder.Property(d => d.Actual).HasPrecision(18, 2);

        // The owner's list: what is still to review, newest first.
        builder.HasIndex(d => new { d.PharmacyId, d.ReviewedAt, d.DetectedAt });

        builder.HasOne<Sale>().WithMany().HasForeignKey(d => d.SaleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(d => d.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.ReviewedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
