using System.Globalization;
using System.Linq.Expressions;
using System.Text.RegularExpressions;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Organizacao;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LogiFlow.Api.Modules.Cadastros;

/// <summary>Validações dos tipos compartilhados usadas pelo PK-03, além das de <see cref="OrgValidation"/>.</summary>
public static partial class CadastroValidation
{
    /// <summary>Código IBGE da UF (dois primeiros dígitos do código de município).</summary>
    public static readonly IReadOnlyDictionary<string, string> IbgeUf = new Dictionary<string, string>
    {
        ["RO"] = "11", ["AC"] = "12", ["AM"] = "13", ["RR"] = "14", ["PA"] = "15", ["AP"] = "16", ["TO"] = "17",
        ["MA"] = "21", ["PI"] = "22", ["CE"] = "23", ["RN"] = "24", ["PB"] = "25", ["PE"] = "26", ["AL"] = "27",
        ["SE"] = "28", ["BA"] = "29", ["MG"] = "31", ["ES"] = "32", ["RJ"] = "33", ["SP"] = "35", ["PR"] = "41",
        ["SC"] = "42", ["RS"] = "43", ["MS"] = "50", ["MT"] = "51", ["GO"] = "52", ["DF"] = "53",
    };

    [GeneratedRegex(@"^\+[1-9][0-9]{7,14}$")]
    private static partial Regex E164();

    [GeneratedRegex("^([01][0-9]|2[0-3]):[0-5][0-9]$|^24:00$")]
    private static partial Regex Hhmm();

    /// <summary>Address de tipos.md com coerência IBGE × UF (RN-04-03). Validação offline: não afirma que o número existe.</summary>
    public static Address Address(string field, AddressInput? input)
    {
        var a = OrgValidation.Address(field, input);
        if (a.IbgeCode is { } ibge && IbgeUf.TryGetValue(a.Uf, out var prefix) && !ibge.StartsWith(prefix, StringComparison.Ordinal))
            throw Errors.Field(field + "/ibgeCode", "incoerente", "O código IBGE não pertence à UF informada.");
        return a;
    }

    public static string Cep(string field, string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length != 8 || !v.All(char.IsAsciiDigit)) throw Errors.Field(field, "invalido", "Informe o CEP com oito dígitos.");
        return v;
    }

    /// <summary>Telefone E.164; números +55 exigem DDD e 8 ou 9 dígitos.</summary>
    public static string Phone(string field, string? value)
    {
        var v = new string((value ?? "").Where(c => c == '+' || char.IsAsciiDigit(c)).ToArray());
        if (!E164().IsMatch(v)) throw Errors.Field(field, "invalido", "Informe o telefone no formato internacional, por exemplo +5511912345678.");
        if (v.StartsWith("+55", StringComparison.Ordinal) && v.Length is not (13 or 14))
            throw Errors.Field(field, "invalido", "Telefone brasileiro: +55, DDD e 8 ou 9 dígitos.");
        return v;
    }

    public static string? OptionalPhone(string field, string? value) => string.IsNullOrWhiteSpace(value) ? null : Phone(field, value);

    public static string? OptionalEmail(string field, string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : OrgValidation.Email(field, value);

    /// <summary>Decimal positivo em texto com escala máxima (dec3, dec6…).</summary>
    public static decimal PositiveDecimal(string field, string? raw, int scale, decimal max = 999_999_999m)
    {
        var s = (raw ?? "").Trim();
        if (!decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) || v <= 0 || v > max ||
            (s.Contains('.') && s[(s.IndexOf('.') + 1)..].Length > scale))
            throw Errors.Field(field, "invalido", $"Informe um número positivo com até {scale} casas decimais.");
        return v;
    }

    public static int IntRange(string field, int? value, int min, int max)
    {
        if (value is not { } v || v < min || v > max) throw Errors.Field(field, "invalido", $"Use um inteiro entre {min} e {max}.");
        return v;
    }

    /// <summary>HH:mm; 24:00 somente no encerramento (DayWindows).</summary>
    public static int Minutes(string field, string? hhmm, bool closing)
    {
        var v = (hhmm ?? "").Trim();
        if (!Hhmm().IsMatch(v) || (!closing && v == "24:00")) throw Errors.Field(field, "invalido", "Use HH:mm (24:00 apenas no encerramento).");
        return int.Parse(v[..2], CultureInfo.InvariantCulture) * 60 + int.Parse(v[3..], CultureInfo.InvariantCulture);
    }

    public static string Dec(decimal v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>Máscara para trilha de auditoria (dados pessoais não vão em claro para o diff).</summary>
    public static string? Mask(string? v) => v is null ? null : v.Length <= 4 ? "***" : "***" + v[^4..];
}

/// <summary>Estado computado de uma versão por vigência (serviço, calendário, política de SLA).</summary>
public static class VersionStatus
{
    public const string Scheduled = "scheduled";
    public const string Current = "current";
    public const string Superseded = "superseded";
    public const string Ended = "ended";

    /// <summary>
    /// Vigente é a última versão com effectiveAt ≤ agora; anteriores são substituídas; posteriores, previstas.
    /// <paramref name="active"/> falso na vigente indica serviço encerrado.
    /// </summary>
    public static string Of(DateTimeOffset effectiveAt, DateTimeOffset? currentEffectiveAt, DateTimeOffset now, bool active = true)
    {
        if (effectiveAt > now) return Scheduled;
        if (currentEffectiveAt is { } cur && effectiveAt < cur) return Superseded;
        return active ? Current : Ended;
    }

    /// <summary>Tolerância de relógio para "agora" em vigências de publicação.</summary>
    public static readonly TimeSpan Skew = TimeSpan.FromMinutes(1);
}

/// <summary>Resultado de PUT (criação ou atualização).</summary>
public sealed record Saved<T>(T View, bool Created);

/// <summary>Apoio comum dos serviços do PK-03 (alcance de filial, busca, idempotência opcional e unicidade).</summary>
public sealed class CadastroKit(AppDbContext db, RequestContext rc, Idempotency idempotency, IHttpContextAccessor http, TimeProvider clock)
{
    public AppDbContext Db => db;
    public RequestContext Rc => rc;
    public HttpRequest Request => http.HttpContext!.Request;
    public DateTimeOffset Now => clock.GetUtcNow();
    public Guid Tenant => rc.RequireTenant();

    /// <summary>Ator administrativo com alcance global efetivo (grant global sem filial selecionada) ou rotina de sistema.</summary>
    public bool Global => (rc.Portal == "admin" && rc.AllBranches && rc.SelectedBranchId is null) || rc.Portal == "system";

    public IReadOnlyList<Guid> Branches => rc.BranchIds;

    public bool InScope(Guid branchId) => Global || rc.BranchIds.Contains(branchId);

    /// <summary>O ator cobre todas as filiais informadas (gestão de recurso multi-filial).</summary>
    public bool Covers(IEnumerable<Guid> branchIds) => Global || branchIds.All(b => rc.BranchIds.Contains(b));

    public static string Like(string q) => "%" + q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    public bool CreateOnly => ETags.IsCreateOnly(Request);

    public void RequireCreateHeaders()
    {
        if (!string.IsNullOrEmpty(Request.Headers.IfMatch)) throw Errors.Invalid("Use If-Match ou If-None-Match, não ambos.");
    }

    public void RequireMatch(long version) => ETags.RequireMatch(Request, version);

    /// <summary>Serializa gravações concorrentes de uma chave de escopo (ex.: faixas de uma filial, versões de um código).</summary>
    public Task LockAsync(string key, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({Tenant + ":" + key}, 0))", ct);

    /// <summary>
    /// PUT é idempotente pelas pré-condições; com Idempotency-Key, repetição igual devolve o mesmo resultado (representação
    /// recarregada no escopo atual) e divergência retorna 409 (api.md).
    /// </summary>
    public async Task<Saved<T>> WithOptionalKeyAsync<T>(string action, Guid id, object input,
        Func<Task<Saved<T>>> execute, Func<Task<T>> reload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Request.Headers[Idempotency.Header])) return await execute();
        Saved<T>? fresh = null;
        var canonical = new { id, input, ifMatch = Request.Headers.IfMatch.ToString(), ifNoneMatch = Request.Headers.IfNoneMatch.ToString() };
        var (result, replayed) = await idempotency.RunAsync(action, canonical, async () =>
        {
            fresh = await execute();
            return new Idempotency.Replay(id.ToString(), fresh.Created ? 201 : 200);
        }, ct);
        if (!replayed) return fresh!;
        return new Saved<T>(await reload(), result.ResultCode == 201);
    }

    /// <summary>Salva traduzindo unicidade em 409 sem revelar registros de outro escopo (PK alheia → 404).</summary>
    public async Task SaveAsync(CancellationToken ct, string duplicate = "Já existe registro com este código.")
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            if (pg.ConstraintName?.StartsWith("pk_", StringComparison.Ordinal) == true) throw Errors.NotFound();
            throw Errors.Duplicate(duplicate);
        }
    }

    /// <summary>Garante que o UUID proposto para criação não existe (em nenhum escopo); existente visível → 412.</summary>
    public async Task EnsureNewIdAsync<TEntity>(IQueryable<TEntity> visible, Guid id, CancellationToken ct) where TEntity : Entity
    {
        var existing = await visible.AsNoTracking().Where(x => x.Id == id).Select(x => (long?)x.Version).FirstOrDefaultAsync(ct);
        if (existing is not null) throw Errors.StaleVersion(existing.Value);
    }

    /// <summary>Período do filtro from/to (datas locais), padrão de 30 dias e máximo de 366 (api.md).</summary>
    public static (DateOnly From, DateOnly To) DateRange(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var f = from ?? (to?.AddDays(-30) ?? today);
        var t = to ?? f.AddDays(30);
        if (f >= t) throw Errors.Field("/query/to", "invalido", "O fim do período deve ser posterior ao início.");
        if (t.DayNumber - f.DayNumber > 366) throw Errors.Field("/query/to", "invalido", "O período máximo é de 366 dias.");
        return (f, t);
    }
}

public static class ExpressionExtensions
{
    /// <summary>OU lógico de predicados (consultas com recorte por fuso de filial), traduzível pelo EF.</summary>
    public static Expression<Func<T, bool>> OrElse<T>(this IEnumerable<Expression<Func<T, bool>>> parts)
    {
        var list = parts.ToList();
        if (list.Count == 0) return _ => false;
        var p = Expression.Parameter(typeof(T), "x");
        Expression body = new Rebind(list[0].Parameters[0], p).Visit(list[0].Body);
        foreach (var e in list.Skip(1)) body = Expression.OrElse(body, new Rebind(e.Parameters[0], p).Visit(e.Body));
        return Expression.Lambda<Func<T, bool>>(body, p);
    }

    private sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
