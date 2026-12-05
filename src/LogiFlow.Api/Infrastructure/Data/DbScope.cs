using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Infrastructure.Data;

/// <summary>Valores de contexto aplicados ao PostgreSQL por transação (RLS).</summary>
public sealed record ScopeValues
{
    public Guid? AccountId { get; init; }
    public Guid? MembershipId { get; init; }
    public Guid? TenantId { get; init; }
    public Guid? ClientId { get; init; }
    /// <summary>admin, client ou system.</summary>
    public string? Portal { get; init; }
    public IReadOnlyCollection<Guid> BranchIds { get; init; } = [];
    public bool AllBranches { get; init; }

    public static readonly ScopeValues None = new();

    public static ScopeValues ForAccount(Guid accountId) => new() { AccountId = accountId };

    /// <summary>Escopo de sistema para workers: um tenant, sem filtro de filial/cliente.</summary>
    public static ScopeValues System(Guid tenantId) => new() { TenantId = tenantId, Portal = "system", AllBranches = true };
}

/// <summary>
/// Define o contexto local da transação com set_config(..., true) parametrizado. Exige transação aberta:
/// sem ela o contexto não persiste e o acesso é negado pelas políticas.
/// </summary>
public static class DbScope
{
    public static async Task ApplyAsync(this AppDbContext db, ScopeValues v, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Contexto de banco exige transação aberta.");

        var account = v.AccountId?.ToString() ?? "";
        var membership = v.MembershipId?.ToString() ?? "";
        var tenant = v.TenantId?.ToString() ?? "";
        var client = v.ClientId?.ToString() ?? "";
        var portal = v.Portal ?? "";
        var branches = string.Join(',', v.BranchIds);
        var all = v.AllBranches ? "1" : "0";

        await db.Database.ExecuteSqlAsync(
            $"""
             SELECT set_config('app.account_id', {account}, true),
                    set_config('app.membership_id', {membership}, true),
                    set_config('app.tenant_id', {tenant}, true),
                    set_config('app.client_id', {client}, true),
                    set_config('app.portal', {portal}, true),
                    set_config('app.branch_ids', {branches}, true),
                    set_config('app.all_branches', {all}, true)
             """, ct);
        db.ActorMembershipId = v.MembershipId;
    }

    /// <summary>Executa trabalho em transação própria com o escopo informado (jobs, rotinas).</summary>
    public static async Task<T> InScopeAsync<T>(this AppDbContext db, ScopeValues v, Func<Task<T>> work, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.ApplyAsync(v, ct);
        var result = await work();
        await tx.CommitAsync(ct);
        return result;
    }

    public static Task InScopeAsync(this AppDbContext db, ScopeValues v, Func<Task> work, CancellationToken ct = default)
        => db.InScopeAsync(v, async () => { await work(); return true; }, ct);
}
