using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Custodia;
using LogiFlow.Api.Modules.Entregas;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>
/// sla.pause — escopo T/B/C (herdado do relógio). Intervalo [startsAt, endsAt) com motivo permitido pela política fixada
/// no relógio e ator supervisor. Uma pausa aberta por relógio (UQ parcial) e intervalos sem sobreposição (exclusion
/// constraint). Retomada e novo prazo efetivo gravados no mesmo commit.
/// </summary>
public sealed class SlaPause : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid ClockId { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset? EndsAt { get; set; }
    public string ReasonCode { get; set; } = "";
    /// <summary>Rótulo do motivo (M25) fixado na pausa.</summary>
    public string ReasonLabel { get; set; } = "";
    public Guid ActorId { get; set; }
    public string Reason { get; set; } = "";
    public Guid? ResumedBy { get; set; }
    public string? ResumeReason { get; set; }
    /// <summary>Minutos elegíveis congelados (preenchido no encerramento).</summary>
    public int? FrozenMinutes { get; set; }
}

/// <summary>
/// Modelo do PK-11: sla.pause, colunas de medição em sla.clock e índices analíticos sobre as tabelas operacionais
/// (cortes por data com tenant à frente, para os relatórios e painéis com recorte por fuso da filial).
/// <para>
/// Estratégia de desempenho (RNF-09): painéis, relatórios e exportações consultam as tabelas operacionais ao vivo pelos
/// índices abaixo, sob RLS da unidade de trabalho. Visões materializadas não foram usadas porque o PostgreSQL não aplica
/// RLS a elas (o recorte tenant/filial/cliente teria de ser reimplementado fora do banco) e porque o painel precisa ser
/// coerente com o relatório no mesmo instante (TE-20-02). Exportações percorrem o resultado em lotes por chave
/// (instante, id) — sem OFFSET — e o limite de 100 mil linhas é checado no pedido e no job (NT-09 medido nos testes).
/// Se o volume crescer, agregados incrementais por dia/filial podem ser introduzidos como tabelas com RLS próprias.
/// </para>
/// </summary>
public static class IndicadoresModel
{
    /// <summary>
    /// SQL da migration PK11Indicadores além do modelo EF: intervalos de pausa sem sobreposição por relógio (RN-20-02) e
    /// limiar de risco dos relógios anteriores ao PK-11 (conservador: no próprio prazo efetivo).
    /// </summary>
    public const string UpSql = """
        ALTER TABLE sla.pause ADD CONSTRAINT ex_pause_overlap
          EXCLUDE USING gist (tenant_id WITH =, clock_id WITH =, tstzrange(starts_at, coalesce(ends_at, 'infinity'::timestamptz), '[)') WITH &&);
        UPDATE sla.clock SET risk_at = effective_due_at WHERE risk_at IS NULL;
        """;

    public const string DownSql = "ALTER TABLE sla.pause DROP CONSTRAINT IF EXISTS ex_pause_overlap;";

    public static void Configure(ModelBuilder b)
    {
        b.Entity<SlaPause>(e =>
        {
            e.ToTable("pause", "sla");
            e.HasIndex(x => new { x.TenantId, x.ClockId }).IsUnique().HasFilter("ends_at IS NULL").HasDatabaseName("ux_pause_open");
            e.HasIndex(x => new { x.TenantId, x.ClockId, x.StartsAt });
            e.Property(x => x.ReasonCode).HasMaxLength(40);
            e.Property(x => x.ReasonLabel).HasMaxLength(200);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.ResumeReason).HasMaxLength(500);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_pause_interval", "ends_at IS NULL OR ends_at >= starts_at");
                t.HasCheckConstraint("ck_pause_frozen", "frozen_minutes IS NULL OR frozen_minutes >= 0");
            });
            e.HasOne<SlaClock>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClockId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SlaClock>(e =>
        {
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.StartsAt }).HasDatabaseName("ix_clock_tenant_starts");
            e.HasIndex(x => new { x.TenantId, x.CompletedAt }).HasFilter("completed_at IS NOT NULL").HasDatabaseName("ix_clock_tenant_completed");
            e.HasIndex(x => new { x.TenantId, x.Status, x.RiskAt }).HasDatabaseName("ix_clock_tenant_status_risk");
            e.HasIndex(x => new { x.TenantId, x.ClientId, x.StartsAt }).HasDatabaseName("ix_clock_tenant_client_starts");
            e.ToTable(t => t.HasCheckConstraint("ck_clock_paused_minutes", "paused_minutes >= 0"));
        });

        // Índices analíticos (relatórios EP-20-09/11 e painéis EP-20-07/08).
        b.Entity<Pickup>().HasIndex(x => new { x.TenantId, x.WindowStart, x.Id }).HasDatabaseName("ix_pickup_tenant_window");
        b.Entity<Pickup>().HasIndex(x => new { x.TenantId, x.ClientId, x.WindowStart }).HasDatabaseName("ix_pickup_tenant_client_window");
        b.Entity<DeliveryAttempt>().HasIndex(x => new { x.TenantId, x.ShipmentId, x.OccurredAt }).HasDatabaseName("ix_delivery_attempt_shipment_occurred");
        b.Entity<DeliveryAttempt>().HasIndex(x => new { x.TenantId, x.OccurredAt }).HasDatabaseName("ix_delivery_attempt_tenant_occurred");
        b.Entity<Incident>().HasIndex(x => new { x.TenantId, x.OccurredAt }).HasDatabaseName("ix_incident_tenant_occurred");
        b.Entity<Incident>().HasIndex(x => new { x.TenantId, x.ClientId, x.OccurredAt }).HasDatabaseName("ix_incident_tenant_client_occurred");
        b.Entity<Volume>().HasIndex(x => new { x.TenantId, x.State, x.HolderBranchId }).HasDatabaseName("ix_volume_tenant_state_holder_branch");
        b.Entity<Volume>().HasIndex(x => new { x.TenantId, x.ClientId, x.State }).HasDatabaseName("ix_volume_tenant_client_state");
        b.Entity<ShipmentEvent>().HasIndex(x => new { x.TenantId, x.RecordedAt }).HasDatabaseName("ix_shipment_event_tenant_recorded");
        b.Entity<Shipment>().HasIndex(x => new { x.TenantId, x.CreatedAt }).HasDatabaseName("ix_shipment_tenant_created");
        b.Entity<Dispatch>().HasIndex(x => new { x.TenantId, x.Status }).HasDatabaseName("ix_dispatch_tenant_status");
    }
}
