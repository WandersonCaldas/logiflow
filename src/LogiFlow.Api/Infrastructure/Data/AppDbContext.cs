using LogiFlow.Api.Modules.Acesso.Data;
using LogiFlow.Api.Modules.Auditoria.Data;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Infrastructure.Data;

/// <summary>
/// DbContext único com configuração por schema. Escopo de linhas é imposto pelo PostgreSQL (RLS, ver Sql/security.sql)
/// a partir das variáveis de contexto definidas por <see cref="DbScope"/>; consultas também filtram explicitamente.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, TimeProvider clock)
    : DbContext(options)
{
    /// <summary>Vínculo do ator corrente para created_by/updated_by (definido pelo escopo da requisição/job).</summary>
    public Guid? ActorMembershipId { get; set; }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Depot> Depots => Set<Depot>();
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<ClientBranch> ClientBranches => Set<ClientBranch>();
    public DbSet<Calendar> Calendars => Set<Calendar>();
    public DbSet<SettingsVersion> SettingsVersions => Set<SettingsVersion>();

    public DbSet<UserAccount> Accounts => Set<UserAccount>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<MembershipBranch> MembershipBranches => Set<MembershipBranch>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Challenge> Challenges => Set<Challenge>();

    public DbSet<IdempotencyRecord> Idempotency => Set<IdempotencyRecord>();
    public DbSet<BusinessSequence> BusinessSequences => Set<BusinessSequence>();
    public DbSet<SecurityEvent> SecurityEvents => Set<SecurityEvent>();
    public DbSet<EventReceipt> EventReceipts => Set<EventReceipt>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<JobItem> JobItems => Set<JobItem>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();
    public DbSet<NotificationDelivery> NotificationDeliveries => Set<NotificationDelivery>();
    public DbSet<FileAsset> Files => Set<FileAsset>();
    public DbSet<AuditEntry> Audit => Set<AuditEntry>();

    // ---- PK-03 · cadastros, frota, cobertura, serviços, motivos e política de SLA
    public DbSet<Modules.Cadastros.Recipient> Recipients => Set<Modules.Cadastros.Recipient>();
    public DbSet<Modules.Cadastros.RecipientAddress> RecipientAddresses => Set<Modules.Cadastros.RecipientAddress>();
    public DbSet<Modules.Cadastros.Courier> Couriers => Set<Modules.Cadastros.Courier>();
    public DbSet<Modules.Cadastros.CourierBranch> CourierBranches => Set<Modules.Cadastros.CourierBranch>();
    public DbSet<Modules.Cadastros.Vehicle> Vehicles => Set<Modules.Cadastros.Vehicle>();
    public DbSet<Modules.Cadastros.Availability> Availabilities => Set<Modules.Cadastros.Availability>();
    public DbSet<Modules.Cadastros.Area> Areas => Set<Modules.Cadastros.Area>();
    public DbSet<Modules.Cadastros.ServiceVersion> ServiceVersions => Set<Modules.Cadastros.ServiceVersion>();
    public DbSet<Modules.Cadastros.Reason> Reasons => Set<Modules.Cadastros.Reason>();
    public DbSet<Modules.Cadastros.ReasonHistory> ReasonHistory => Set<Modules.Cadastros.ReasonHistory>();
    public DbSet<Modules.Cadastros.SlaPolicy> SlaPolicies => Set<Modules.Cadastros.SlaPolicy>();
    // PK-12 · M24 (privacidade e retenção)
    public DbSet<PrivacyCase> PrivacyCases => Set<PrivacyCase>();
    public DbSet<PrivacyAction> PrivacyActions => Set<PrivacyAction>();
    public DbSet<LegalHold> LegalHolds => Set<LegalHold>();
    // ---- PK-05 · M07 (tarifas, cotações, snapshots e ajustes)
    public DbSet<Modules.Tarifas.Tariff> Tariffs => Set<Modules.Tarifas.Tariff>();
    public DbSet<Modules.Tarifas.Quote> Quotes => Set<Modules.Tarifas.Quote>();
    public DbSet<Modules.Tarifas.QuoteSnapshot> QuoteSnapshots => Set<Modules.Tarifas.QuoteSnapshot>();
    public DbSet<Modules.Tarifas.PriceAdjustment> PriceAdjustments => Set<Modules.Tarifas.PriceAdjustment>();
    // ---- PK-04 · M09/M10/M11 (coletas, encomendas, rastreamento, documentos), custódia mínima, reserva de frota e relógio de SLA
    public DbSet<Modules.Operacao.Shipment> Shipments => Set<Modules.Operacao.Shipment>();
    public DbSet<Modules.Operacao.Volume> Volumes => Set<Modules.Operacao.Volume>();
    public DbSet<Modules.Operacao.ShipmentEvent> ShipmentEvents => Set<Modules.Operacao.ShipmentEvent>();
    public DbSet<Modules.Operacao.VolumeBranchAccess> VolumeBranchAccess => Set<Modules.Operacao.VolumeBranchAccess>();
    public DbSet<Modules.Operacao.Movement> Movements => Set<Modules.Operacao.Movement>();
    public DbSet<Modules.Operacao.Pickup> Pickups => Set<Modules.Operacao.Pickup>();
    public DbSet<Modules.Operacao.PickupShipment> PickupShipments => Set<Modules.Operacao.PickupShipment>();
    public DbSet<Modules.Operacao.PickupEvent> PickupEvents => Set<Modules.Operacao.PickupEvent>();
    public DbSet<Modules.Operacao.RouteReservation> RouteReservations => Set<Modules.Operacao.RouteReservation>();
    public DbSet<Modules.Operacao.SlaClock> SlaClocks => Set<Modules.Operacao.SlaClock>();
    public DbSet<Modules.Operacao.OperationalDocument> OperationalDocuments => Set<Modules.Operacao.OperationalDocument>();
    // ---- PK-06 · M08 (importação, validação e lotes)
    public DbSet<Modules.Importacoes.ImportBatch> ImportBatches => Set<Modules.Importacoes.ImportBatch>();
    public DbSet<Modules.Importacoes.ImportRow> ImportRows => Set<Modules.Importacoes.ImportRow>();
    // ---- PK-08 · M14/M15 (rotas, paradas, roteirizações e romaneios)
    public DbSet<Modules.Roteirizacao.Route> Routes => Set<Modules.Roteirizacao.Route>();
    public DbSet<Modules.Roteirizacao.Stop> Stops => Set<Modules.Roteirizacao.Stop>();
    public DbSet<Modules.Roteirizacao.StopVolume> StopVolumes => Set<Modules.Roteirizacao.StopVolume>();
    public DbSet<Modules.Roteirizacao.Optimization> Optimizations => Set<Modules.Roteirizacao.Optimization>();
    public DbSet<Modules.Roteirizacao.Manifest> Manifests => Set<Modules.Roteirizacao.Manifest>();
    public DbSet<Modules.Roteirizacao.ManifestRevision> ManifestRevisions => Set<Modules.Roteirizacao.ManifestRevision>();
    // ---- PK-07 · M12 (conciliação física) e M13 (expedição e transferências)
    public DbSet<Modules.Custodia.Reconciliation> Reconciliations => Set<Modules.Custodia.Reconciliation>();
    public DbSet<Modules.Custodia.ReconciliationItem> ReconciliationItems => Set<Modules.Custodia.ReconciliationItem>();
    public DbSet<Modules.Custodia.Dispatch> Dispatches => Set<Modules.Custodia.Dispatch>();
    public DbSet<Modules.Custodia.Transfer> Transfers => Set<Modules.Custodia.Transfer>();
    public DbSet<Modules.Custodia.TransferVolume> TransferVolumes => Set<Modules.Custodia.TransferVolume>();
    // ---- PK-09 · M16/M17/M18/M19 (entregas, ocorrências, comprovantes e reversa)
    public DbSet<Modules.Entregas.DeliveryAttempt> DeliveryAttempts => Set<Modules.Entregas.DeliveryAttempt>();
    public DbSet<Modules.Entregas.AttemptVolume> AttemptVolumes => Set<Modules.Entregas.AttemptVolume>();
    public DbSet<Modules.Entregas.Incident> Incidents => Set<Modules.Entregas.Incident>();
    public DbSet<Modules.Entregas.AddressCorrection> AddressCorrections => Set<Modules.Entregas.AddressCorrection>();
    public DbSet<Modules.Entregas.Proof> Proofs => Set<Modules.Entregas.Proof>();
    public DbSet<Modules.Entregas.ProofFile> ProofFiles => Set<Modules.Entregas.ProofFile>();
    public DbSet<Modules.Entregas.ReverseCase> ReverseCases => Set<Modules.Entregas.ReverseCase>();
    public DbSet<Modules.Entregas.ReverseVolume> ReverseVolumes => Set<Modules.Entregas.ReverseVolume>();
    // ---- PK-11 · M20 (pausas de SLA)
    public DbSet<Modules.Indicadores.SlaPause> SlaPauses => Set<Modules.Indicadores.SlaPause>();
    // ---- PK-10 · M21 (encargos, faturas, livro) e M22 (políticas, comissões, acertos)
    public DbSet<Modules.Financeiro.Charge> Charges => Set<Modules.Financeiro.Charge>();
    public DbSet<Modules.Financeiro.Invoice> Invoices => Set<Modules.Financeiro.Invoice>();
    public DbSet<Modules.Financeiro.InvoiceItem> InvoiceItems => Set<Modules.Financeiro.InvoiceItem>();
    public DbSet<Modules.Financeiro.LedgerEntry> Ledger => Set<Modules.Financeiro.LedgerEntry>();
    public DbSet<Modules.Financeiro.CommissionPolicy> CommissionPolicies => Set<Modules.Financeiro.CommissionPolicy>();
    public DbSet<Modules.Financeiro.Commission> Commissions => Set<Modules.Financeiro.Commission>();
    public DbSet<Modules.Financeiro.Settlement> Settlements => Set<Modules.Financeiro.Settlement>();
    public DbSet<Modules.Financeiro.SettlementItem> SettlementItems => Set<Modules.Financeiro.SettlementItem>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasPostgresExtension("btree_gist");
        b.HasPostgresExtension("unaccent");

        ConfigureOrg(b);
        ConfigureIam(b);
        ConfigureSys(b);
        Modules.Cadastros.CadastrosModel.Configure(b); // PK-03
        ConfigureAuditoria(b); // PK-12
        Modules.Tarifas.TarifasModel.Configure(b); // PK-05
        Modules.Operacao.OperacaoModel.Configure(b); // PK-04
        Modules.Importacoes.ImportacoesModel.Configure(b); // PK-06
        Modules.Roteirizacao.RoutingModel.Configure(b); // PK-08
        Modules.Custodia.CustodiaModel.Configure(b); // PK-07
        Modules.Entregas.EntregasModel.Configure(b); // PK-09
        Modules.Indicadores.IndicadoresModel.Configure(b); // PK-11
        Modules.Financeiro.FinanceiroModel.Configure(b); // PK-10

        // Metadados comuns: versão como token de concorrência.
        foreach (var et in b.Model.GetEntityTypes().Where(t => typeof(Entity).IsAssignableFrom(t.ClrType) && !t.IsOwned()))
        {
            b.Entity(et.ClrType).Property(nameof(Entity.Version)).IsConcurrencyToken();
        }
    }

    private static void ConfigureOrg(ModelBuilder b)
    {
        b.Entity<Tenant>(e =>
        {
            e.ToTable("tenant", "org");
            e.HasIndex(x => x.Slug).IsUnique();
            e.Property(x => x.Slug).HasMaxLength(40);
            e.Property(x => x.LegalName).HasMaxLength(200);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.TaxId).HasMaxLength(20);
            e.Property(x => x.Locale).HasMaxLength(10);
        });

        b.Entity<Calendar>(e =>
        {
            e.ToTable("calendar", "cfg");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Code, x.EffectiveAt }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.OwnsMany(x => x.Weekdays, w => { w.ToJson(); w.OwnsMany(d => d.Windows); });
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SettingsVersion>(e =>
        {
            e.ToTable("settings_version", "cfg");
            e.Property(x => x.SettingsJson).HasColumnType("jsonb").HasColumnName("settings");
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.HasIndex(x => new { x.TenantId, x.EffectiveAt }).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Branch>(e =>
        {
            e.ToTable("branch", "org");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Timezone).HasMaxLength(64);
            e.OwnsOne(x => x.Address, a => a.ToJson());
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Calendar>().WithMany().HasForeignKey(x => new { x.TenantId, x.CalendarId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Depot>(e =>
        {
            e.ToTable("depot", "org");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.TenantId, x.BranchId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.SortingLabel).HasMaxLength(200);
            e.OwnsOne(x => x.Address, a => a.ToJson());
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Client>(e =>
        {
            e.ToTable("client", "org");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.TaxId).HasMaxLength(20);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.DefaultBranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ClientBranch>(e =>
        {
            e.ToTable("client_branch", "org");
            e.HasKey(x => new { x.TenantId, x.ClientId, x.BranchId });
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureIam(ModelBuilder b)
    {
        b.Entity<UserAccount>(e =>
        {
            e.ToTable("user_account", "iam");
            e.HasIndex(x => x.EmailNorm).IsUnique();
            e.Property(x => x.EmailNorm).HasMaxLength(254);
            e.Property(x => x.Name).HasMaxLength(200);
        });

        b.Entity<Role>(e =>
        {
            e.ToTable("role", "iam");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Realm, x.ClientId, x.NameNorm }).IsUnique().AreNullsDistinct(false);
            e.HasIndex(x => new { x.TenantId, x.BaseCode }).IsUnique().HasFilter("base_code IS NOT NULL");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.NameNorm).HasMaxLength(200);
            e.Property(x => x.Realm).HasMaxLength(10);
            e.Property(x => x.BaseCode).HasMaxLength(4);
            e.ToTable(t => t.HasCheckConstraint("ck_role_realm", "realm IN ('admin','client')"));
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Membership>(e =>
        {
            e.ToTable("membership", "iam");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.AccountId, x.ClientId }).IsUnique().AreNullsDistinct(false);
            e.HasIndex(x => x.AccountId);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Role>().WithMany().HasForeignKey(x => new { x.TenantId, x.RoleId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<MembershipBranch>(e =>
        {
            e.ToTable("membership_branch", "iam");
            e.HasKey(x => new { x.TenantId, x.MembershipId, x.BranchId });
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.MembershipId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.BranchId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Session>(e =>
        {
            e.ToTable("session", "iam");
            e.HasIndex(x => x.RefreshHash).IsUnique();
            e.HasIndex(x => x.FamilyId);
            e.HasIndex(x => new { x.AccountId, x.RevokedAt });
            e.Property(x => x.RefreshHash).HasMaxLength(64);
            e.Property(x => x.PreviousRefreshHash).HasMaxLength(64);
            e.Property(x => x.Stage).HasMaxLength(20);
            e.Property(x => x.RevokeReason).HasMaxLength(1000);
            e.Property(x => x.UserAgentLabel).HasMaxLength(200);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => x.MembershipId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Challenge>(e =>
        {
            e.ToTable("challenge", "iam");
            e.HasIndex(x => new { x.Kind, x.TokenHash }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.Kind, x.CreatedAt });
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.EmailNorm).HasMaxLength(254);
            e.Property(x => x.Delivery).HasMaxLength(10);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.RevokeReason).HasMaxLength(1000);
            e.ToTable(t => t.HasCheckConstraint("ck_challenge_kind", "kind IN ('invite','reset','mfa')"));
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Role>().WithMany().HasForeignKey(x => new { x.TenantId, x.RoleId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureSys(ModelBuilder b)
    {
        b.Entity<IdempotencyRecord>(e =>
        {
            e.ToTable("idempotency", "sys");
            e.HasIndex(x => new { x.TenantId, x.ActorId, x.Action, x.Key }).IsUnique();
            e.HasIndex(x => x.ExpiresAt);
            e.Property(x => x.Action).HasMaxLength(100);
            e.Property(x => x.RequestHash).HasMaxLength(64);
            e.Property(x => x.ResultRef).HasMaxLength(200);
        });

        b.Entity<BusinessSequence>(e =>
        {
            e.ToTable("business_sequence", "sys");
            e.HasKey(x => new { x.TenantId, x.BranchId, x.DocumentKind, x.Year });
            e.Property(x => x.DocumentKind).HasMaxLength(40);
        });

        b.Entity<SecurityEvent>(e =>
        {
            e.ToTable("security_event", "sys");
            e.HasIndex(x => x.OccurredAt);
            e.Property(x => x.EventType).HasMaxLength(60);
            e.Property(x => x.AccountKey).HasMaxLength(64);
            e.Property(x => x.CorrelationId).HasMaxLength(100);
            e.Property(x => x.Outcome).HasMaxLength(30);
        });

        b.Entity<EventReceipt>(e =>
        {
            e.ToTable("event_receipt", "sys");
            e.HasIndex(x => new { x.TenantId, x.Consumer, x.EventId }).IsUnique();
            e.Property(x => x.Consumer).HasMaxLength(60);
        });

        b.Entity<OutboxMessage>(e =>
        {
            e.ToTable("outbox", "sys");
            e.HasIndex(x => new { x.State, x.AvailableAt });
            e.Property(x => x.PayloadJson).HasColumnType("jsonb").HasColumnName("payload");
            e.Property(x => x.EventType).HasMaxLength(100);
            e.Property(x => x.AggregateType).HasMaxLength(60);
            e.Property(x => x.State).HasMaxLength(20);
            e.Property(x => x.CorrelationId).HasMaxLength(100);
            e.Property(x => x.LastError).HasMaxLength(1000);
        });

        b.Entity<Job>(e =>
        {
            e.ToTable("job", "sys");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.Status, x.AvailableAt });
            e.HasIndex(x => new { x.TenantId, x.RequesterId, x.CreatedAt });
            e.Property(x => x.ScopeSnapshotJson).HasColumnType("jsonb").HasColumnName("scope_snapshot");
            e.Property(x => x.PayloadJson).HasColumnType("jsonb").HasColumnName("payload");
            e.Property(x => x.Kind).HasMaxLength(60);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.FailureCode).HasMaxLength(60);
            e.Property(x => x.CorrelationId).HasMaxLength(100);
            e.ToTable(t => t.HasCheckConstraint("ck_job_status",
                "status IN ('queued','running','completed','partial','failed','canceled','expired')"));
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.RequesterId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileAsset>().WithMany().HasForeignKey(x => new { x.TenantId, x.ResultFileId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_job_file_asset_tenant_id_result_file_id");
        });

        b.Entity<JobItem>(e =>
        {
            e.ToTable("job_item", "sys");
            e.HasIndex(x => new { x.JobId, x.ItemKey }).IsUnique();
            e.Property(x => x.ItemKey).HasMaxLength(100);
            e.Property(x => x.State).HasMaxLength(20);
            e.Property(x => x.FailedCode).HasMaxLength(60);
            e.Property(x => x.ResultJson).HasColumnType("jsonb").HasColumnName("result");
            e.HasOne<Job>().WithMany().HasForeignKey(x => new { x.TenantId, x.JobId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Notification>(e =>
        {
            e.ToTable("notification", "sys");
            e.HasIndex(x => new { x.MemberId, x.EventId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.MemberId, x.DeliveredAt });
            e.Property(x => x.Category).HasMaxLength(60);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Body).HasMaxLength(1000);
            e.Property(x => x.ResourceType).HasMaxLength(60);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.MemberId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<NotificationPreference>(e =>
        {
            e.ToTable("notification_preference", "sys");
            e.HasIndex(x => x.MemberId).IsUnique();
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.MemberId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<NotificationDelivery>(e =>
        {
            e.ToTable("notification_delivery", "sys");
            e.HasIndex(x => new { x.TenantId, x.EventId, x.Channel, x.RecipientKey }).IsUnique();
            e.HasIndex(x => new { x.State, x.RetryAt });
            e.Property(x => x.RecipientKey).HasMaxLength(100);
            e.Property(x => x.Channel).HasMaxLength(10);
            e.Property(x => x.State).HasMaxLength(20);
        });

        b.Entity<FileAsset>(e =>
        {
            e.ToTable("file_asset", "io");
            e.HasAlternateKey(x => new { x.TenantId, x.Id }).HasName("ak_file_asset_tenant_id_id");
            e.HasIndex(x => x.ObjectKey).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.OwnerType, x.OwnerId });
            e.Property(x => x.Purpose).HasMaxLength(40);
            e.Property(x => x.OwnerType).HasMaxLength(60);
            e.Property(x => x.ObjectKey).HasMaxLength(300);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.Mime).HasMaxLength(100);
            e.Property(x => x.SafeName).HasMaxLength(200);
            e.Property(x => x.State).HasMaxLength(20);
            e.Property(x => x.RejectReason).HasMaxLength(200);
            e.Property(x => x.CorrelationId).HasMaxLength(100);
            e.HasIndex(x => new { x.State, x.ScanAfter });
            e.HasIndex(x => new { x.TenantId, x.UploaderId, x.CreatedAt });
            e.ToTable(t => t.HasCheckConstraint("ck_file_state",
                "state IN ('quarantined','clean','rejected','expired','removed')"));
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.UploaderId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AuditEntry>(e =>
        {
            e.ToTable("entry", "audit");
            e.HasIndex(x => new { x.TenantId, x.OccurredAt });
            e.HasIndex(x => new { x.TenantId, x.ResourceType, x.ResourceId });
            e.Property(x => x.ServiceActor).HasMaxLength(60);
            e.Property(x => x.ResourceType).HasMaxLength(60);
            e.Property(x => x.Action).HasMaxLength(100);
            e.Property(x => x.Outcome).HasMaxLength(20);
            e.Property(x => x.CorrelationId).HasMaxLength(100);
            e.Property(x => x.RequestId).HasMaxLength(100);
            e.Property(x => x.ChangesJson).HasColumnType("jsonb").HasColumnName("changes");
            e.Property(x => x.Reason).HasMaxLength(1000);
        });
    }

    // ------------------------------------------------------------------ PK-12 · M24 (privacidade e retenção)
    private static void ConfigureAuditoria(ModelBuilder b)
    {
        b.Entity<AuditEntry>(e =>
        {
            // Filtros da leitura da trilha (EP-24-01): ação, correlação e filial no período.
            e.HasIndex(x => new { x.TenantId, x.Action, x.OccurredAt });
            e.HasIndex(x => new { x.TenantId, x.CorrelationId });
            e.HasIndex(x => new { x.TenantId, x.BranchId, x.OccurredAt });
        });

        b.Entity<PrivacyCase>(e =>
        {
            e.ToTable("privacy_case", "audit");
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Protocol }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Status, x.DueDate });
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.ReceivedAt });
            e.Property(x => x.Protocol).HasMaxLength(30);
            e.Property(x => x.CaseType).HasMaxLength(20);
            e.Property(x => x.SubjectRef).HasMaxLength(2000);
            e.Property(x => x.SubjectHint).HasMaxLength(80);
            e.Property(x => x.Channel).HasMaxLength(60);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Proposal).HasMaxLength(1000);
            e.Property(x => x.ProtectedNotes).HasMaxLength(8000);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_privacy_case_type", "case_type IN ('access','correction','portability','block','elimination')");
                t.HasCheckConstraint("ck_privacy_case_status",
                    "status IN ('received','verified','in-analysis','approved','denied','executed','responded','closed')");
            });
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReviewerId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_privacy_case_membership_reviewer");
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProposerId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_privacy_case_membership_proposer");
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ApproverId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_privacy_case_membership_approver");
        });

        b.Entity<PrivacyAction>(e =>
        {
            e.ToTable("privacy_action", "audit");
            e.HasIndex(x => new { x.TenantId, x.CaseId, x.OccurredAt });
            e.Property(x => x.Action).HasMaxLength(20);
            e.Property(x => x.FromStatus).HasMaxLength(20);
            e.Property(x => x.ToStatus).HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.EvidenceRef).HasMaxLength(2000);
            e.Property(x => x.EvidenceHint).HasMaxLength(80);
            e.Property(x => x.Resolution).HasMaxLength(1000);
            e.HasOne<PrivacyCase>().WithMany().HasForeignKey(x => new { x.TenantId, x.CaseId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<LegalHold>(e =>
        {
            e.ToTable("legal_hold", "audit");
            e.HasIndex(x => new { x.TenantId, x.Active, x.ClientId });
            e.HasIndex(x => new { x.TenantId, x.CaseId });
            e.Property(x => x.Category).HasMaxLength(60);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.ReleaseReason).HasMaxLength(1000);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Client>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClientId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PrivacyCase>().WithMany().HasForeignKey(x => new { x.TenantId, x.CaseId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Stamp();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        Stamp();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    private void Stamp()
    {
        var now = clock.GetUtcNow();
        var who = ActorMembershipId;
        foreach (var entry in ChangeTracker.Entries<Entity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    if (entry.Entity.Id == Guid.Empty) entry.Entity.Id = Guid.CreateVersion7();
                    entry.Entity.CreatedAt = now;
                    entry.Entity.UpdatedAt = now;
                    entry.Entity.Version = 1;
                    entry.Entity.CreatedBy ??= who;
                    entry.Entity.UpdatedBy ??= who;
                    break;
                case EntityState.Modified:
                    entry.Entity.UpdatedAt = now;
                    entry.Entity.UpdatedBy = who ?? entry.Entity.UpdatedBy;
                    entry.Entity.Version = entry.OriginalValues.GetValue<long>(nameof(Entity.Version)) + 1;
                    break;
            }
        }
    }
}
