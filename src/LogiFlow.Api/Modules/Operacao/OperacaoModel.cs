using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Acesso.Data;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Organizacao.Data;
using LogiFlow.Api.Modules.Tarifas;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Operacao;

/// <summary>Mapeamento EF do PK-04 (schemas ops, sla e io). Chamado por AppDbContext.OnModelCreating (bloco PK-04).</summary>
public static class OperacaoModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<Shipment>(e =>
        {
            e.ToTable("shipment", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.TenantId, x.ClientId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.RefNorm }).IsUnique();
            e.HasIndex(x => x.TrackingCode).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.TrackingState, x.CreatedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.CreatedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.PriceSnapshotId }).IsUnique();
            e.Property(x => x.Ref).HasMaxLength(100);
            e.Property(x => x.RefNorm).HasMaxLength(100);
            e.Property(x => x.InputHash).HasMaxLength(64);
            e.Property(x => x.TrackingCode).HasMaxLength(20);
            e.Property(x => x.OriginName).HasMaxLength(200);
            e.Property(x => x.OriginPhone).HasMaxLength(20);
            e.Property(x => x.OriginEmail).HasMaxLength(254);
            e.Property(x => x.DestinationName).HasMaxLength(200);
            e.Property(x => x.DestinationPhone).HasMaxLength(20);
            e.Property(x => x.DestinationEmail).HasMaxLength(254);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.TrackingState).HasMaxLength(20);
            e.Property(x => x.Channel).HasMaxLength(10);
            e.Property(x => x.CancelReason).HasMaxLength(1000);
            e.Property(x => x.ExceptionReason).HasMaxLength(1000);
            e.OwnsOne(x => x.OriginAddress, a => a.ToJson());
            e.OwnsOne(x => x.DestinationAddress, a => a.ToJson());
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_shipment_state",
                    "tracking_state IN ('requested','accepted','in-operation','delivered','closed-partially','returned','canceled')");
                t.HasCheckConstraint("ck_shipment_window", "(window_start IS NULL) = (window_end IS NULL) AND (window_end IS NULL OR window_end > window_start)");
                t.HasCheckConstraint("ck_shipment_channel", "channel IN ('admin','client','import')");
                t.HasCheckConstraint("ck_shipment_accept", "tracking_state IN ('requested','canceled') OR (accepted_at IS NOT NULL AND price_snapshot_id IS NOT NULL)");
                t.HasCheckConstraint("ck_shipment_exception", "(exception_reason IS NULL) = (exception_due_at IS NULL)");
                t.HasCheckConstraint("ck_shipment_sequence", "event_sequence >= 0");
            });
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ServiceVersion>().WithMany().HasForeignKey(x => new { x.TenantId, x.ServiceId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Recipient>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.RecipientId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Area>().WithMany().HasForeignKey(x => new { x.TenantId, x.AreaId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<QuoteSnapshot>().WithMany().HasForeignKey(x => new { x.TenantId, x.PriceSnapshotId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Volume>(e =>
        {
            e.ToTable("volume", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.TenantId, x.ShipmentId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ShipmentId, x.Ordinal }).IsUnique();
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.State).HasMaxLength(20);
            e.Property(x => x.HolderKind).HasMaxLength(20);
            e.Property(x => x.WeightKg).HasPrecision(18, 3);
            e.Property(x => x.LengthCm).HasPrecision(18, 2);
            e.Property(x => x.WidthCm).HasPrecision(18, 2);
            e.Property(x => x.HeightCm).HasPrecision(18, 2);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_volume_state", "state IN ('no-custody','at-depot','with-courier','in-transfer','delivered','returned','lost')");
                t.HasCheckConstraint("ck_volume_measures", "ordinal > 0 AND weight_kg > 0 AND length_cm > 0 AND width_cm > 0 AND height_cm > 0");
                t.HasCheckConstraint("ck_volume_holder", "holder_kind IN ('none','depot','courier','transfer','recipient','returned','lost')");
            });
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            // currentMovementId: FK composta ao movimento do próprio volume.
            e.HasOne<Movement>().WithMany().HasForeignKey(x => new { x.TenantId, x.Id, x.CurrentMovementId })
                .HasPrincipalKey(p => new { p.TenantId, p.VolumeId, p.Id }).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_volume_current_movement");
        });

        b.Entity<ShipmentEvent>(e =>
        {
            e.ToTable("shipment_event", "ops");
            e.HasIndex(x => new { x.TenantId, x.ShipmentId, x.Sequence }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.ShipmentId, x.OccurredAt });
            e.Property(x => x.EventType).HasMaxLength(60);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb").HasColumnName("payload");
            e.Property(x => x.PublicJson).HasColumnType("jsonb").HasColumnName("public_payload");
            e.ToTable(t => t.HasCheckConstraint("ck_shipment_event_sequence", "sequence > 0"));
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<VolumeBranchAccess>(e =>
        {
            e.ToTable("volume_branch_access", "ops");
            e.HasIndex(x => new { x.TenantId, x.VolumeId, x.BranchId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.ShipmentId });
            e.HasOne<Volume>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.VolumeId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Movement>(e =>
        {
            e.ToTable("movement", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.VolumeId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.VolumeId, x.Sequence }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.ReversesId }).IsUnique().HasFilter("reverses_id IS NOT NULL");
            // Mesma origem não move o mesmo volume duas vezes com a mesma ação (concorrência/repetição).
            e.HasIndex(x => new { x.TenantId, x.VolumeId, x.SourceType, x.SourceId, x.Action }).IsUnique()
                .HasFilter("source_id IS NOT NULL AND reverses_id IS NULL").HasDatabaseName("ux_movement_source");
            e.HasIndex(x => new { x.TenantId, x.ShipmentId, x.OccurredAt });
            e.Property(x => x.FromKind).HasMaxLength(20);
            e.Property(x => x.ToKind).HasMaxLength(20);
            e.Property(x => x.Action).HasMaxLength(40);
            e.Property(x => x.SourceType).HasMaxLength(40);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_movement_holders",
                    "from_kind IN ('none','depot','courier','transfer','recipient','returned','lost') AND to_kind IN ('none','depot','courier','transfer','recipient','returned','lost')");
                t.HasCheckConstraint("ck_movement_holder_ids",
                    "(to_kind IN ('none','recipient','returned','lost') OR to_id IS NOT NULL) AND sequence > 0");
            });
            e.HasOne<Volume>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.VolumeId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Movement>().WithMany().HasForeignKey(x => new { x.TenantId, x.VolumeId, x.ReversesId })
                .HasPrincipalKey(p => new { p.TenantId, p.VolumeId, p.Id }).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_movement_reverses");
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileAsset>().WithMany().HasForeignKey(x => new { x.TenantId, x.EvidenceId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Pickup>(e =>
        {
            e.ToTable("pickup", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.TenantId, x.ClientId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.RefNorm }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.Status, x.WindowStart });
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.CreatedAt, x.Id });
            e.Property(x => x.Ref).HasMaxLength(100);
            e.Property(x => x.RefNorm).HasMaxLength(100);
            e.Property(x => x.OriginName).HasMaxLength(200);
            e.Property(x => x.OriginPhone).HasMaxLength(20);
            e.Property(x => x.OriginEmail).HasMaxLength(254);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Channel).HasMaxLength(10);
            e.Property(x => x.DiscrepancyReason).HasMaxLength(1000);
            e.Property(x => x.FailureReasonCode).HasMaxLength(40);
            e.Property(x => x.CancelReason).HasMaxLength(1000);
            e.Property(x => x.ExceptionReason).HasMaxLength(1000);
            e.Property(x => x.ChargeJson).HasColumnType("jsonb").HasColumnName("charge_snapshot");
            e.Property(x => x.PriceSource).HasMaxLength(20);
            e.OwnsOne(x => x.OriginAddress, a => a.ToJson());
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_pickup_status", "status IN ('requested','scheduled','assigned','collected','failed','canceled')");
                t.HasCheckConstraint("ck_pickup_window", "window_end > window_start");
                t.HasCheckConstraint("ck_pickup_expected", "expected_volumes > 0");
                t.HasCheckConstraint("ck_pickup_channel", "channel IN ('admin','client','import')");
                t.HasCheckConstraint("ck_pickup_assigned", "status <> 'assigned' OR (courier_id IS NOT NULL AND vehicle_id IS NOT NULL)");
                t.HasCheckConstraint("ck_pickup_exception", "(exception_reason IS NULL) = (exception_due_at IS NULL)");
                t.HasCheckConstraint("ck_pickup_price_source", "price_source IS NULL OR price_source IN ('included','tariff','explicit')");
            });
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ServiceVersion>().WithMany().HasForeignKey(x => new { x.TenantId, x.ServiceId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Courier>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourierId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            // Veículo da mesma filial da coleta.
            e.HasOne<Vehicle>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId, x.VehicleId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Tariff>().WithMany().HasForeignKey(x => new { x.TenantId, x.TariffId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PickupShipment>(e =>
        {
            e.ToTable("pickup_shipment", "ops");
            e.HasIndex(x => new { x.TenantId, x.ShipmentId }).IsUnique().HasFilter("active").HasDatabaseName("ux_pickup_shipment_active");
            e.HasIndex(x => new { x.TenantId, x.PickupId });
            // Mesmo cliente nas duas pontas (FK composta por tenant e cliente).
            e.HasOne<Pickup>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.PickupId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PickupEvent>(e =>
        {
            e.ToTable("pickup_event", "ops");
            e.HasIndex(x => new { x.TenantId, x.PickupId, x.Sequence }).IsUnique();
            e.Property(x => x.EventType).HasMaxLength(60);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb").HasColumnName("payload");
            e.Property(x => x.PublicJson).HasColumnType("jsonb").HasColumnName("public_payload");
            e.ToTable(t => t.HasCheckConstraint("ck_pickup_event_sequence", "sequence > 0"));
            e.HasOne<Pickup>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.PickupId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<RouteReservation>(e =>
        {
            e.ToTable("route_reservation", "ops");
            e.HasIndex(x => new { x.TenantId, x.PickupId });
            e.HasIndex(x => new { x.TenantId, x.RouteId });
            // Volume/coleta: no máximo uma reserva ativa (exclusion constraint de frota na migration, btree_gist).
            e.HasIndex(x => new { x.TenantId, x.ResourceKind, x.ResourceId }).IsUnique()
                .HasFilter("active AND resource_kind IN ('volume','pickup')").HasDatabaseName("ux_route_reservation_item_active");
            e.Property(x => x.ResourceKind).HasMaxLength(20);
            e.Property(x => x.ReleaseReason).HasMaxLength(200);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_route_reservation_kind", "resource_kind IN ('courier','vehicle','volume','pickup')");
                t.HasCheckConstraint("ck_route_reservation_origin", "(route_id IS NULL) <> (pickup_id IS NULL)");
                t.HasCheckConstraint("ck_route_reservation_range", "range_end > range_start");
            });
            e.HasOne<Pickup>().WithMany().HasForeignKey(x => new { x.TenantId, x.PickupId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SlaClock>(e =>
        {
            e.ToTable("clock", "sla");
            e.HasIndex(x => new { x.TenantId, x.ShipmentId }).IsUnique().HasFilter("shipment_id IS NOT NULL");
            e.HasIndex(x => new { x.TenantId, x.PickupId }).IsUnique().HasFilter("pickup_id IS NOT NULL");
            e.HasIndex(x => new { x.TenantId, x.Status, x.EffectiveDueAt });
            e.Property(x => x.Timezone).HasMaxLength(64);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.DueSource).HasMaxLength(20);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_clock_target", "(shipment_id IS NULL) <> (pickup_id IS NULL)");
                t.HasCheckConstraint("ck_clock_status", "status IN ('active','paused','completed','canceled')");
                t.HasCheckConstraint("ck_clock_due", "original_due_at >= starts_at AND effective_due_at >= starts_at");
                t.HasCheckConstraint("ck_clock_due_source", "due_source IN ('policy','window','exception')");
            });
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Pickup>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.PickupId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SlaPolicy>().WithMany().HasForeignKey(x => new { x.TenantId, x.PolicyId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<OperationalDocument>(e =>
        {
            e.ToTable("operational_document", "io");
            e.HasIndex(x => new { x.TenantId, x.ShipmentId, x.Kind, x.VolumeId, x.Format, x.Revision }).IsUnique().AreNullsDistinct(false)
                .HasDatabaseName("ux_operational_document_revision");
            e.HasIndex(x => new { x.TenantId, x.ShipmentId, x.Kind, x.VolumeId, x.Format }).IsUnique().AreNullsDistinct(false)
                .HasFilter("status = 'active'").HasDatabaseName("ux_operational_document_active");
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.Status, x.CreatedAt });
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Format).HasMaxLength(20);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.TemplateVersion).HasMaxLength(40);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_operational_document_kind", "kind IN ('waybill','label') AND format IN ('a4','label100x150')");
                t.HasCheckConstraint("ck_operational_document_status", "status IN ('pending','active','superseded','canceled','failed')");
                t.HasCheckConstraint("ck_operational_document_volume", "(kind = 'label') = (volume_id IS NOT NULL) AND revision > 0");
                t.HasCheckConstraint("ck_operational_document_file", "status <> 'active' OR file_id IS NOT NULL");
            });
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Volume>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.VolumeId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileAsset>().WithMany().HasForeignKey(x => new { x.TenantId, x.FileId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        // Integridade com o PK-05: a encomenda referencia o snapshot (FK composta acima). O sentido inverso
        // (quote_snapshot.shipment_id) fica sem FK porque o contrato do PK-05 grava snapshots de encomendas de teste.
    }
}
