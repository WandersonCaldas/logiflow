using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Acesso.Data;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Financeiro;

/// <summary>Mapeamento EF do PK-10 (schema billing). Chamado por AppDbContext.OnModelCreating (bloco PK-10).</summary>
public static class FinanceiroModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<Charge>(e =>
        {
            e.ToTable("charge", "billing");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Kind, x.SourceId }).IsUnique().HasDatabaseName("ux_charge_source");
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.ClientId, x.Status, x.Competence });
            e.HasIndex(x => new { x.TenantId, x.ShipmentId });
            e.HasIndex(x => new { x.TenantId, x.PickupId });
            e.HasIndex(x => new { x.TenantId, x.InvoiceId });
            e.HasIndex(x => new { x.TenantId, x.OutcomeId });
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.PendingReason).HasMaxLength(40);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_charge_kind", "kind IN ('freight','pickup','adjustment','redelivery','return')");
                t.HasCheckConstraint("ck_charge_status", "status IN ('pending','eligible','invoiced','reversed')");
                // Valor com sinal só em ajuste; demais encargos não negativos.
                t.HasCheckConstraint("ck_charge_amount", "kind = 'adjustment' OR amount >= 0");
                t.HasCheckConstraint("ck_charge_origin", "shipment_id IS NOT NULL OR pickup_id IS NOT NULL");
                t.HasCheckConstraint("ck_charge_invoiced", "status <> 'invoiced' OR invoice_id IS NOT NULL");
            });
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Pickup>().WithMany().HasForeignKey(x => new { x.TenantId, x.PickupId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Charge>().WithMany().HasForeignKey(x => new { x.TenantId, x.PreviousId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Invoice>().WithMany().HasForeignKey(x => new { x.TenantId, x.InvoiceId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Invoice>(e =>
        {
            e.ToTable("invoice", "billing");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            // UQ número por filial/ano (o número carrega a filial e o ano).
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_invoice_number");
            // Um rascunho por escopo/período exato (RN-21-02).
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.ClientId, x.PeriodFrom, x.PeriodTo }).IsUnique()
                .HasFilter("status = 'draft'").HasDatabaseName("ux_invoice_draft_scope");
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.ClientId, x.Status, x.DueDate });
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.PeriodFrom });
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.BilledTotal).HasPrecision(18, 2);
            e.Property(x => x.Balance).HasPrecision(18, 2);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.CancelReason).HasMaxLength(1000);
            e.Property(x => x.SnapshotJson).HasColumnType("jsonb").HasColumnName("snapshot");
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_invoice_status", "status IN ('draft','issued','partially-paid','paid','canceled')");
                t.HasCheckConstraint("ck_invoice_period", "period_to > period_from");
                t.HasCheckConstraint("ck_invoice_amounts", "status = 'draft' OR (billed_total >= 0 AND balance >= 0)");
                t.HasCheckConstraint("ck_invoice_issued",
                    "status IN ('draft','canceled') OR (number IS NOT NULL AND issued_at IS NOT NULL AND snapshot IS NOT NULL)");
            });
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileAsset>().WithMany().HasForeignKey(x => new { x.TenantId, x.FileId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.IssuedBy })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<InvoiceItem>(e =>
        {
            e.ToTable("invoice_item", "billing");
            // UQ encargo emitido: um encargo pertence a no máximo uma fatura (rascunho ou emitida).
            e.HasIndex(x => new { x.TenantId, x.ChargeId }).IsUnique().HasDatabaseName("ux_invoice_item_charge");
            e.HasIndex(x => new { x.TenantId, x.InvoiceId });
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Description).HasMaxLength(300);
            e.HasOne<Invoice>().WithMany().HasForeignKey(x => new { x.TenantId, x.InvoiceId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Charge>().WithMany().HasForeignKey(x => new { x.TenantId, x.ChargeId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<LedgerEntry>(e =>
        {
            e.ToTable("ledger", "billing");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.InvoiceId, x.OccurredAt });
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.Status, x.OccurredAt });
            // Referência externa única por cliente (RN-21-03).
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.ExternalRef }).IsUnique()
                .HasFilter("kind = 'payment' AND external_ref IS NOT NULL").HasDatabaseName("ux_ledger_payment_ref");
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Method).HasMaxLength(40);
            e.Property(x => x.ExternalRef).HasMaxLength(120);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.DecisionReason).HasMaxLength(1000);
            e.Property(x => x.DocumentRef).HasMaxLength(60);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_ledger_kind", "kind IN ('payment','credit','debit','payment-reversal','cancel')");
                t.HasCheckConstraint("ck_ledger_status", "status IN ('proposed','approved','rejected')");
                t.HasCheckConstraint("ck_ledger_amount", "amount > 0 OR (kind = 'cancel' AND amount = 0)");
                t.HasCheckConstraint("ck_ledger_payment", "kind <> 'payment' OR (method IS NOT NULL AND external_ref IS NOT NULL AND status = 'approved')");
                t.HasCheckConstraint("ck_ledger_reversal", "kind <> 'payment-reversal' OR previous_id IS NOT NULL");
                t.HasCheckConstraint("ck_ledger_decided", "status = 'proposed' OR kind = 'payment' OR (approver_id IS NOT NULL AND decided_at IS NOT NULL)");
            });
            e.HasOne<Invoice>().WithMany().HasForeignKey(x => new { x.TenantId, x.InvoiceId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<LedgerEntry>().WithMany().HasForeignKey(x => new { x.TenantId, x.PreviousId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileAsset>().WithMany().HasForeignKey(x => new { x.TenantId, x.FileId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Charge>().WithMany().HasForeignKey(x => new { x.TenantId, x.ChargeId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProposerId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_ledger_membership_proposer");
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ApproverId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_ledger_membership_approver");
        });

        b.Entity<CommissionPolicy>(e =>
        {
            e.ToTable("commission_policy", "billing");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.CourierId, x.EventType, x.Revision }).IsUnique().AreNullsDistinct(false)
                .HasDatabaseName("ux_commission_policy_key_revision");
            e.HasIndex(x => new { x.TenantId, x.EventType, x.From });
            e.Property(x => x.EventType).HasMaxLength(20);
            e.Property(x => x.Unit).HasMaxLength(20);
            e.Property(x => x.Mode).HasMaxLength(20);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Pct).HasPrecision(9, 4);
            e.Property(x => x.From).HasColumnName("valid_from");
            e.Property(x => x.Until).HasColumnName("valid_until");
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_commission_policy_event", "event_type IN ('pickup','delivery','attempt','return')");
                t.HasCheckConstraint("ck_commission_policy_unit", "unit IN ('shipment','volume')");
                t.HasCheckConstraint("ck_commission_policy_mode",
                    "(mode = 'fixed' AND amount IS NOT NULL AND amount >= 0 AND pct IS NULL) OR " +
                    "(mode = 'percentage' AND pct IS NOT NULL AND pct >= 0 AND pct <= 100 AND amount IS NULL)");
                t.HasCheckConstraint("ck_commission_policy_interval", "valid_until IS NULL OR valid_until > valid_from");
                t.HasCheckConstraint("ck_commission_policy_revision", "revision > 0");
            });
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Courier>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourierId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Commission>(e =>
        {
            e.ToTable("commission", "billing");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.SourceId, x.SourceUnitId, x.EventType }).IsUnique().HasDatabaseName("ux_commission_source");
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.CourierId, x.Status, x.Competence });
            e.HasIndex(x => new { x.TenantId, x.PreviousId });
            e.HasIndex(x => new { x.TenantId, x.ShipmentId });
            e.Property(x => x.EventType).HasMaxLength(20);
            e.Property(x => x.Unit).HasMaxLength(20);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Base).HasPrecision(18, 2);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.Formula).HasMaxLength(500);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_commission_event",
                    "event_type IN ('pickup','delivery','attempt','return','compensation','balance-carry')");
                t.HasCheckConstraint("ck_commission_status", "status IN ('pending','eligible','committed','paid','reversed')");
                t.HasCheckConstraint("ck_commission_unit", "unit IN ('shipment','volume')");
                // Negativo só em compensação e saldo transportado; pendência sem política não é pagável (valor zero).
                t.HasCheckConstraint("ck_commission_amount",
                    "(event_type IN ('compensation','balance-carry') AND amount <= 0) OR (event_type NOT IN ('compensation','balance-carry') AND amount >= 0)");
                t.HasCheckConstraint("ck_commission_pending", "status <> 'pending' OR amount = 0");
                t.HasCheckConstraint("ck_commission_compensation", "event_type <> 'compensation' OR (previous_id IS NOT NULL AND reason IS NOT NULL)");
            });
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Courier>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourierId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CommissionPolicy>().WithMany().HasForeignKey(x => new { x.TenantId, x.PolicyId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Commission>().WithMany().HasForeignKey(x => new { x.TenantId, x.PreviousId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => new { x.TenantId, x.ShipmentId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Settlement>(e =>
        {
            e.ToTable("settlement", "billing");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            // UQ referência de pagamento por tenant (RN-22-03).
            e.HasIndex(x => new { x.TenantId, x.ExternalRef }).IsUnique().HasFilter("external_ref IS NOT NULL").HasDatabaseName("ux_settlement_payment_ref");
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.CourierId, x.PeriodFrom, x.PeriodTo }).IsUnique()
                .HasFilter("status = 'draft'").HasDatabaseName("ux_settlement_draft_scope");
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.Status, x.PeriodFrom });
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Total).HasPrecision(18, 2);
            e.Property(x => x.PaymentMethod).HasMaxLength(40);
            e.Property(x => x.ExternalRef).HasMaxLength(120);
            e.Property(x => x.ApprovalReason).HasMaxLength(1000);
            e.Property(x => x.CancelReason).HasMaxLength(1000);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_settlement_status", "status IN ('draft','closed','approved','paid','balance-carried','canceled')");
                t.HasCheckConstraint("ck_settlement_period", "period_to > period_from");
                t.HasCheckConstraint("ck_settlement_closed", "status IN ('draft','canceled') OR (closed_by IS NOT NULL AND closed_at IS NOT NULL)");
                t.HasCheckConstraint("ck_settlement_approved", "status NOT IN ('approved','paid','balance-carried') OR approved_by IS NOT NULL");
                t.HasCheckConstraint("ck_settlement_dual", "approved_by IS NULL OR approved_by <> closed_by");
            });
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Courier>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourierId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileAsset>().WithMany().HasForeignKey(x => new { x.TenantId, x.FileId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClosedBy })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_settlement_membership_closed_by");
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ApprovedBy })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_settlement_membership_approved_by");
        });

        b.Entity<SettlementItem>(e =>
        {
            e.ToTable("settlement_item", "billing");
            e.HasIndex(x => new { x.TenantId, x.CommissionId }).IsUnique().HasDatabaseName("ux_settlement_item_commission");
            e.HasIndex(x => new { x.TenantId, x.SettlementId });
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.HasOne<Settlement>().WithMany().HasForeignKey(x => new { x.TenantId, x.SettlementId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Commission>().WithMany().HasForeignKey(x => new { x.TenantId, x.CommissionId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
