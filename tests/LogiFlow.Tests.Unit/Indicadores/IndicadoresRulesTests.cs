using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Indicadores;

namespace LogiFlow.Tests.Unit.Indicadores;

/// <summary>Regras puras do PK-11: medição de SLA (TE-20-01, RN-20-01/02), recorte (RN-20-03), catálogo e exportação (RN-20-04).</summary>
public sealed class IndicadoresRulesTests
{
    private static readonly TimeZoneInfo Sp = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    private static CalendarSnapshot BusinessDays(params DateOnly[] holidays)
    {
        var week = Enumerable.Range(1, 5).ToDictionary(d => d, _ => (IReadOnlyList<LocalWindow>)[new LocalWindow(8 * 60, 18 * 60)]);
        return new CalendarSnapshot(Guid.NewGuid(), "UTIL", 1, week, holidays.ToHashSet());
    }

    private static DateTimeOffset Local(int y, int m, int d, int h, int min = 0) => new(y, m, d, h, min, 0, TimeSpan.FromHours(-3));

    // ------------------------------------------------------------------------------------------------ TE-20-01

    /// <summary>
    /// TE-20-01: calendário 08–18, 120 min úteis, aceite sexta 17h e segunda feriado → terça 09h. Pausa autorizada desloca
    /// o prazo efetivo e conserva o original.
    /// </summary>
    [Fact]
    public void TE_20_01_due_and_authorized_pause_shift_only_the_effective_due()
    {
        var cal = BusinessDays(new DateOnly(2026, 12, 7));
        var start = Local(2026, 12, 4, 17);
        var original = SlaMath.Add(start, 120, "business", cal, Sp);
        Assert.Equal(Local(2026, 12, 8, 9), original);
        Assert.Equal(BusinessCalendar.DueAt(start, 120, "business", cal, Sp), original); // mesmo cálculo do relógio do PK-04

        // Pausa sexta 17h30 → terça 08h30: elegível = 30 (sexta) + 30 (terça) = 60 min; segunda feriado não conta.
        var pause = (Local(2026, 12, 4, 17, 30), Local(2026, 12, 8, 8, 30));
        var effective = SlaMath.EffectiveDue(original, [pause], "business", cal, Sp, out var frozen);
        Assert.Equal(60, frozen);
        Assert.Equal(Local(2026, 12, 8, 10), effective);
        Assert.Equal(Local(2026, 12, 8, 9), original);

        // Pausa só fora do expediente não desloca o prazo (apenas tempo elegível congelado).
        var night = (Local(2026, 12, 4, 19), Local(2026, 12, 8, 7));
        Assert.Equal(original, SlaMath.EffectiveDue(original, [night], "business", cal, Sp, out var none));
        Assert.Equal(0, none);
    }

    [Fact]
    public void Elapsed_mode_counts_every_minute_and_multiple_pauses_accumulate()
    {
        var cal = BusinessDays();
        var start = Local(2026, 12, 4, 17);
        var original = SlaMath.Add(start, 120, "elapsed", cal, Sp);
        Assert.Equal(Local(2026, 12, 4, 19), original);
        var effective = SlaMath.EffectiveDue(original,
            [(Local(2026, 12, 4, 17, 10), Local(2026, 12, 4, 17, 40)), (Local(2026, 12, 4, 18), Local(2026, 12, 4, 18, 15))], "elapsed", cal, Sp, out var frozen);
        Assert.Equal(45, frozen);
        Assert.Equal(Local(2026, 12, 4, 19, 45), effective);
    }

    [Fact]
    public void Eligible_minutes_intersect_local_windows_and_skip_holidays()
    {
        var cal = BusinessDays(new DateOnly(2026, 12, 7));
        Assert.Equal(120, SlaMath.Eligible(Local(2026, 12, 4, 17), Local(2026, 12, 8, 9), "business", cal, Sp)); // 17–18 sexta + 08–09 terça
        Assert.Equal(0, SlaMath.Eligible(Local(2026, 12, 5, 9), Local(2026, 12, 7, 17), "business", cal, Sp)); // sábado, domingo e feriado
        Assert.Equal(0, SlaMath.Eligible(Local(2026, 12, 8, 10), Local(2026, 12, 8, 9), "business", cal, Sp));
    }

    [Fact]
    public void Risk_threshold_walks_back_alert_minutes_within_windows_and_never_before_start()
    {
        var cal = BusinessDays(new DateOnly(2026, 12, 7));
        // Prazo terça 09h, alerta de 120 min úteis: 60 min na terça (08–09) + 60 min na sexta (17–18) → sexta 17h.
        var due = Local(2026, 12, 8, 9);
        Assert.Equal(Local(2026, 12, 4, 17), SlaMath.RiskAt(Local(2026, 12, 3, 9), due, 120, "business", cal, Sp));
        // Início posterior ao limiar: nasce em risco (limiar = início).
        Assert.Equal(Local(2026, 12, 4, 17, 30), SlaMath.RiskAt(Local(2026, 12, 4, 17, 30), due, 120, "business", cal, Sp));
        Assert.Equal(Local(2026, 12, 4, 18).AddMinutes(-30), SlaMath.RiskAt(Local(2026, 12, 4, 8), Local(2026, 12, 4, 18), 30, "elapsed", cal, Sp));
        Assert.Equal(due, SlaMath.RiskAt(Local(2026, 12, 3, 9), due, 0, "business", cal, Sp));
    }

    [Fact]
    public void Remaining_is_negative_when_overdue_and_counts_business_minutes()
    {
        var cal = BusinessDays();
        var due = Local(2026, 12, 8, 9);
        Assert.Equal(60, SlaMath.Remaining(Local(2026, 12, 8, 8), due, "business", cal, Sp));
        Assert.Equal(-30, SlaMath.Remaining(Local(2026, 12, 8, 9, 30), due, "business", cal, Sp));
        Assert.Equal(0, SlaMath.Remaining(due, due, "business", cal, Sp));
    }

    /// <summary>RN-20-01: vence no instante calculado; fechamento exatamente no vencimento é pontual (não atrasado).</summary>
    [Fact]
    public void Status_projection_keeps_on_time_at_exact_due_and_flags_risk_and_overdue()
    {
        var due = Local(2026, 12, 8, 9);
        var risk = Local(2026, 12, 8, 8);
        Assert.Equal("active", SlaStatuses.Project("active", Local(2026, 12, 8, 7), due, risk));
        Assert.Equal("at-risk", SlaStatuses.Project("active", risk, due, risk));
        Assert.Equal("at-risk", SlaStatuses.Project("active", due, due, risk));
        Assert.Equal("overdue", SlaStatuses.Project("active", due.AddTicks(1), due, risk));
        Assert.Equal("paused", SlaStatuses.Project("paused", due.AddDays(1), due, risk));
        Assert.Equal("completed", SlaStatuses.Project("completed", due.AddDays(1), due, risk));
    }

    // ------------------------------------------------------------------------------------------------ RN-20-03

    [Fact]
    public void Range_defaults_to_30_days_ending_today_inclusive_and_limits_366()
    {
        var today = new DateOnly(2026, 12, 6);
        Assert.Equal((new DateOnly(2026, 11, 7), new DateOnly(2026, 12, 7)), ReportRange.Resolve(null, null, today));
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), ReportRange.Resolve(new DateOnly(2026, 12, 1), null, today));
        Assert.Throws<ProblemException>(() => ReportRange.Resolve(new DateOnly(2026, 12, 6), new DateOnly(2026, 12, 6), today));
        Assert.Throws<ProblemException>(() => ReportRange.Resolve(new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 3), today));
        Assert.Equal((new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 2)), ReportRange.Resolve(new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 2), today));
    }

    [Fact]
    public void Local_day_cut_uses_the_branch_timezone_start_inclusive_end_exclusive()
    {
        var manaus = TimeZoneInfo.FindSystemTimeZoneById("America/Manaus");
        var items = new[]
        {
            (Branch: 1, At: new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero)), // 00:00 em SP (incluído)
            (Branch: 1, At: new DateTimeOffset(2026, 12, 2, 3, 0, 0, TimeSpan.Zero)), // fim excluído
            (Branch: 2, At: new DateTimeOffset(2026, 12, 1, 3, 30, 0, TimeSpan.Zero)), // 23:30 do dia anterior em Manaus (fora)
            (Branch: 2, At: new DateTimeOffset(2026, 12, 1, 4, 0, 0, TimeSpan.Zero)), // 00:00 em Manaus (incluído)
        }.AsQueryable();
        var sp = ReportRange.Between<(int Branch, DateTimeOffset At)>(x => x.Branch == 1, x => x.At, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2), Sp);
        var am = ReportRange.Between<(int Branch, DateTimeOffset At)>(x => x.Branch == 2, x => x.At, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2), manaus);
        var hits = items.Where(new[] { sp, am }.OrElse()).ToList();
        Assert.Equal(2, hits.Count);
        Assert.Contains(hits, h => h.Branch == 1 && h.At.Hour == 3);
        Assert.Contains(hits, h => h.Branch == 2 && h.At.Hour == 4);
    }

    // ------------------------------------------------------------------------------------------------ catálogo e NT-09

    [Fact]
    public void Catalog_columns_follow_relatorios_md_in_order_and_client_omits_internal_fields()
    {
        string[] Names(string type, bool client) => ReportCatalog.Types[type].ColumnsFor(client).Select(c => c.Name).ToArray();
        Assert.Equal(["ref", "windowStart", "windowEnd", "collectedAt", "status", "volumes", "municipality", "branchId", "clientId", "courierId"], Names("pickups", false));
        Assert.Equal(["ref", "trackingCode", "occurredAt", "status", "attemptedVolumes", "deliveredVolumes", "municipality", "branchId", "clientId", "courierId"],
            Names("deliveries", false));
        Assert.Equal(["volumeCode", "state", "lastMovedAt", "depotId", "holderKind", "branchId", "clientId"], Names("custody", false));
        Assert.Equal(["ref", "occurredAt", "reason", "status", "publicMessage", "severity", "branchId", "clientId"], Names("incidents", false));
        Assert.Equal(["ref", "kind", "startsAt", "originalDueAt", "effectiveDueAt", "completedAt", "status", "onTimeOriginal", "onTimeEffective", "branchId", "clientId"],
            Names("sla", false));
        Assert.Equal(["number", "periodFrom", "periodTo", "dueDate", "billedTotal", "balance", "status", "branchId", "clientId"], Names("billing", false));
        Assert.Equal(["competence", "courierId", "eventType", "base", "amount", "status", "settlementId", "branchId"], Names("commissions", false));
        // Cliente: sem branchId, clientId, courierId e severity.
        Assert.Equal(["ref", "occurredAt", "reason", "status", "publicMessage"], Names("incidents", true));
        Assert.Equal(["ref", "windowStart", "windowEnd", "collectedAt", "status", "volumes", "municipality"], Names("pickups", true));
        Assert.Equal(["pickups", "deliveries", "incidents", "sla", "billing"], ReportCatalog.ClientTypes);
        Assert.Throws<ProblemException>(() => ReportCatalog.Resolve("custody", client: true));
        Assert.Throws<ProblemException>(() => ReportCatalog.Resolve("desconhecido", client: false));
    }

    [Fact]
    public void Filters_outside_the_family_are_rejected_per_portal()
    {
        var pickups = ReportCatalog.Types["pickups"];
        Assert.True(pickups.Allows("courierId", client: false));
        Assert.False(pickups.Allows("courierId", client: true));
        Assert.False(pickups.Allows("dateBasis", client: false));
        Assert.True(ReportCatalog.Types["sla"].Allows("dateBasis", client: true));
        Assert.False(ReportCatalog.Types["custody"].Allows("serviceId", client: false));
        Assert.False(ReportCatalog.Types["commissions"].Allows("clientId", client: false));
    }

    /// <summary>NT-09/TE-20-02: CSV protege células de texto com prefixos de fórmula (=, +, -, @, tab, CR, LF).</summary>
    [Theory]
    [InlineData("=HYPERLINK(\"x\")", "\"'=HYPERLINK(\"\"x\"\")\"")]
    [InlineData("+5511", "'+5511")]
    [InlineData("-2", "'-2")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\tTAB", "'\tTAB")]
    [InlineData("\nlinha", "\"'\nlinha\"")]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData("São Paulo", "São Paulo")]
    public void Csv_text_cells_neutralize_formulas(string input, string expected)
    {
        var col = new ReportColumn("ref", ColumnKind.Text, r => r.Ref);
        Assert.Equal(expected, ReportExportJob.Csv(col, input));
    }

    [Fact]
    public void Typed_cells_are_not_neutralized_and_use_invariant_formats()
    {
        Assert.Equal("-12.50", ReportExportJob.Csv(new ReportColumn("balance", ColumnKind.Money, r => r.Balance), -12.5m));
        Assert.Equal("2026-12-04T20:00:00Z", ReportExportJob.Csv(new ReportColumn("at", ColumnKind.Timestamp, r => r.At), Local(2026, 12, 4, 17)));
        Assert.Equal("true", ReportExportJob.Csv(new ReportColumn("onTime", ColumnKind.Bool, r => r.OnTimeOriginal), true));
        Assert.Equal("", ReportExportJob.Csv(new ReportColumn("x", ColumnKind.Text, r => r.Ref), null));
    }

    [Fact]
    public void Report_row_masks_courier_without_fleet_grant_and_omits_internal_fields_for_client()
    {
        var t = ReportCatalog.Types["pickups"];
        var r = new ReportRecord
        {
            Id = Guid.NewGuid(), Ref = "COL-1", Status = "collected", Volumes = 2, Municipality = "São Paulo", BranchId = Guid.NewGuid(), ClientId = Guid.NewGuid(),
            CourierId = Guid.NewGuid(), WindowStart = Local(2026, 12, 4, 9), WindowEnd = Local(2026, 12, 4, 12),
        };
        var admin = new RequestContext { Portal = "admin", Permissions = new HashSet<string> { "coletas.read", "frota.read" } };
        var auditorNoFleet = new RequestContext { Portal = "admin", Permissions = new HashSet<string> { "coletas.read" } };
        var full = ReportService.Row(t, r, client: false, admin);
        Assert.Equal(["type", "id", "ref", "windowStart", "windowEnd", "status", "volumes", "municipality", "branchId", "clientId", "courierId"],
            full.Select(p => p.Key).ToArray());
        Assert.Equal("2026-12-04T12:00:00Z", (string?)full["windowStart"]);
        Assert.False(ReportService.Row(t, r, client: false, auditorNoFleet).ContainsKey("courierId"));
        var client = ReportService.Row(t, r, client: true, new RequestContext { Portal = "client", Permissions = new HashSet<string> { "coletas.read-client" } });
        Assert.False(client.ContainsKey("branchId"));
        Assert.False(client.ContainsKey("clientId"));
        Assert.False(client.ContainsKey("courierId"));
        Assert.Equal(2, (int)client["volumes"]!);
    }

    [Fact]
    public void Metric_ratio_is_null_on_zero_denominator_and_rounded_to_four_places()
    {
        var zero = DashboardService.Ratio("onTime", "Entregas no prazo", 0, 0, "/x");
        Assert.Null(zero.Value);
        Assert.Equal(0, zero.Denominator);
        var r = DashboardService.Ratio("onTime", "Entregas no prazo", 2, 3, "/x");
        Assert.Equal(0.6667m, r.Value);
        Assert.Equal("ratio", r.Unit);
        Assert.Equal("/admin/indicadores/relatorios?type=sla&from=2026-12-01&to=2026-12-08",
            DashboardService.Url("/admin/indicadores/relatorios", ("type", "sla"), ("from", new DateOnly(2026, 12, 1)), ("to", new DateOnly(2026, 12, 8)), ("branchId", null)));
    }

    [Fact]
    public void Financial_branch_stays_closed_until_pk10()
    {
        var closed = new ClosedFinancialReportReader();
        Assert.False(closed.Available);
        var ex = Assert.Throws<ProblemException>(() => closed.Invoices(new FinancialCriteria(false, null, null, null, null)));
        Assert.Equal(422, ex.Status);
        Assert.Throws<ProblemException>(() => closed.Commissions(new FinancialCriteria(false, null, null, null, null)));
    }

    [Fact]
    public void Download_recheck_requires_type_grant_and_branch_reach()
    {
        var job = new ReportExportJob();
        var branch = Guid.NewGuid();
        var payload = System.Text.Json.JsonSerializer.Serialize(new ReportExportPayload("pickups", "csv", new ReportFilter(BranchId: branch), "relatorio.pickups.v1",
            new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1)), JsonDefaults.Web);
        Assert.True(job.CanDownload(payload, new RequestContext { Portal = "admin", Permissions = new HashSet<string> { "coletas.read" }, BranchIds = [branch] }));
        Assert.False(job.CanDownload(payload, new RequestContext { Portal = "admin", Permissions = new HashSet<string> { "indicadores.export" }, BranchIds = [branch] }));
        Assert.False(job.CanDownload(payload, new RequestContext { Portal = "admin", Permissions = new HashSet<string> { "coletas.read" }, BranchIds = [Guid.NewGuid()] }));
        Assert.True(job.CanDownload(payload, new RequestContext { Portal = "admin", Permissions = new HashSet<string> { "coletas.read" }, AllBranches = true }));
        _ = new JsonObject();
    }
}
