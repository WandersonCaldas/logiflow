using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Roteirizacao;

/// <summary>Mapeamento EF do PK-08 (schema ops). Chamado por AppDbContext.OnModelCreating (bloco PK-08).</summary>
public static class RoutingModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<Route>(e =>
        {
            e.ToTable("route", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.TenantId, x.BranchId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.ServiceDate, x.Status });
            e.HasIndex(x => new { x.TenantId, x.CourierId, x.WindowStart });
            e.HasIndex(x => new { x.TenantId, x.VehicleId, x.WindowStart });
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.EngineVersion).HasMaxLength(40);
            e.Property(x => x.StatusReason).HasMaxLength(1000);
            e.Property(x => x.ReturnKmEstimate).HasPrecision(12, 3);
            e.Property(x => x.PeakKg).HasPrecision(18, 3);
            e.Property(x => x.PeakCubicM).HasPrecision(18, 6);
            e.OwnsMany(x => x.Breaks, o => o.ToJson());
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_route_status", "status IN ('draft','published','executing','completed','canceled')");
                t.HasCheckConstraint("ck_route_window", "window_end > window_start");
                t.HasCheckConstraint("ck_route_minutes", "return_travel_minutes >= 0 AND total_minutes >= 0 AND (manual_return_minutes IS NULL OR manual_return_minutes >= 0)");
                t.HasCheckConstraint("ck_route_published", "status IN ('draft','canceled') OR published_at IS NOT NULL");
            });
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Depot>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId, x.StartDepotId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Depot>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId, x.EndDepotId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Courier>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourierId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Vehicle>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId, x.VehicleId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Optimization>().WithMany().HasForeignKey(x => new { x.TenantId, x.OptimizationId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Stop>(e =>
        {
            e.ToTable("stop", "ops");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.TenantId, x.RouteId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.RouteId, x.Ordinal }).IsUnique().HasDatabaseName("ux_stop_route_ordinal");
            e.HasIndex(x => new { x.TenantId, x.PickupId });
            e.HasIndex(x => new { x.TenantId, x.ShipmentId });
            e.Ignore(x => x.TargetId);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Lat).HasPrecision(9, 6);
            e.Property(x => x.Lng).HasPrecision(9, 6);
            e.Property(x => x.KmEstimate).HasPrecision(12, 3);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_stop_kind", "kind IN ('pickup','delivery','return')");
                t.HasCheckConstraint("ck_stop_status", "status IN ('planned','executed','failed')");
                // targetId materializado conforme o tipo: exatamente uma referência, a do tipo.
                t.HasCheckConstraint("ck_stop_target",
                    "(kind = 'pickup') = (pickup_id IS NOT NULL) AND (kind = 'delivery') = (shipment_id IS NOT NULL) AND (kind = 'return') = (depot_id IS NOT NULL)" +
                    " AND (kind = 'return') = (client_id IS NULL)");
                t.HasCheckConstraint("ck_stop_values",
                    "ordinal > 0 AND window_end > window_start AND travel_minutes >= 0 AND service_minutes >= 0 AND (manual_travel_minutes IS NULL OR manual_travel_minutes >= 0)");
                t.HasCheckConstraint("ck_stop_coordinates", "(lat IS NULL) = (lng IS NULL) AND (lat IS NULL OR (lat BETWEEN -90 AND 90 AND lng BETWEEN -180 AND 180))");
            });
            e.HasOne<Route>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId, x.RouteId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Pickup>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.PickupId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Depot>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId, x.DepotId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<StopVolume>(e =>
        {
            e.ToTable("stop_volume", "ops");
            e.HasIndex(x => new { x.TenantId, x.RouteId, x.VolumeId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.VolumeId });
            e.HasIndex(x => new { x.TenantId, x.StopId });
            e.HasOne<Stop>().WithMany().HasForeignKey(x => new { x.TenantId, x.RouteId, x.StopId })
                .HasPrincipalKey(p => new { p.TenantId, p.RouteId, p.Id }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Volume>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.VolumeId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Optimization>(e =>
        {
            e.ToTable("optimization", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.RequestedAt });
            e.Property(x => x.InputJson).HasColumnType("jsonb");
            e.Property(x => x.FingerprintJson).HasColumnType("jsonb");
            e.Property(x => x.ProposalJson).HasColumnType("jsonb");
            e.Property(x => x.PolicyVersion).HasMaxLength(60);
            e.Property(x => x.EngineVersion).HasMaxLength(40);
            e.Property(x => x.State).HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_optimization_state",
                "state IN ('queued','running','completed','partial','failed','canceled','expired')"));
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Manifest>(e =>
        {
            e.ToTable("manifest", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.Number }).IsUnique().HasDatabaseName("ux_manifest_number");
            e.HasIndex(x => new { x.TenantId, x.RouteId }).IsUnique().HasFilter("status IN ('draft','closed','executing')")
                .HasDatabaseName("ux_manifest_route_active");
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.Status, x.CreatedAt });
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.CancelReason).HasMaxLength(1000);
            e.Property(x => x.FinishNotes).HasMaxLength(1000);
            e.Property(x => x.TotalsJson).HasColumnType("jsonb");
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_manifest_status", "status IN ('draft','closed','executing','finished','canceled')");
                t.HasCheckConstraint("ck_manifest_revision", "current_revision > 0");
                t.HasCheckConstraint("ck_manifest_closed", "status NOT IN ('closed','executing','finished') OR closed_at IS NOT NULL");
                t.HasCheckConstraint("ck_manifest_finished", "(status = 'finished') = (finished_at IS NOT NULL)");
            });
            e.HasOne<Route>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId, x.RouteId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ManifestRevision>(e =>
        {
            e.ToTable("manifest_revision", "ops");
            e.HasIndex(x => new { x.TenantId, x.ManifestId, x.Revision }).IsUnique().HasDatabaseName("ux_manifest_revision");
            e.Property(x => x.SnapshotJson).HasColumnType("jsonb");
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.ToTable(t => t.HasCheckConstraint("ck_manifest_revision_values", "revision > 0 AND (superseded_at IS NULL OR superseded_at >= closed_at)"));
            e.HasOne<Manifest>().WithMany().HasForeignKey(x => new { x.TenantId, x.ManifestId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileAsset>().WithMany().HasForeignKey(x => new { x.TenantId, x.FileId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        // M14 · a reserva de frota comum (PK-04) ganha a FK composta para a rota originadora (contrato IFleetReservations).
        b.Entity<RouteReservation>().HasOne<Route>().WithMany().HasForeignKey(x => new { x.TenantId, x.RouteId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
