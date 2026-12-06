using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Acesso.Data;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Entregas;

/// <summary>Mapeamento EF do PK-09 (schema ops). Chamado por AppDbContext.OnModelCreating (bloco PK-09).</summary>
public static class EntregasModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<DeliveryAttempt>(e =>
        {
            e.ToTable("delivery_attempt", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.TenantId, x.ShipmentId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ShipmentId, x.AttemptNo }).IsUnique().HasDatabaseName("ux_delivery_attempt_no");
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.OccurredAt });
            e.HasIndex(x => new { x.TenantId, x.CourierId, x.OccurredAt });
            e.HasIndex(x => new { x.TenantId, x.StopId });
            e.Property(x => x.Outcome).HasMaxLength(20);
            e.Property(x => x.ReasonCode).HasMaxLength(40);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.DirectReason).HasMaxLength(1000);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_delivery_attempt_outcome", "outcome IN ('success','failure','reversal')");
                t.HasCheckConstraint("ck_delivery_attempt_values", "attempt_no > 0");
                t.HasCheckConstraint("ck_delivery_attempt_reason", "outcome <> 'failure' OR reason_code IS NOT NULL");
                t.HasCheckConstraint("ck_delivery_attempt_proof", "outcome <> 'success' OR proof_id IS NOT NULL");
                t.HasCheckConstraint("ck_delivery_attempt_reversal", "(outcome = 'reversal') = (reverses_id IS NOT NULL)");
                t.HasCheckConstraint("ck_delivery_attempt_direct", "NOT direct OR (direct_reason IS NOT NULL AND stop_id IS NULL)");
            });
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Courier>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourierId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Roteirizacao.Stop>().WithMany().HasForeignKey(x => new { x.TenantId, x.StopId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Depot>().WithMany().HasForeignKey(x => new { x.TenantId, x.DirectDepotId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DeliveryAttempt>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.ReversesId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_delivery_attempt_reverses");
            e.HasOne<Proof>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.ProofId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_delivery_attempt_proof");
        });

        b.Entity<AttemptVolume>(e =>
        {
            e.ToTable("attempt_volume", "ops");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TenantId, x.AttemptId, x.VolumeId }).IsUnique();
            // Compensação única por resultado e volume.
            e.HasIndex(x => new { x.TenantId, x.ReversesAttemptVolumeId }).IsUnique().HasFilter("reverses_attempt_volume_id IS NOT NULL")
                .HasDatabaseName("ux_attempt_volume_reverses");
            // Não duplicar a mesma execução: um resultado vigente por volume e parada.
            e.HasIndex(x => new { x.TenantId, x.VolumeId, x.StopId }).IsUnique()
                .HasFilter("stop_id IS NOT NULL AND active AND reverses_attempt_volume_id IS NULL").HasDatabaseName("ux_attempt_volume_stop");
            e.HasIndex(x => new { x.TenantId, x.ShipmentId });
            e.Property(x => x.Outcome).HasMaxLength(20);
            e.HasOne<DeliveryAttempt>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.AttemptId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Volume>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.VolumeId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Movement>().WithMany().HasForeignKey(x => new { x.TenantId, x.VolumeId, x.MovementId })
                .HasPrincipalKey(p => new { p.TenantId, p.VolumeId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AttemptVolume>().WithMany().HasForeignKey(x => x.ReversesAttemptVolumeId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Incident>(e =>
        {
            e.ToTable("incident", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.TenantId, x.ShipmentId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ShipmentId, x.ReasonCode, x.VolumeKey }).IsUnique()
                .HasFilter("status <> 'resolved'").HasDatabaseName("ux_incident_active");
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.Status });
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.PublishedAt });
            e.Property(x => x.ReasonCode).HasMaxLength(40);
            e.Property(x => x.Category).HasMaxLength(20);
            e.Property(x => x.Label).HasMaxLength(200);
            e.Property(x => x.PublicLabel).HasMaxLength(200);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.PublicMessage).HasMaxLength(1000);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Resolution).HasMaxLength(1000);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_incident_status", "status IN ('open','in-analysis','awaiting-client','resolved','reopened')");
                t.HasCheckConstraint("ck_incident_resolution", "status <> 'resolved' OR (resolution IS NOT NULL AND resolved_at IS NOT NULL)");
                t.HasCheckConstraint("ck_incident_volumes", "cardinality(volume_ids) > 0 AND severity >= 0");
                t.HasCheckConstraint("ck_incident_published", "(published_at IS NULL) = (public_message IS NULL)");
            });
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.AssigneeId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DeliveryAttempt>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.SourceAttemptId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AddressCorrection>(e =>
        {
            e.ToTable("address_correction", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ShipmentId }).IsUnique().HasFilter("status = 'pending'").HasDatabaseName("ux_address_correction_pending");
            e.HasIndex(x => new { x.TenantId, x.ShipmentId, x.CreatedAt });
            e.OwnsOne(x => x.OldAddress, a => a.ToJson());
            e.OwnsOne(x => x.ProposedAddress, a => a.ToJson());
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Channel).HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.DecisionReason).HasMaxLength(1000);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_address_correction_status", "status IN ('pending','approved','rejected')");
                t.HasCheckConstraint("ck_address_correction_decision",
                    "(status = 'pending') = (decided_at IS NULL) AND (status = 'pending' OR (approver_id IS NOT NULL AND decision_reason IS NOT NULL))");
                t.HasCheckConstraint("ck_address_correction_channel", "channel IN ('admin','client')");
            });
            e.HasOne<Incident>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.IncidentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.RequesterId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ApproverId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Proof>(e =>
        {
            e.ToTable("proof", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.TenantId, x.ShipmentId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ShipmentId, x.Kind, x.Revision }).IsUnique().HasDatabaseName("ux_proof_revision");
            // Uma prova vigente por resultado (tentativa ou tratativa de devolução).
            e.HasIndex(x => new { x.TenantId, x.AttemptId }).IsUnique()
                .HasFilter("attempt_id IS NOT NULL AND status IN ('linked','published')").HasDatabaseName("ux_proof_attempt_active");
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.PublishedAt });
            e.HasIndex(x => new { x.TenantId, x.CaseId });
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.ReceiverName).HasMaxLength(200);
            e.Property(x => x.Relation).HasMaxLength(200);
            e.Property(x => x.Method).HasMaxLength(20);
            e.Property(x => x.InternalNotes).HasMaxLength(1000);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.InvalidationReason).HasMaxLength(1000);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_proof_status", "status IN ('draft','validated','linked','published','invalidated')");
                t.HasCheckConstraint("ck_proof_kind", "kind IN ('delivery','return') AND method IN ('manual','photo','signature','document') AND revision > 0");
                t.HasCheckConstraint("ck_proof_link", "status NOT IN ('linked','published') OR (linked_at IS NOT NULL AND (attempt_id IS NOT NULL OR case_id IS NOT NULL))");
                t.HasCheckConstraint("ck_proof_invalidated", "(status = 'invalidated') = (invalidated_at IS NOT NULL) AND (status <> 'invalidated' OR invalidation_reason IS NOT NULL)");
                t.HasCheckConstraint("ck_proof_published", "status <> 'published' OR published_at IS NOT NULL");
            });
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DeliveryAttempt>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.AttemptId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_proof_attempt");
            e.HasOne<ReverseCase>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.CaseId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Proof>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.SupersedesId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_proof_supersedes");
        });

        b.Entity<ProofFile>(e =>
        {
            e.ToTable("proof_file", "ops");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TenantId, x.ProofId, x.FileId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.FileId }).IsUnique().HasDatabaseName("ux_proof_file_file");
            e.Property(x => x.AttachmentKind).HasMaxLength(20);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.Mime).HasMaxLength(100);
            e.HasOne<Proof>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProofId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileAsset>().WithMany().HasForeignKey(x => new { x.TenantId, x.FileId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ReverseCase>(e =>
        {
            e.ToTable("reverse_case", "ops");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.TenantId, x.ShipmentId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.Status });
            e.HasIndex(x => new { x.TenantId, x.ShipmentId });
            e.OwnsOne(x => x.DestinationAddress, a => a.ToJson());
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Channel).HasMaxLength(20);
            e.Property(x => x.DestinationName).HasMaxLength(200);
            e.Property(x => x.DestinationPhone).HasMaxLength(20);
            e.Property(x => x.DestinationEmail).HasMaxLength(254);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.DecisionReason).HasMaxLength(1000);
            e.Property(x => x.LossReason).HasMaxLength(1000);
            e.Property(x => x.CancelReason).HasMaxLength(1000);
            e.Property(x => x.ExtraCharge).HasPrecision(18, 2);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_reverse_case_kind", "kind IN ('redelivery','return','loss')");
                t.HasCheckConstraint("ck_reverse_case_status",
                    "status IN ('requested','approved','rejected','scheduled','executing','partial','completed','canceled')");
                t.HasCheckConstraint("ck_reverse_case_window", "(window_start IS NULL) = (window_end IS NULL) AND (window_end IS NULL OR window_end > window_start)");
                t.HasCheckConstraint("ck_reverse_case_values", "(extra_charge IS NULL OR extra_charge >= 0) AND (attempts_granted IS NULL OR attempts_granted >= 0)");
                t.HasCheckConstraint("ck_reverse_case_return", "kind <> 'return' OR destination_name IS NOT NULL");
                t.HasCheckConstraint("ck_reverse_case_loss", "loss_approved_by IS NULL OR (loss_proposed_by IS NOT NULL AND evidence_id IS NOT NULL)");
            });
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.RequestedBy })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.DecisionBy })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.LossProposedBy })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.LossApprovedBy })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileAsset>().WithMany().HasForeignKey(x => new { x.TenantId, x.EvidenceId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DeliveryAttempt>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.SourceAttemptId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ReverseVolume>(e =>
        {
            e.ToTable("reverse_volume", "ops");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TenantId, x.CaseId, x.VolumeId }).IsUnique();
            // Uma tratativa reversa ativa por volume (RN-19-01).
            e.HasIndex(x => new { x.TenantId, x.VolumeId }).IsUnique().HasFilter("active").HasDatabaseName("ux_reverse_volume_active");
            e.Property(x => x.State).HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_reverse_volume_state",
                "state IN ('pending','scheduled','delivered','returned','lost','released')"));
            e.HasOne<ReverseCase>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.CaseId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Volume>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.VolumeId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Proof>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId, x.ProofId })
                .HasPrincipalKey(p => new { p.TenantId, p.ShipmentId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Movement>().WithMany().HasForeignKey(x => new { x.TenantId, x.VolumeId, x.MovementId })
                .HasPrincipalKey(p => new { p.TenantId, p.VolumeId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
