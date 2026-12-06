using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Acesso.Data;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Custodia;

/// <summary>Mapeamento EF do PK-07 (schema ops). Chamado por AppDbContext.OnModelCreating (bloco PK-07).</summary>
public static class CustodiaModel
{
    public static void Configure(ModelBuilder b)
    {
        // ---- acréscimos ao núcleo de custódia do PK-04 (posição interna, bloqueio e locationLabel dos movimentos)
        b.Entity<Volume>(e =>
        {
            e.Property(x => x.SortingLabel).HasMaxLength(60);
            e.Property(x => x.BlockReason).HasMaxLength(20);
            e.HasIndex(x => new { x.TenantId, x.HolderKind, x.HolderId }).HasDatabaseName("ix_volume_holder");
            e.HasIndex(x => new { x.TenantId, x.HolderBranchId, x.State }).HasDatabaseName("ix_volume_holder_branch_state");
            e.ToTable(t => t.HasCheckConstraint("ck_volume_block",
                "(blocked = (block_reason IS NOT NULL)) AND (block_reason IS NULL OR block_reason IN ('damaged','unexpected','missing','transfer'))"));
        });
        b.Entity<Movement>(e =>
        {
            e.Property(x => x.FromLabel).HasMaxLength(60);
            e.Property(x => x.ToLabel).HasMaxLength(60);
        });

        b.Entity<Reconciliation>(e =>
        {
            e.ToTable("reconciliation", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.DepotId, x.Status });
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.CreatedAt, x.Id });
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_reconciliation_status", "status IN ('open','resolved')");
                t.HasCheckConstraint("ck_reconciliation_resolved", "(status = 'resolved') = (resolved_at IS NOT NULL) AND unknown_count >= 0");
            });
            e.HasOne<Depot>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId, x.DepotId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ReconciliationItem>(e =>
        {
            e.ToTable("reconciliation_item", "ops");
            e.HasIndex(x => new { x.TenantId, x.ReconciliationId });
            e.HasIndex(x => new { x.TenantId, x.VolumeId });
            e.Property(x => x.ScannedCode).HasMaxLength(40);
            e.Property(x => x.Result).HasMaxLength(20);
            e.Property(x => x.Decision).HasMaxLength(20);
            e.Property(x => x.Resolution).HasMaxLength(500);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_reconciliation_item_result", "result IN ('ok','missing','unexpected','duplicate','damaged')");
                t.HasCheckConstraint("ck_reconciliation_item_decision",
                    "decision IS NULL OR decision IN ('accept-count','keep-blocked','release','resolve-loss')");
                t.HasCheckConstraint("ck_reconciliation_item_target", "volume_id IS NOT NULL OR scanned_code IS NOT NULL");
                t.HasCheckConstraint("ck_reconciliation_item_client", "(volume_id IS NULL) = (client_id IS NULL)");
            });
            e.HasOne<Reconciliation>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReconciliationId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Volume>().WithMany().HasForeignKey(x => new { x.TenantId, x.VolumeId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileAsset>().WithMany().HasForeignKey(x => new { x.TenantId, x.EvidenceId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ResolvedBy })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Dispatch>(e =>
        {
            e.ToTable("dispatch", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            // RN-13-01: uma expedição não cancelada por romaneio.
            e.HasIndex(x => new { x.TenantId, x.ManifestId }).IsUnique().HasFilter("status <> 'canceled'").HasDatabaseName("ux_dispatch_manifest_open");
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.Status, x.CreatedAt });
            e.Property(x => x.ManifestNumber).HasMaxLength(40);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.ExpectedJson).HasColumnType("jsonb").HasColumnName("expected");
            e.Property(x => x.DiscrepancyJson).HasColumnType("jsonb").HasColumnName("discrepancy");
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_dispatch_status", "status IN ('open','checked','released','canceled')");
                t.HasCheckConstraint("ck_dispatch_released", "(status = 'released') = (released_at IS NOT NULL)");
                t.HasCheckConstraint("ck_dispatch_canceled", "(status = 'canceled') = (canceled_at IS NOT NULL AND reason IS NOT NULL)");
                t.HasCheckConstraint("ck_dispatch_revision", "manifest_revision > 0 AND expected_count >= 0");
            });
            e.HasOne<Depot>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId, x.DepotId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Courier>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourierId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Vehicle>().WithMany().HasForeignKey(x => new { x.TenantId, x.VehicleId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Roteirizacao.Manifest>().WithMany().HasForeignKey(x => new { x.TenantId, x.ManifestId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Transfer>(e =>
        {
            e.ToTable("transfer", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.FromBranchId, x.Status, x.CreatedAt });
            e.HasIndex(x => new { x.TenantId, x.ToBranchId, x.Status, x.CreatedAt });
            e.Property(x => x.Status).HasMaxLength(30);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_transfer_status",
                    "status IN ('prepared','in-transit','partial','received','closed-with-discrepancy','canceled')");
                t.HasCheckConstraint("ck_transfer_depots", "from_depot_id <> to_depot_id");
                t.HasCheckConstraint("ck_transfer_sent", "status IN ('prepared','canceled') OR sent_at IS NOT NULL");
                t.HasCheckConstraint("ck_transfer_canceled", "(status = 'canceled') = (canceled_at IS NOT NULL AND reason IS NOT NULL)");
            });
            e.HasOne<Depot>().WithMany().HasForeignKey(x => new { x.TenantId, x.FromBranchId, x.FromDepotId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_transfer_from_depot");
            e.HasOne<Depot>().WithMany().HasForeignKey(x => new { x.TenantId, x.ToBranchId, x.ToDepotId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_transfer_to_depot");
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ResponsibleId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileAsset>().WithMany().HasForeignKey(x => new { x.TenantId, x.FileId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TransferVolume>(e =>
        {
            e.ToTable("transfer_volume", "ops");
            e.HasIndex(x => new { x.TenantId, x.TransferId, x.VolumeId }).IsUnique();
            // Reserva exclusiva: um volume em no máximo uma transferência ativa.
            e.HasIndex(x => new { x.TenantId, x.VolumeId }).IsUnique().HasFilter("active").HasDatabaseName("ux_transfer_volume_active");
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Resolution).HasMaxLength(500);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_transfer_volume_status", "status IN ('planned','in-transit','received','resolved')");
                t.HasCheckConstraint("ck_transfer_volume_active", "NOT active OR status IN ('planned','in-transit')");
            });
            e.HasOne<Transfer>().WithMany().HasForeignKey(x => new { x.TenantId, x.TransferId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Volume>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.VolumeId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ResolvedBy })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
