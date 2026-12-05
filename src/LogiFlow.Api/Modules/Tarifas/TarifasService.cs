using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Organizacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Tarifas;

/// <summary>Conversões de texto (contrato HTTP) e JSONB das faixas, extras e componentes.</summary>
public static class TariffText
{
    public static readonly JsonSerializerOptions Store = new(JsonSerializerDefaults.Web);

    /// <summary>Decimal em texto com escala máxima; <paramref name="allowNegative"/> para extras e ajustes.</summary>
    public static decimal Parse(string field, string? raw, int scale, decimal max, bool allowNegative = false, bool allowZero = true)
    {
        var s = (raw ?? "").Trim();
        var style = NumberStyles.AllowDecimalPoint | (allowNegative ? NumberStyles.AllowLeadingSign : NumberStyles.None);
        if (!decimal.TryParse(s, style, CultureInfo.InvariantCulture, out var v) || Math.Abs(v) > max ||
            (s.Contains('.') && s[(s.IndexOf('.') + 1)..].Length > scale) || (!allowZero && v == 0))
        {
            var sign = allowNegative ? "" : " não negativo";
            throw Errors.Field(field, "invalido", $"Informe um número{sign} com até {scale} casas decimais.");
        }
        return v;
    }

    public static List<TariffBandDef> Bands(string json) => JsonSerializer.Deserialize<List<TariffBandDef>>(json, Store) ?? [];

    public static List<TariffExtraDef> Extras(string json) => JsonSerializer.Deserialize<List<TariffExtraDef>>(json, Store) ?? [];

    public static List<MoneyPart> Parts(string json) => JsonSerializer.Deserialize<List<MoneyPart>>(json, Store) ?? [];

    public static string Json<T>(T value) => JsonSerializer.Serialize(value, Store);

    public static TariffBandView ToView(TariffBandDef b) => new(TariffMath.Dec(b.FromKg), b.ToKg is { } t ? TariffMath.Dec(t) : null,
        TariffMath.MoneyText(b.Base), TariffMath.MoneyText(b.Minimum), TariffMath.Dec(b.AllowanceKg), TariffMath.MoneyText(b.RatePerKg));

    public static TariffExtraView ToView(TariffExtraDef e) => new(e.Code, e.Label, TariffMath.MoneyText(e.Amount));

    public static MoneyPartView ToView(MoneyPart p) => new(p.Kind, p.Label, TariffMath.MoneyText(p.Amount), p.Code);
}

/// <summary>M07 · tabelas de preço versionadas (RF-07-01, RN-07-01): rascunho, edição, publicação e leitura.</summary>
public sealed class TarifasService(CadastroKit kit, AuditWriter audit, IServiceCatalog services, Idempotency idempotency)
{
    private readonly AppDbContext db = kit.Db;

    private static readonly Dictionary<string, Expression<Func<Tariff, object>>> Sort = new()
    {
        ["createdAt"] = t => t.CreatedAt, ["name"] = t => t.Name, ["from"] = t => t.From, ["serviceCode"] = t => t.ServiceCode,
        ["revision"] = t => t.Revision,
    };

    public static readonly IReadOnlySet<string> StatusFilters = new HashSet<string>
    {
        TariffStatus.Draft, TariffStatus.Published, TariffStatus.Scheduled, TariffStatus.Current, TariffStatus.Expired,
    };

    public TariffView ToView(Tariff t) => new(t.Id, t.Version, t.CreatedAt, t.UpdatedAt, t.Name, t.ServiceId, t.ServiceCode, t.BranchId,
        t.ClientId, t.AreaId, t.From, t.Until, TariffMath.Dec(t.VolumetricFactor), TariffText.Bands(t.BandsJson).Select(TariffText.ToView).ToList(),
        TariffText.Extras(t.ExtrasJson).Select(TariffText.ToView).ToList(), t.Status, t.Revision,
        TariffStatus.Situation(t.Status, t.From, t.Until, kit.Now), t.PublishedAt, t.PublishReason);

    /// <summary>Tarifas visíveis: gerais (sem filial) e das filiais do alcance (RLS também restringe).</summary>
    private IQueryable<Tariff> Visible()
    {
        var tenant = kit.Tenant;
        var q = db.Tariffs.Where(t => t.TenantId == tenant);
        if (!kit.Global)
        {
            var branches = kit.Branches.ToList();
            q = q.Where(t => t.BranchId == null || branches.Contains(t.BranchId.Value));
        }
        return q;
    }

    /// <summary>EP-07-01.</summary>
    public async Task<Page<TariffView>> ListAsync(PageQuery page, Guid? serviceId, Guid? clientId, Guid? branchId, string? status,
        CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys);
        if (status is not null && !StatusFilters.Contains(status))
            throw Errors.Field("/query/status", "invalido", "Use draft, published, scheduled, current ou expired.");
        var query = Visible().AsNoTracking();
        if (serviceId is not null)
        {
            var svc = await services.FindVersionAsync(serviceId.Value, ct);
            var code = svc?.Code ?? "";
            query = query.Where(t => t.ServiceCode == code);
        }
        if (clientId is not null) query = query.Where(t => t.ClientId == clientId);
        if (branchId is not null) query = query.Where(t => t.BranchId == branchId);
        var now = kit.Now;
        query = status switch
        {
            TariffStatus.Draft => query.Where(t => t.Status == TariffStatus.Draft),
            TariffStatus.Published => query.Where(t => t.Status == TariffStatus.Published),
            TariffStatus.Scheduled => query.Where(t => t.Status == TariffStatus.Published && t.From > now),
            TariffStatus.Current => query.Where(t => t.Status == TariffStatus.Published && t.From <= now && (t.Until == null || t.Until > now)),
            TariffStatus.Expired => query.Where(t => t.Status == TariffStatus.Published && t.Until != null && t.Until <= now),
            _ => query,
        };
        if (q is not null)
        {
            var p = CadastroKit.Like(q);
            query = query.Where(t => EF.Functions.ILike(t.ServiceCode, p) || EF.Functions.ILike(EF.Functions.Unaccent(t.Name), EF.Functions.Unaccent(p)));
        }
        var result = await query.ToPageAsync(page, Sort, t => t.Id, t => t, ct: ct);
        return new Page<TariffView>(result.Items.Select(ToView).ToList(), result.PageNumber, result.PageSize, result.Total);
    }

    /// <summary>EP-07-02.</summary>
    public async Task<TariffView> GetAsync(Guid id, CancellationToken ct) =>
        ToView(await Visible().AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw Errors.NotFound());

    private sealed record Parsed(
        string Name, ServiceSnapshot Service, Guid? BranchId, Guid? ClientId, Guid? AreaId, DateTimeOffset From, DateTimeOffset? Until,
        decimal Factor, List<TariffBandDef> Bands, List<TariffExtraDef> Extras);

    private async Task<Parsed> ParseAsync(TariffInput input, CancellationToken ct)
    {
        var name = OrgValidation.Text("/name", input.Name);
        var from = input.From!.Value.ToUniversalTime();
        var until = input.Until?.ToUniversalTime();
        if (until is { } u && u <= from) throw Errors.Field("/until", "invalido", "O fim da vigência deve ser posterior ao início.");
        var factor = TariffText.Parse("/volumetricFactor", input.VolumetricFactor, 3, 100_000m);

        var bands = new List<TariffBandDef>();
        var rawBands = input.Bands ?? [];
        for (var i = 0; i < rawBands.Count; i++)
        {
            var b = rawBands[i];
            var p = $"/bands/{i}";
            bands.Add(new TariffBandDef(
                TariffText.Parse($"{p}/fromKg", b.FromKg, 3, 1_000_000m),
                string.IsNullOrWhiteSpace(b.ToKg) ? null : TariffText.Parse($"{p}/toKg", b.ToKg, 3, 1_000_000m),
                TariffText.Parse($"{p}/base", b.Base, 2, 1_000_000m),
                TariffText.Parse($"{p}/minimum", b.Minimum, 2, 1_000_000m),
                TariffText.Parse($"{p}/allowanceKg", b.AllowanceKg, 3, 1_000_000m),
                TariffText.Parse($"{p}/ratePerKg", b.RatePerKg, 2, 1_000_000m)));
        }
        var bandErrors = TariffMath.ValidateBands(bands);
        if (bandErrors.Count > 0) throw Errors.Invalid("Revise as faixas: elas devem ser contíguas, começar em 0 kg e terminar aberta.", [.. bandErrors]);

        var extras = new List<TariffExtraDef>();
        var rawExtras = input.Extras ?? [];
        if (rawExtras.Count > 30) throw Errors.Field("/extras", "limite", "Use até 30 extras.");
        for (var i = 0; i < rawExtras.Count; i++)
        {
            var e = rawExtras[i];
            var code = OrgValidation.Code($"/extras/{i}/code", e.Code);
            if (extras.Any(x => x.Code == code)) throw Errors.Field($"/extras/{i}/code", "duplicado", "Código de extra repetido nesta versão.");
            extras.Add(new TariffExtraDef(code, OrgValidation.Text($"/extras/{i}/label", e.Label),
                TariffText.Parse($"/extras/{i}/amount", e.Amount, 2, 1_000_000m, allowNegative: true)));
        }

        var service = await services.FindVersionAsync(input.ServiceId!.Value, ct) ?? throw Errors.Field("/serviceId", "inexistente", "Serviço inexistente.");
        var tenant = kit.Tenant;
        var branchId = input.BranchId;
        var areaId = input.AreaId;
        if (areaId is not null && branchId is null) throw Errors.Field("/areaId", "sem-filial", "Tarifa por área exige a filial da área.");
        if (branchId is { } bid)
        {
            if (!kit.InScope(bid)) throw Errors.Forbidden("A filial está fora do seu alcance.");
            if (!await db.Branches.AsNoTracking().AnyAsync(b => b.TenantId == tenant && b.Id == bid, ct))
                throw Errors.Field("/branchId", "inexistente", "Filial inexistente.");
        }
        else if (!kit.Global)
        {
            throw Errors.Forbidden("Tarifa geral (todas as filiais) exige alcance global.");
        }
        if (areaId is { } aid)
        {
            // Validar área da filial (dicionário billing.tariff).
            var areaBranch = await db.Areas.AsNoTracking().Where(a => a.TenantId == tenant && a.Id == aid).Select(a => (Guid?)a.BranchId)
                .SingleOrDefaultAsync(ct) ?? throw Errors.Field("/areaId", "inexistente", "Área inexistente.");
            if (areaBranch != branchId) throw Errors.Field("/areaId", "outra-filial", "A área não pertence à filial informada.");
        }
        if (input.ClientId is { } cid && !await db.Clients.AsNoTracking().AnyAsync(c => c.TenantId == tenant && c.Id == cid, ct))
            throw Errors.Field("/clientId", "inexistente", "Cliente inexistente.");
        return new Parsed(name, service, branchId, input.ClientId, areaId, from, until, factor, bands, extras);
    }

    private static string KeyOf(string serviceCode, Guid? branchId, Guid? clientId, Guid? areaId) =>
        $"tariff:{serviceCode}:{branchId}:{clientId}:{areaId}";

    private async Task<int> NextRevisionAsync(string code, Guid? branchId, Guid? clientId, Guid? areaId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var max = await db.Tariffs.AsNoTracking()
            .Where(t => t.TenantId == tenant && t.ServiceCode == code && t.BranchId == branchId && t.ClientId == clientId && t.AreaId == areaId)
            .MaxAsync(t => (int?)t.Revision, ct);
        return (max ?? 0) + 1;
    }

    /// <summary>EP-07-03: cria rascunho (If-None-Match: *) ou altera rascunho (If-Match). Publicada é imutável.</summary>
    public Task<Saved<TariffView>> PutAsync(Guid id, TariffInput input, CancellationToken ct) =>
        kit.WithOptionalKeyAsync("tarifas.tariff.put", id, input, () => PutCoreAsync(id, input, ct), () => GetAsync(id, ct), ct);

    private async Task<Saved<TariffView>> PutCoreAsync(Guid id, TariffInput input, CancellationToken ct)
    {
        var p = await ParseAsync(input, ct);
        var tenant = kit.Tenant;
        var code = p.Service.Code;
        await kit.LockAsync(KeyOf(code, p.BranchId, p.ClientId, p.AreaId), ct);

        if (kit.CreateOnly)
        {
            kit.RequireCreateHeaders();
            await kit.EnsureNewIdAsync(db.Tariffs, id, ct);
            var t = new Tariff
            {
                Id = id, TenantId = tenant, Status = TariffStatus.Draft,
                Revision = await NextRevisionAsync(code, p.BranchId, p.ClientId, p.AreaId, ct),
            };
            Apply(t, p);
            db.Tariffs.Add(t);
            await kit.SaveAsync(ct, "Já existe versão com este número na mesma chave. Tente novamente.");
            audit.Record("tarifas.tariff.create", "tariff", id, Snapshot(t).Select(kv => new FieldChange(kv.Key, null, kv.Value)),
                branchId: t.BranchId, clientId: t.ClientId);
            await db.SaveChangesAsync(ct);
            return new Saved<TariffView>(ToView(t), true);
        }

        var tariff = await Visible().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw Errors.NotFound();
        kit.RequireMatch(tariff.Version);
        if (tariff.Status != TariffStatus.Draft)
            throw Errors.State("Tarifa publicada é imutável. Crie uma nova versão a partir dela.");
        if (tariff.BranchId is null && !kit.Global) throw Errors.Forbidden("Tarifa geral (todas as filiais) exige alcance global.");
        var before = Snapshot(tariff);
        var keyChanged = tariff.ServiceCode != code || tariff.BranchId != p.BranchId || tariff.ClientId != p.ClientId || tariff.AreaId != p.AreaId;
        Apply(tariff, p);
        if (keyChanged) tariff.Revision = await NextRevisionAsync(code, p.BranchId, p.ClientId, p.AreaId, ct);
        var changes = AuditWriter.Diff(before, Snapshot(tariff)).ToList();
        if (changes.Count == 0) return new Saved<TariffView>(ToView(tariff), false);
        db.Entry(tariff).Property(x => x.UpdatedAt).IsModified = true;
        await kit.SaveAsync(ct, "Já existe versão com este número na mesma chave. Tente novamente.");
        audit.Record("tarifas.tariff.update", "tariff", id, changes, branchId: tariff.BranchId, clientId: tariff.ClientId);
        await db.SaveChangesAsync(ct);
        return new Saved<TariffView>(ToView(tariff), false);
    }

    private static void Apply(Tariff t, Parsed p)
    {
        t.Name = p.Name;
        t.ServiceId = p.Service.Id;
        t.ServiceCode = p.Service.Code;
        t.BranchId = p.BranchId;
        t.ClientId = p.ClientId;
        t.AreaId = p.AreaId;
        t.From = p.From;
        t.Until = p.Until;
        t.VolumetricFactor = p.Factor;
        t.BandsJson = TariffText.Json(p.Bands);
        t.ExtrasJson = TariffText.Json(p.Extras);
    }

    private static Dictionary<string, string?> Snapshot(Tariff t) => new()
    {
        ["name"] = t.Name, ["serviceId"] = t.ServiceId.ToString(), ["serviceCode"] = t.ServiceCode, ["branchId"] = t.BranchId?.ToString(),
        ["clientId"] = t.ClientId?.ToString(), ["areaId"] = t.AreaId?.ToString(), ["from"] = t.From.UtcDateTime.ToString("O"),
        ["until"] = t.Until?.UtcDateTime.ToString("O"), ["volumetricFactor"] = TariffMath.Dec(t.VolumetricFactor),
        ["bands"] = t.BandsJson, ["extras"] = t.ExtrasJson, ["revision"] = t.Revision.ToString(CultureInfo.InvariantCulture),
        ["status"] = t.Status,
    };

    /// <summary>
    /// EP-07-04: publica (aprova) o rascunho com motivo. Vigência não retroativa; sobreposição publicada na mesma chave é
    /// vetada (409 com as versões em conflito), exceto a versão anterior aberta, cuja vigência é encerrada no início da
    /// nova. Serializado por chave (lock).
    /// </summary>
    public async Task<TariffView> PublishAsync(Guid id, PublishInput input, CancellationToken ct)
    {
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var (result, _) = await idempotency.RunAsync("tarifas.tariff.publish", new { id, reason, ifMatch = kit.Request.Headers.IfMatch.ToString() },
            async () =>
            {
                await PublishCoreAsync(id, reason, ct);
                return new Idempotency.Replay(id.ToString(), 200);
            }, ct);
        return await GetAsync(Guid.Parse(result.ResultRef!), ct);
    }

    private async Task PublishCoreAsync(Guid id, string reason, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var probe = await Visible().AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw Errors.NotFound();
        await kit.LockAsync(KeyOf(probe.ServiceCode, probe.BranchId, probe.ClientId, probe.AreaId), ct);
        var tariff = await Visible().SingleAsync(t => t.Id == id, ct);
        kit.RequireMatch(tariff.Version);
        if (tariff.BranchId is null && !kit.Global) throw Errors.Forbidden("Tarifa geral (todas as filiais) exige alcance global.");
        if (tariff.Status != TariffStatus.Draft) throw Errors.State("A tarifa já está publicada.");
        var now = kit.Now;
        if (tariff.From < now - VersionStatus.Skew)
            throw Errors.Field("/from", "retroativa", "A vigência não pode ser retroativa: ajuste o início para agora ou uma data futura.");
        if (tariff.Until is { } u && u <= now) throw Errors.Field("/until", "expirada", "A vigência informada já terminou.");
        if (TariffMath.ValidateBands(TariffText.Bands(tariff.BandsJson)) is { Count: > 0 } errs) throw Errors.Invalid("Revise as faixas.", [.. errs]);

        var published = await db.Tariffs
            .Where(t => t.TenantId == tenant && t.Status == TariffStatus.Published && t.ServiceCode == tariff.ServiceCode &&
                        t.BranchId == tariff.BranchId && t.ClientId == tariff.ClientId && t.AreaId == tariff.AreaId && t.Id != id)
            .ToListAsync(ct);
        var closing = new List<Tariff>();
        var conflicts = new List<Tariff>();
        foreach (var other in published.Where(o => TariffMath.Overlaps(o.From, o.Until, tariff.From, tariff.Until)))
        {
            // Versão anterior aberta (vigente ou prevista): encerra no início da nova.
            if (other.Until is null && other.From < tariff.From) closing.Add(other);
            else conflicts.Add(other);
        }
        if (conflicts.Count > 0)
        {
            throw Errors.ActiveDependency("A vigência se sobrepõe a versão publicada da mesma chave (serviço, filial, cliente e área).",
                conflicts.Select(c => (object)new CadastroDependency("tariff", c.Id,
                    $"{c.Name} · versão {c.Revision} · {c.From.UtcDateTime:yyyy-MM-dd HH:mm}–{(c.Until is { } cu ? cu.UtcDateTime.ToString("yyyy-MM-dd HH:mm") : "aberta")}")).ToList());
        }
        foreach (var c in closing)
        {
            var old = c.Until;
            c.Until = tariff.From;
            audit.Record("tarifas.tariff.close", "tariff", c.Id, [new FieldChange("until", old?.UtcDateTime.ToString("O"), tariff.From.UtcDateTime.ToString("O"))],
                $"Encerrada pela publicação da versão {tariff.Revision}", branchId: c.BranchId, clientId: c.ClientId);
        }
        tariff.Status = TariffStatus.Published;
        tariff.PublishedAt = now;
        tariff.PublishedBy = kit.Rc.MembershipId;
        tariff.PublishReason = reason;
        await kit.SaveAsync(ct);
        audit.Record("tarifas.tariff.publish", "tariff", id,
            [new FieldChange("status", TariffStatus.Draft, TariffStatus.Published), new FieldChange("from", null, tariff.From.UtcDateTime.ToString("O"))],
            reason, branchId: tariff.BranchId, clientId: tariff.ClientId);
        await db.SaveChangesAsync(ct);
    }
}
