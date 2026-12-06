using LogiFlow.Api.Modules.Notificacoes.Outbox;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Notificacoes;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Auditoria.M24Kit;

namespace LogiFlow.Tests.Integration.Auditoria;

/// <summary>
/// PK-12 (fechamento) · M24 × M23: o despacho de avisos (NotificationFanout) e de e-mail (DeliverySender) não alcança
/// contatos com restrição (ContactRestricted) aplicada pelo bloqueio do titular, inclusive quando o produtor publicou o
/// evento com o cliente e quando a restrição chega entre o fan-out e o envio. Destinatários da agenda nunca são
/// endereçados pelo M23 (avisos vão só a vínculos), e o destinatário restrito também não.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class RestricaoContatoNotificacoesTests(TestEnvironment env)
{
    private const string Billing = "cobranca.restrita@exemplo.test";
    private readonly M23Host _h = M23Host.For(env);

    private static DomainEvent Incident(TenantSeed t, Guid id, string reference) =>
        new("ocorrencia.publicada", "incident", id, t.BranchA, t.Client1, new Dictionary<string, string> { ["ref"] = reference });

    private async Task BlockClientContactAsync(TenantSeed t)
    {
        var pp = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var id = (string)(await pp.Api.CreateCaseAsync(NewCase("block", Billing, t.Client1)))["id"]!;
        await pp.Api.ActOkAsync(id, "verify", evidenceRef: "ATD-NOT-1");
        await pp.Api.ActOkAsync(id, "propose", resolution: "Restringir comunicações");
        await pp.Api.ActOkAsync(id, "approve");
        await pp.Api.ActOkAsync(id, "execute");
        Assert.True(await env.DbAsync(db => db.Clients.Where(c => c.Id == t.Client1).Select(c => c.ContactRestricted).SingleAsync()));
    }

    private async Task<(TenantSeed T, (Guid Account, Guid Membership, string Email) Op, (Guid Account, Guid Membership, string Email) Ca)> SetupAsync()
    {
        var t = await env.Data.TenantAsync();
        var op = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var ca = await env.Data.UserAsync(t, "CA", clientId: t.Client1);
        await env.Data.ExecuteAsync(async db =>
        {
            (await db.Clients.SingleAsync(c => c.TenantId == t.TenantId && c.Id == t.Client1)).BillingEmail = Billing;
            foreach (var (m, client) in new[] { (op.Membership, (Guid?)null), (ca.Membership, (Guid?)t.Client1) })
                db.NotificationPreferences.Add(new Api.Infrastructure.Data.NotificationPreference
                {
                    Id = Guid.CreateVersion7(), TenantId = t.TenantId, ClientId = client, MemberId = m, EmailEvents = ["incident"],
                });
        });
        return (t, op, ca);
    }

    [Fact]
    public async Task Restricted_client_receives_no_portal_notice_nor_email_even_if_producer_sent_client()
    {
        var (t, op, ca) = await SetupAsync();
        await BlockClientContactAsync(t);
        _h.Email.Available = true;
        try
        {
            var eventId = await _h.PublishAsync(t.TenantId, Incident(t, Guid.NewGuid(), "OC-RES-1"));
            await _h.Cycle.DrainAsync();
            var notified = await env.QueryAsync(db => db.Notifications.Where(n => n.EventId == eventId).Select(n => n.MemberId).ToListAsync());
            Assert.Equal([op.Membership], notified); // administrativo mantém o aviso interno
            var deliveries = await env.QueryAsync(db => db.NotificationDeliveries.Where(d => d.EventId == eventId).ToListAsync());
            Assert.DoesNotContain(deliveries, d => d.RecipientKey == NotificationFanout.RecipientKey(ca.Membership));
            Assert.DoesNotContain(_h.Email.Sent, m => m.To == ca.Email.ToLowerInvariant() || m.To == Billing);
            Assert.Contains(_h.Email.Sent, m => m.To == op.Email.ToLowerInvariant());
        }
        finally
        {
            _h.Email.Available = false;
        }
    }

    [Fact]
    public async Task Restriction_applied_after_fanout_suppresses_pending_client_email()
    {
        var (t, op, ca) = await SetupAsync();
        _h.Email.Available = true;
        try
        {
            var eventId = await _h.PublishAsync(t.TenantId, Incident(t, Guid.NewGuid(), "OC-RES-2"));
            await _h.Service<OutboxDispatcher>().RunOnceAsync(); // fan-out antes da restrição: e-mail do cliente pendente
            var pending = await env.QueryAsync(db => db.NotificationDeliveries
                .SingleAsync(d => d.EventId == eventId && d.Channel == "smtp" && d.RecipientKey == NotificationFanout.RecipientKey(ca.Membership)));
            Assert.Equal("pending", pending.State);

            await BlockClientContactAsync(t);
            await _h.Cycle.DrainAsync();
            Assert.Equal("failed", await env.QueryAsync(db => db.NotificationDeliveries.Where(d => d.Id == pending.Id).Select(d => d.State).SingleAsync()));
            Assert.DoesNotContain(_h.Email.Sent, m => m.To == ca.Email.ToLowerInvariant());
            Assert.Contains(_h.Email.Sent, m => m.To == op.Email.ToLowerInvariant());
        }
        finally
        {
            _h.Email.Available = false;
        }
    }

    [Fact]
    public async Task Restricted_recipient_is_never_addressed_by_notifications()
    {
        var t = await env.Data.TenantAsync();
        var op = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        const string recipientEmail = "destinatario.restrito@exemplo.test";
        var os = await AccessHelpers.SignedAsync(env, t, "OS", allBranches: true);
        var recipient = Guid.NewGuid();
        var address = Guid.NewGuid();
        await Cadastros.CadastrosTestKit.CreateAsync(os.Api, $"/api/v1/admin/destinatarios/{recipient}", new
        {
            clientId = t.Client1, name = "Destinatário Restrito", externalRef = "RES-1", phone = "+5511966667777", email = recipientEmail,
            addresses = new[] { Cadastros.CadastrosTestKit.Entry(address) }, defaultAddressId = address, active = true,
        });
        var pp = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var id = (string)(await pp.Api.CreateCaseAsync(NewCase("block", recipientEmail)))["id"]!;
        await pp.Api.ActOkAsync(id, "verify", evidenceRef: "ATD-NOT-2");
        await pp.Api.ActOkAsync(id, "propose", resolution: "Restringir");
        await pp.Api.ActOkAsync(id, "approve");
        await pp.Api.ActOkAsync(id, "execute");
        Assert.True(await env.DbAsync(db => db.Recipients.Where(r => r.Id == recipient).Select(r => r.ContactRestricted).SingleAsync()));

        _h.Email.Available = true;
        try
        {
            var eventId = await _h.PublishAsync(t.TenantId, new DomainEvent("entrega.evento", "shipment", Guid.NewGuid(), t.BranchA, t.Client1,
                new Dictionary<string, string> { ["ref"] = "ENC-RES-1" }));
            await _h.Cycle.DrainAsync();
            var keys = await env.QueryAsync(db => db.NotificationDeliveries.Where(d => d.EventId == eventId).Select(d => d.RecipientKey).ToListAsync());
            Assert.All(keys, k => Assert.StartsWith("m:", k)); // só vínculos; nunca contato de destinatário
            Assert.DoesNotContain(_h.Email.Sent, m => m.To == recipientEmail);
        }
        finally
        {
            _h.Email.Available = false;
        }
    }
}
