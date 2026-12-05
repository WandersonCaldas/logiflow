using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Cadastros;

/// <summary>
/// Mapeamento EF do PK-03. Chamado por AppDbContext.OnModelCreating (bloco PK-03). FKs compostas por tenant (e cliente
/// ou filial quando a associação pertence ao mesmo escopo); FKs diferíveis de padrões ficam na migration PK03Cadastros.
/// </summary>
public static class CadastrosModel
{
    public static void Configure(ModelBuilder b)
    {
        // ---------------------------------------------------------- M04 · complementos de org.client
        b.Entity<Client>(e =>
        {
            e.Property(x => x.BillingEmail).HasMaxLength(254);
            e.Property(x => x.BillingTrigger).HasMaxLength(20);
            e.OwnsOne(x => x.BillingAddress, a => a.ToJson());
            e.ToTable(t => t.HasCheckConstraint("ck_client_billing_trigger",
                "billing_trigger IS NULL OR billing_trigger IN ('accept','completion')"));
            e.HasIndex(x => new { x.TenantId, x.Active, x.Code });
        });

        b.Entity<Calendar>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Code, x.Revision }).IsUnique();
        });

        b.Entity<SettingsVersion>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Revision }).IsUnique();
        });

        // ---------------------------------------------------------- M04 · agenda
        b.Entity<Recipient>(e =>
        {
            e.ToTable("recipient", "org");
            e.HasAlternateKey(x => new { x.TenantId, x.ClientId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.ExternalRef }).IsUnique().HasFilter("external_ref IS NOT NULL");
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.CreatedAt, x.Id });
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.ExternalRef).HasMaxLength(40);
            e.Property(x => x.Phone).HasMaxLength(16);
            e.Property(x => x.Email).HasMaxLength(254);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<RecipientAddress>(e =>
        {
            e.ToTable("recipient_address", "org");
            e.HasAlternateKey(x => new { x.TenantId, x.ClientId, x.RecipientId, x.Id });
            e.Property(x => x.Label).HasMaxLength(200);
            e.OwnsOne(x => x.Address, a => a.ToJson());
            e.HasOne<Recipient>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId, x.RecipientId })
                .HasPrincipalKey(p => new { p.TenantId, p.ClientId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        // ---------------------------------------------------------- M05 · frota
        b.Entity<Courier>(e =>
        {
            e.ToTable("courier", "org");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(16);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CourierBranch>(e =>
        {
            e.ToTable("courier_branch", "org");
            e.HasKey(x => new { x.TenantId, x.CourierId, x.BranchId });
            e.HasIndex(x => new { x.TenantId, x.BranchId });
            e.HasOne<Courier>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourierId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Vehicle>(e =>
        {
            e.ToTable("vehicle", "org");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.TenantId, x.BranchId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Plate }).IsUnique().HasFilter("plate IS NOT NULL");
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.Active });
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Plate).HasMaxLength(7);
            e.Property(x => x.Kg).HasPrecision(18, 3);
            e.Property(x => x.CubicM).HasPrecision(18, 6);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_vehicle_capacity", "kg > 0 AND cubic_m > 0 AND packages > 0");
                t.HasCheckConstraint("ck_vehicle_kind", "kind IN ('walking','bicycle','motorcycle','car','van','truck')");
            });
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Availability>(e =>
        {
            e.ToTable("availability", "org");
            e.HasIndex(x => new { x.TenantId, x.CourierId, x.StartAt });
            e.HasIndex(x => new { x.TenantId, x.VehicleId, x.StartAt });
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.StartAt });
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_availability_one_resource", "(courier_id IS NULL) <> (vehicle_id IS NULL)");
                t.HasCheckConstraint("ck_availability_interval", "end_at > start_at");
                t.HasCheckConstraint("ck_availability_kind", "kind IN ('available','blocked')");
            });
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Courier>().WithMany().HasForeignKey(x => new { x.TenantId, x.CourierId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            // Veículo pertence à mesma filial da janela.
            e.HasOne<Vehicle>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId, x.VehicleId })
                .HasPrincipalKey(p => new { p.TenantId, p.BranchId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        // ---------------------------------------------------------- M06 · cobertura e serviços
        b.Entity<Area>(e =>
        {
            e.ToTable("area", "org");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.FirstCep, x.LastCep });
            e.Property(x => x.Uf).HasMaxLength(2);
            e.Property(x => x.Municipality).HasMaxLength(200);
            e.Property(x => x.FirstCep).HasMaxLength(8);
            e.Property(x => x.LastCep).HasMaxLength(8);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_area_range", "first_cep <= last_cep");
                t.HasCheckConstraint("ck_area_cep", "first_cep ~ '^[0-9]{8}$' AND last_cep ~ '^[0-9]{8}$'");
            });
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ServiceVersion>(e =>
        {
            e.ToTable("service_version", "org");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Code, x.Revision }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Code, x.EffectiveAt }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.MaxVolumeKg).HasPrecision(18, 3);
            e.Property(x => x.MaxShipmentKg).HasPrecision(18, 3);
            e.Property(x => x.MaxCubicM).HasPrecision(18, 6);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_service_version_kind", "kind IN ('pickup','delivery','both')");
                t.HasCheckConstraint("ck_service_version_limits",
                    "max_volume_kg > 0 AND max_shipment_kg >= max_volume_kg AND max_cubic_m > 0 AND max_volumes > 0 AND max_attempts > 0 AND revision > 0");
            });
            e.HasOne<SlaPolicy>().WithMany().HasForeignKey(x => new { x.TenantId, x.SlaPolicyId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        // ---------------------------------------------------------- M25 · motivos
        b.Entity<Reason>(e =>
        {
            e.ToTable("reason", "cfg");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Category).HasMaxLength(20);
            e.Property(x => x.Label).HasMaxLength(200);
            e.Property(x => x.PublicLabel).HasMaxLength(200);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_reason_category", "category IN ('delivery','pickup','return','sla','custody')");
                t.HasCheckConstraint("ck_reason_severity", "severity BETWEEN 1 AND 5");
            });
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ReasonHistory>(e =>
        {
            e.ToTable("reason_history", "cfg");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TenantId, x.Code, x.Revision }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.ReasonId, x.Revision });
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Category).HasMaxLength(20);
            e.Property(x => x.Label).HasMaxLength(200);
            e.Property(x => x.PublicLabel).HasMaxLength(200);
            e.Property(x => x.ChangeReason).HasMaxLength(1000);
            e.HasOne<Reason>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReasonId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        // ---------------------------------------------------------- M20 · política de SLA (persistência PK-03)
        b.Entity<SlaPolicy>(e =>
        {
            e.ToTable("policy", "sla");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Code, x.Revision }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Code, x.EffectiveAt }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Mode).HasMaxLength(20);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_policy_mode", "mode IN ('business','elapsed')");
                t.HasCheckConstraint("ck_policy_minutes", "minutes > 0 AND alert_minutes >= 0 AND alert_minutes < minutes AND revision > 0");
            });
            e.HasOne<Calendar>().WithMany().HasForeignKey(x => new { x.TenantId, x.CalendarId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
