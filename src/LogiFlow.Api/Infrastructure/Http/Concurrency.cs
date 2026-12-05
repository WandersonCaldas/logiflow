using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Infrastructure.Http;

/// <summary>ETag forte "v{version}", If-Match obrigatório em atualização e If-None-Match: * em criação via PUT.</summary>
public static class ETags
{
    public static string For(long version) => $"\"v{version}\"";

    public static void Set(HttpResponse res, long version) => res.Headers.ETag = For(version);

    /// <summary>Lê If-Match; 428 se ausente, 412 se divergente da versão atual.</summary>
    public static void RequireMatch(HttpRequest req, long currentVersion)
    {
        var h = req.Headers.IfMatch.ToString();
        if (string.IsNullOrWhiteSpace(h)) throw Errors.PreconditionRequired();
        if (h.Trim() != For(currentVersion)) throw Errors.StaleVersion(currentVersion);
    }

    public static bool IsCreateOnly(HttpRequest req) => req.Headers.IfNoneMatch.ToString().Trim() == "*";
}

/// <summary>
/// Idempotência de POST mutáveis: chave UUID v4 vinculada a tenant, ator, ação e hash canônico da entrada.
/// Repetição igual devolve o mesmo resultado de negócio (representação recarregada e reautorizada); divergência → 409.
/// O registro é gravado na mesma transação do efeito.
/// </summary>
public sealed class Idempotency(AppDbContext db, RequestContext rc, IHttpContextAccessor http, TimeProvider clock)
{
    public const string Header = "Idempotency-Key";
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(72);

    public sealed record Replay(string? ResultRef, int ResultCode);

    /// <summary>Executa o comando uma única vez. <paramref name="execute"/> retorna (referência do resultado, status).</summary>
    public async Task<(Replay Result, bool Replayed)> RunAsync(string action, object canonicalInput,
        Func<Task<Replay>> execute, CancellationToken ct = default)
    {
        var key = ReadKey();
        var hash = HashOf(action, canonicalInput);
        var tenant = rc.RequireTenant();
        var actor = rc.RequireMembership();

        // Serializa repetições concorrentes da mesma chave.
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({tenant.ToString() + actor + action + key}, 0))", ct);

        var existing = await db.Idempotency.AsNoTracking().SingleOrDefaultAsync(
            x => x.TenantId == tenant && x.ActorId == actor && x.Action == action && x.Key == key, ct);
        if (existing is not null)
        {
            if (existing.RequestHash != hash) throw Errors.KeyReused();
            return (new Replay(existing.ResultRef, existing.ResultCode), true);
        }

        var result = await execute();
        var now = clock.GetUtcNow();
        db.Idempotency.Add(new IdempotencyRecord
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, ClientId = rc.ClientId, ActorId = actor, Action = action,
            Key = key, RequestHash = hash, ResultRef = result.ResultRef, ResultCode = result.ResultCode,
            CreatedAt = now, ExpiresAt = now + Ttl,
        });
        await db.SaveChangesAsync(ct);
        return (result, false);
    }

    private Guid ReadKey()
    {
        var raw = http.HttpContext?.Request.Headers[Header].ToString();
        if (string.IsNullOrWhiteSpace(raw)) throw Errors.PreconditionRequired("Informe o cabeçalho Idempotency-Key.");
        if (!Guid.TryParse(raw, out var key) || key.Version != 4)
            throw Errors.Field("/headers/Idempotency-Key", "invalido", "Use um UUID v4 como chave de idempotência.");
        return key;
    }

    public static string HashOf(string action, object input)
    {
        var json = JsonSerializer.Serialize(input, JsonDefaults.Web);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(action + "\n" + json))).ToLowerInvariant();
    }
}
