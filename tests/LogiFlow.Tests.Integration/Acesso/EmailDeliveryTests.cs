using System.Net;
using System.Text.RegularExpressions;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Notificacoes;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;

namespace LogiFlow.Tests.Integration.Acesso;

/// <summary>Integração M02 → M23: convite e redefinição por e-mail saem pela outbox, uma vez, e o código funciona.</summary>
[Collection(IntegrationCollection.Name)]
public sealed partial class EmailDeliveryTests(TestEnvironment env)
{
    [GeneratedRegex(@"código:\s+(\S+)")]
    private static partial Regex CodeLine();

    [Fact]
    public async Task Smtp_invite_is_delivered_once_and_code_is_accepted()
    {
        var host = M23Host.With(env, _ => { });
        host.Email.Available = true;
        var t = await env.Data.TenantAsync();
        var ta = await SignedAsync(env, t, "TA", allBranches: true);
        var email = $"convite.{Guid.NewGuid():N}@exemplo.test";
        var view = await (await ta.Api.PostAsync("/api/v1/admin/convites",
            new { email, roleId = t.Roles["OP"], branchIds = new[] { t.BranchA }, delivery = "smtp" })).JsonAsync(HttpStatusCode.OK);
        var id = Guid.Parse((string)view["id"]!);

        await host.Cycle.DrainAsync();
        await host.Cycle.DrainAsync();
        var sent = Assert.Single(host.Email.Sent, m => m.To == email);
        var code = CodeLine().Match(sent.Body).Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(code));

        await using (var db = env.MigratorDb())
        {
            var outbox = await db.Outbox.SingleAsync(o => o.AggregateId == id);
            Assert.Equal("done", outbox.State);
            Assert.DoesNotContain(code, outbox.PayloadJson);
            var delivery = await db.NotificationDeliveries.SingleAsync(d => d.EventId == outbox.Id);
            Assert.Equal("sent", delivery.State);
            Assert.DoesNotContain(code, delivery.RecipientKey);
            Assert.DoesNotContain("@", delivery.RecipientKey);
        }

        await AcceptNewAsync(env, code).AssertStatusAsync(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Smtp_reset_is_delivered_and_revoked_challenge_is_not_sent()
    {
        var host = M23Host.With(env, _ => { });
        host.Email.Available = true;
        var t = await env.Data.TenantAsync();
        var (_, _, email) = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        using var anon = env.Factory.NewClient();
        anon.EnsurePreSessionCsrf();

        await anon.PostJson("/api/v1/auth/senhas/solicitar", new { email }).AssertStatusAsync(HttpStatusCode.Accepted);
        await host.Cycle.DrainAsync();
        var sent = Assert.Single(host.Email.Sent, m => m.To == email);
        var code = CodeLine().Match(sent.Body).Groups[1].Value;
        await anon.PostJson("/api/v1/auth/senhas/redefinir", new { code, newPassword = "senha-ficticia-nova-456" })
            .AssertStatusAsync(HttpStatusCode.NoContent);

        // Pedido substituído antes do envio: o primeiro desafio é revogado e não gera e-mail.
        var before = host.Email.Sent.Count(m => m.To == email);
        await anon.PostJson("/api/v1/auth/senhas/solicitar", new { email }).AssertStatusAsync(HttpStatusCode.Accepted);
        await anon.PostJson("/api/v1/auth/senhas/solicitar", new { email }).AssertStatusAsync(HttpStatusCode.Accepted);
        await host.Cycle.DrainAsync();
        Assert.Equal(before + 1, host.Email.Sent.Count(m => m.To == email));
    }
}
