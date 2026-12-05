using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Tarifas;

/// <summary>Mapeamento EF do PK-05 (schema billing). Chamado por AppDbContext.OnModelCreating (bloco PK-05).</summary>
public static class TarifasModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<Tariff>(e =>
        {
            e.ToTable("tariff", "billing");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ServiceCode, x.BranchId, x.ClientId, x.AreaId, x.Revision }).IsUnique().AreNullsDistinct(false);
            e.HasIndex(x => new { x.TenantId, x.ServiceCode, x.Status, x.From });
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.ServiceCode).HasMaxLength(40);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.PublishReason).HasMaxLength(1000);
            e.Property(x => x.VolumetricFactor).HasPrecision(18, 3);
            e.Property(x => x.BandsJson).HasColumnType("jsonb").HasColumnName("bands");
            e.Property(x => x.ExtrasJson).HasColumnType("jsonb").HasColumnName("extras");
            e.Property(x => x.From).HasColumnName("valid_from");
            e.Property(x => x.Until).HasColumnName("valid_until");
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_tariff_status", "status IN ('draft','published')");
                t.HasCheckConstraint("ck_tariff_interval", "valid_until IS NULL OR valid_until > valid_from");
                t.HasCheckConstraint("ck_tariff_factor", "volumetric_factor >= 0 AND revision > 0");
                t.HasCheckConstraint("ck_tariff_area_branch", "area_id IS NULL OR branch_id IS NOT NULL");
                t.HasCheckConstraint("ck_tariff_published", "status = 'draft' OR published_at IS NOT NULL");
            });
            e.HasOne<ServiceVersion>().WithMany().HasForeignKey(x => new { x.TenantId, x.ServiceId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Area>().WithMany().HasForeignKey(x => new { x.TenantId, x.AreaId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Quote>(e =>
        {
            e.ToTable("quote", "billing");
            e.HasIndex(x => new { x.TenantId, x.ExpiresAt });
            e.Property(x => x.RequestHash).HasMaxLength(64);
            e.Property(x => x.InputJson).HasColumnType("jsonb").HasColumnName("input");
            e.Property(x => x.PartsJson).HasColumnType("jsonb").HasColumnName("parts");
            e.Property(x => x.ActualKg).HasPrecision(18, 3);
            e.Property(x => x.BillableKg).HasPrecision(18, 3);
            e.Property(x => x.CubicM).HasPrecision(18, 6);
            e.Property(x => x.Total).HasPrecision(18, 2);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Tariff>().WithMany().HasForeignKey(x => new { x.TenantId, x.TariffId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<QuoteSnapshot>(e =>
        {
            e.ToTable("quote_snapshot", "billing");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ShipmentId }).IsUnique();
            e.Property(x => x.ServiceCode).HasMaxLength(40);
            e.Property(x => x.ExplicitReason).HasMaxLength(1000);
            e.Property(x => x.InputJson).HasColumnType("jsonb").HasColumnName("input");
            e.Property(x => x.PartsJson).HasColumnType("jsonb").HasColumnName("parts");
            e.Property(x => x.ActualKg).HasPrecision(18, 3);
            e.Property(x => x.BillableKg).HasPrecision(18, 3);
            e.Property(x => x.CubicM).HasPrecision(18, 6);
            e.Property(x => x.Total).HasPrecision(18, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_quote_snapshot_total",
                "total >= 0 AND (tariff_id IS NOT NULL OR explicit_reason IS NOT NULL)"));
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Tariff>().WithMany().HasForeignKey(x => new { x.TenantId, x.TariffId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ServiceVersion>().WithMany().HasForeignKey(x => new { x.TenantId, x.ServiceId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PriceAdjustment>(e =>
        {
            e.ToTable("price_adjustment", "billing");
            e.HasIndex(x => new { x.TenantId, x.ShipmentId, x.RequestKey }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.SnapshotId });
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.Competence).HasMaxLength(7);
            e.Property(x => x.Status).HasMaxLength(20);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_price_adjustment_amount", "amount <> 0");
                t.HasCheckConstraint("ck_price_adjustment_status", "status IN ('pending','billed','cancelled')");
            });
            e.HasOne<QuoteSnapshot>().WithMany().HasForeignKey(x => new { x.TenantId, x.SnapshotId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
