using LogiFlow.Tests.Integration.Infrastructure;
using Npgsql;

namespace LogiFlow.Tests.Integration.Fundacao;

/// <summary>NT-01/NT-02 no nível SQL: papel runtime, sem contexto e com contexto reaproveitando a mesma conexão.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class RlsTests(TestEnvironment env)
{
    private static async Task<long> CountAsync(NpgsqlConnection c, NpgsqlTransaction tx, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, c, tx);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task SetAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid tenant, string portal,
        string branches = "", bool all = false, Guid? client = null)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT set_config('app.tenant_id', $1, true), set_config('app.portal', $2, true), " +
            "set_config('app.branch_ids', $3, true), set_config('app.all_branches', $4, true), set_config('app.client_id', $5, true)", c, tx);
        cmd.Parameters.AddWithValue(tenant.ToString());
        cmd.Parameters.AddWithValue(portal);
        cmd.Parameters.AddWithValue(branches);
        cmd.Parameters.AddWithValue(all ? "1" : "0");
        cmd.Parameters.AddWithValue(client?.ToString() ?? "");
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Runtime_without_context_sees_nothing_and_contexts_do_not_leak_across_reused_connection()
    {
        var a = await env.Data.TenantAsync();
        var b = await env.Data.TenantAsync();
        await using var ds = env.RuntimeSource();
        await using var conn = await ds.OpenConnectionAsync();

        await using (var tx = await conn.BeginTransactionAsync())
        {
            foreach (var t in new[] { "org.tenant", "org.branch", "org.depot", "org.client", "iam.membership", "iam.role", "cfg.calendar" })
                Assert.Equal(0, await CountAsync(conn, tx, $"SELECT count(*) FROM {t}"));
        }

        await using (var tx = await conn.BeginTransactionAsync())
        {
            await SetAsync(conn, tx, a.TenantId, "admin", all: true);
            Assert.Equal(2, await CountAsync(conn, tx, "SELECT count(*) FROM org.branch"));
            Assert.Equal(0, await CountAsync(conn, tx, $"SELECT count(*) FROM org.branch WHERE tenant_id = '{b.TenantId}'"));
            Assert.Equal(0, await CountAsync(conn, tx, $"SELECT count(*) FROM org.client WHERE tenant_id = '{b.TenantId}'"));
            await tx.CommitAsync();
        }

        // Mesma conexão, nova transação: contexto anterior não persiste.
        await using (var tx = await conn.BeginTransactionAsync())
        {
            Assert.Equal(0, await CountAsync(conn, tx, "SELECT count(*) FROM org.branch"));
            await SetAsync(conn, tx, b.TenantId, "admin", all: true);
            Assert.Equal(0, await CountAsync(conn, tx, $"SELECT count(*) FROM org.branch WHERE tenant_id = '{a.TenantId}'"));
        }
    }

    [Fact]
    public async Task Branch_and_client_scopes_filter_rows_and_block_cross_writes()
    {
        var a = await env.Data.TenantAsync();
        var b = await env.Data.TenantAsync();
        await using var ds = env.RuntimeSource();
        await using var conn = await ds.OpenConnectionAsync();

        await using (var tx = await conn.BeginTransactionAsync())
        {
            await SetAsync(conn, tx, a.TenantId, "admin", branches: a.BranchA.ToString());
            Assert.Equal(1, await CountAsync(conn, tx, "SELECT count(*) FROM org.depot"));
            Assert.Equal(1, await CountAsync(conn, tx, "SELECT count(*) FROM org.branch"));
        }

        await using (var tx = await conn.BeginTransactionAsync())
        {
            await SetAsync(conn, tx, a.TenantId, "client", client: a.Client1);
            Assert.Equal(1, await CountAsync(conn, tx, "SELECT count(*) FROM org.client"));
            Assert.Equal(0, await CountAsync(conn, tx, "SELECT count(*) FROM org.branch"));
            Assert.Equal(0, await CountAsync(conn, tx, "SELECT count(*) FROM iam.role WHERE realm = 'admin'"));
        }

        // Escrita cruzada: inserir filial em outro tenant viola WITH CHECK.
        await using (var tx = await conn.BeginTransactionAsync())
        {
            await SetAsync(conn, tx, a.TenantId, "admin", all: true);
            await using var cmd = new NpgsqlCommand(
                "INSERT INTO org.branch (id, tenant_id, code, name, timezone, address, calendar_id, active, created_at, updated_at, version) " +
                $"VALUES (gen_random_uuid(), '{b.TenantId}', 'X', 'X', 'America/Sao_Paulo', '{{}}', '{b.CalendarId}', true, now(), now(), 1)", conn, tx);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("42501", ex.SqlState);
        }

        // Runtime não altera nem apaga trilha de auditoria.
        await using (var tx = await conn.BeginTransactionAsync())
        {
            await using var cmd = new NpgsqlCommand("UPDATE audit.entry SET action = 'x'", conn, tx);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("42501", ex.SqlState);
        }
    }
}
