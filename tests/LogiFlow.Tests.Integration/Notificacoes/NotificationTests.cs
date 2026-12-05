using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Tests.Integration.Notificacoes;

/// <summary>TE-23-01, TE-23-03, RN-23-01/02: fan-out, replay, preferências, leitura e canal externo.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class NotificationTests(TestEnvironment env)
{
    private readonly M23Host _h = M23Host.For(env);

    private static DomainEvent Incident(TenantSeed t, Guid id, string reference = "OC-0001") =>
        new("ocorrencia.publicada", "incident", id, t.BranchA, t.Client1, new Dictionary<string, string> { ["ref"] = reference });

    [Fact]
    public async Task TE_23_01_event_creates_one_notification_per_eligible_member_and_replay_does_not_duplicate()
    {
        var t = await env.Data.TenantAsync();
        var op = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var pl = await env.Data.UserAsync(t, "PL", [t.BranchA]);
        var osOther = await env.Data.UserAsync(t, "OS", [t.BranchB]);     // fora da filial
        var fi = await env.Data.UserAsync(t, "FI", [t.BranchA]);          // sem capacidade de ocorrências
        var ca1 = await env.Data.UserAsync(t, "CA", clientId: t.Client1);
        var ca2 = await env.Data.UserAsync(t, "CA", clientId: t.Client2); // outro cliente
        var cf1 = await env.Data.UserAsync(t, "CF", clientId: t.Client1); // sem capacidade de ocorrências

        var incidentId = Guid.NewGuid();
        var eventId = await _h.PublishAsync(t.TenantId, Incident(t, incidentId));
        await _h.Cycle.DrainAsync();

        var recipients = await env.QueryAsync(db => db.Notifications.Where(n => n.EventId == eventId).Select(n => n.MemberId).ToListAsync());
        Assert.Equal(new[] { op.Membership, pl.Membership, ca1.Membership }.OrderBy(x => x), recipients.OrderBy(x => x));
        Assert.DoesNotContain(osOther.Membership, recipients);
        Assert.DoesNotContain(fi.Membership, recipients);
        Assert.DoesNotContain(ca2.Membership, recipients);
        Assert.DoesNotContain(cf1.Membership, recipients);

        using var apiOp = await _h.SignInAsync(op.Email);
        var page = await apiOp.GetJsonAsync("/api/v1/admin/notificacoes?unread=true");
        Assert.Equal(1, (int)page["total"]!);
        var item = page["items"]![0]!;
        Assert.Equal("incident", (string?)item["category"]);
        Assert.Equal("A ocorrência OC-0001 foi publicada.", (string?)item["body"]);
        Assert.Equal(incidentId.ToString(), (string?)item["resourceId"]);

        using var apiCa1 = await _h.SignInAsync(ca1.Email);
        Assert.Equal(1, (int)(await apiCa1.GetJsonAsync("/api/v1/cliente/notificacoes"))["total"]!);
        using var apiCa2 = await _h.SignInAsync(ca2.Email);
        Assert.Equal(0, (int)(await apiCa2.GetJsonAsync("/api/v1/cliente/notificacoes"))["total"]!);
        // Cliente não usa o portal administrativo.
        Assert.Equal(HttpStatusCode.Forbidden, (await apiCa1.GetAsync("/api/v1/admin/notificacoes")).StatusCode);

        // Replay: o mesmo evento volta à fila (lease vencida / reprocessamento) e não duplica efeitos.
        await env.ExecAsync("UPDATE sys.outbox SET state = 'pending', available_at = now() - interval '1 hour', lease_until = NULL WHERE id = {0}", eventId);
        await _h.Cycle.DrainAsync();
        Assert.Equal(3, await env.QueryAsync(db => db.Notifications.CountAsync(n => n.EventId == eventId)));
        Assert.Equal(1, await env.QueryAsync(db => db.EventReceipts.CountAsync(r => r.EventId == eventId)));
        Assert.Equal(3, await env.QueryAsync(db => db.NotificationDeliveries.CountAsync(d => d.EventId == eventId && d.Channel == "internal")));
        Assert.Equal("done", await env.QueryAsync(db => db.Outbox.Where(o => o.Id == eventId).Select(o => o.State).SingleAsync()));
    }

    [Fact]
    public async Task TE_23_01_email_opt_out_keeps_mandatory_internal_notice_and_opt_in_sends_without_third_party_data()
    {
        var t = await env.Data.TenantAsync();
        var optIn = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var optOut = await env.Data.UserAsync(t, "OS", [t.BranchA]);
        _h.Email.Available = true;
        try
        {
            using var a = await _h.SignInAsync(optIn.Email);
            var put = await a.PutAsync("/api/v1/admin/notificacoes/preferencias", new { emailEvents = new[] { "incident" } }, createOnly: true);
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            using var b = await _h.SignInAsync(optOut.Email);
            Assert.Equal(HttpStatusCode.OK,
                (await b.PutAsync("/api/v1/admin/notificacoes/preferencias", new { emailEvents = Array.Empty<string>() }, createOnly: true)).StatusCode);

            var eventId = await _h.PublishAsync(t.TenantId, Incident(t, Guid.NewGuid(), "OC-7788"));
            var before = _h.Email.Sent.Count;
            await _h.Cycle.DrainAsync();

            // Interno obrigatório para ambos; e-mail apenas para quem optou.
            Assert.Equal(2, await env.QueryAsync(db => db.Notifications.CountAsync(n => n.EventId == eventId)));
            var deliveries = await env.QueryAsync(db => db.NotificationDeliveries.Where(d => d.EventId == eventId).ToListAsync());
            Assert.Equal(2, deliveries.Count(d => d.Channel == "internal"));
            var smtp = Assert.Single(deliveries, d => d.Channel == "smtp");
            Assert.Equal("sent", smtp.State);
            Assert.DoesNotContain("@", smtp.RecipientKey);
            Assert.Equal(before + 1, _h.Email.Sent.Count);
            var mail = _h.Email.Sent.Single(m => m.To == optIn.Email.ToLowerInvariant());
            Assert.Contains("/admin/notificacoes", mail.Body);
            Assert.DoesNotContain("Loja Exemplo", mail.Body);
        }
        finally
        {
            _h.Email.Available = false;
        }
    }

    [Fact]
    public async Task RN_23_02_smtp_retries_1_5_15_60_180_then_review_and_ambiguous_is_indeterminate_without_resend()
    {
        var t = await env.Data.TenantAsync();
        var u = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        await env.Data.ExecuteAsync(db =>
        {
            db.NotificationPreferences.Add(new Api.Infrastructure.Data.NotificationPreference
            {
                TenantId = t.TenantId, MemberId = u.Membership, EmailEvents = ["incident", "pickup"],
            });
            return Task.CompletedTask;
        });
        _h.Email.Available = true;
        try
        {
            // Transitória em todas as tentativas: 1 + 5 retentativas, depois revisão.
            for (var i = 0; i < 6; i++) _h.Email.Outcomes.Enqueue(EmailOutcome.Transient);
            var e1 = await _h.PublishAsync(t.TenantId, Incident(t, Guid.NewGuid()));
            await _h.Cycle.DrainAsync();
            Api.Infrastructure.Data.NotificationDelivery Smtp(List<Api.Infrastructure.Data.NotificationDelivery> l) => l.Single(d => d.Channel == "smtp");
            var d = Smtp(await env.QueryAsync(db => db.NotificationDeliveries.Where(x => x.EventId == e1).ToListAsync()));
            Assert.Equal("retry", d.State);
            Assert.True(Math.Abs((d.RetryAt!.Value - (env.Clock.GetUtcNow() + TimeSpan.FromMinutes(1))).TotalMilliseconds) < 1);
            foreach (var wait in new[] { 5, 15, 60, 180, 0 })
            {
                await env.MakeDueAsync("sys.notification_delivery", "retry_at", d.Id);
                await _h.Service<DeliverySender>().RunOnceAsync();
                if (wait == 0) break;
                var next = Smtp(await env.QueryAsync(db => db.NotificationDeliveries.Where(x => x.EventId == e1).ToListAsync()));
                Assert.Equal("retry", next.State);
                Assert.True(Math.Abs((next.RetryAt!.Value - (env.Clock.GetUtcNow() + TimeSpan.FromMinutes(wait))).TotalMilliseconds) < 1);
            }
            d = Smtp(await env.QueryAsync(db => db.NotificationDeliveries.Where(x => x.EventId == e1).ToListAsync()));
            Assert.Equal("review", d.State);
            Assert.Equal(6, d.AttemptCount);
            Assert.True(_h.Email.Outcomes.IsEmpty);

            // Confirmação ambígua: indeterminada e sem reenvio automático.
            _h.Email.Outcomes.Enqueue(EmailOutcome.Ambiguous);
            var e2 = await _h.PublishAsync(t.TenantId,
                new DomainEvent("coleta.aceita", "pickup", Guid.NewGuid(), t.BranchA, t.Client1, new Dictionary<string, string> { ["ref"] = "CL-1" }));
            await _h.Cycle.DrainAsync();
            var calls = _h.Email.Calls;
            await _h.Cycle.DrainAsync();
            d = Smtp(await env.QueryAsync(db => db.NotificationDeliveries.Where(x => x.EventId == e2).ToListAsync()));
            Assert.Equal("indeterminate", d.State);
            Assert.Equal(calls, _h.Email.Calls);

            // Lease 'sending' vencida (queda durante o envio) também vira indeterminada, sem novo envio.
            await env.ExecAsync("UPDATE sys.notification_delivery SET state = 'sending', retry_at = {0} WHERE id = {1}",
                env.Clock.GetUtcNow().AddMinutes(-1), d.Id);
            await _h.Service<DeliverySender>().RunOnceAsync();
            Assert.Equal("indeterminate", await env.QueryAsync(db => db.NotificationDeliveries.Where(x => x.Id == d.Id).Select(x => x.State).SingleAsync()));
            Assert.Equal(calls, _h.Email.Calls);
        }
        finally
        {
            _h.Email.Available = false;
            _h.Email.Outcomes.Clear();
        }
    }

    [Fact]
    public async Task Mark_read_by_ids_or_all_is_exclusive_idempotent_and_limited_to_own_notifications()
    {
        var t = await env.Data.TenantAsync();
        var a = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var b = await env.Data.UserAsync(t, "OS", [t.BranchA]);
        for (var i = 0; i < 3; i++) await _h.PublishAsync(t.TenantId, Incident(t, Guid.NewGuid(), $"OC-{i}"));
        await _h.Cycle.DrainAsync();

        using var api = await _h.SignInAsync(a.Email);
        var list = await api.GetJsonAsync("/api/v1/admin/notificacoes");
        Assert.Equal(3, (int)list["total"]!);
        var first = (string)list["items"]![0]!["id"]!;

        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync("/api/v1/admin/notificacoes/ler", new { ids = new[] { first }, all = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync("/api/v1/admin/notificacoes/ler", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired,
            (await api.PostAsync("/api/v1/admin/notificacoes/ler", new { ids = new[] { first } }, idempotent: false)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync("/api/v1/admin/notificacoes?category=desconhecida")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync("/api/v1/admin/notificacoes?foo=1")).StatusCode);

        // IDs de outro membro são ignorados (sem efeito cruzado).
        var bNotification = await env.QueryAsync(db => db.Notifications.Where(n => n.MemberId == b.Membership).Select(n => n.Id).FirstAsync());
        var key = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await api.PostAsync("/api/v1/admin/notificacoes/ler", new { ids = new[] { Guid.Parse(first), bNotification } }, key: key)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await api.PostAsync("/api/v1/admin/notificacoes/ler", new { ids = new[] { Guid.Parse(first), bNotification } }, key: key)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await api.PostAsync("/api/v1/admin/notificacoes/ler", new { all = true }, key: key)).StatusCode);
        Assert.Null(await env.QueryAsync(db => db.Notifications.Where(n => n.Id == bNotification).Select(n => n.ReadAt).SingleAsync()));
        Assert.Equal(2, (int)(await api.GetJsonAsync("/api/v1/admin/notificacoes?unread=true"))["total"]!);
        Assert.Equal(1, (int)(await api.GetJsonAsync("/api/v1/admin/notificacoes?unread=false"))["total"]!);

        Assert.Equal(HttpStatusCode.NoContent, (await api.PostAsync("/api/v1/admin/notificacoes/ler", new { all = true })).StatusCode);
        Assert.Equal(0, (int)(await api.GetJsonAsync("/api/v1/admin/notificacoes?unread=true"))["total"]!);
        Assert.Equal(3, (int)(await api.GetJsonAsync("/api/v1/admin/notificacoes?category=incident&q=ocorrencia"))["total"]!);
    }

    [Fact]
    public async Task Resource_link_is_hidden_when_member_loses_read_capability()
    {
        var t = await env.Data.TenantAsync();
        var u = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        await _h.PublishAsync(t.TenantId, Incident(t, Guid.NewGuid()));
        await _h.Cycle.DrainAsync();
        using var api = await _h.SignInAsync(u.Email);
        Assert.NotNull((await api.GetJsonAsync("/api/v1/admin/notificacoes"))["items"]![0]!["resourceId"]);
        await env.RevokeCapabilityAsync(t.Roles["OP"], "ocorrencias.read");
        var item = (await api.GetJsonAsync("/api/v1/admin/notificacoes"))["items"]![0]!;
        Assert.Null(item["resourceId"]);
        Assert.Null(item["resourceType"]);
    }

    [Fact]
    public async Task TE_23_03_preferences_are_per_member_with_etag_and_internal_channel_cannot_be_disabled()
    {
        var t = await env.Data.TenantAsync();
        var a = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var b = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var c = await env.Data.UserAsync(t, "CO", clientId: t.Client1);
        using var apiA = await _h.SignInAsync(a.Email);
        using var apiB = await _h.SignInAsync(b.Email);
        using var apiC = await _h.SignInAsync(c.Email);
        const string url = "/api/v1/admin/notificacoes/preferencias";

        var initial = await apiA.GetJsonAsync(url);
        Assert.Equal(0, (long)initial["version"]!);
        Assert.Empty(initial["emailEvents"]!.AsArray());
        Assert.False((bool)initial["smtpAvailable"]!);

        Assert.Equal(HttpStatusCode.PreconditionRequired, (await apiA.PutAsync(url, new { emailEvents = new[] { "incident" } })).StatusCode);
        var created = await apiA.PutAsync(url, new { emailEvents = new[] { "invoice", "incident" } }, createOnly: true);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal("\"v1\"", created.Headers.ETag!.Tag);
        var body = (await created.Content.ReadFromJsonAsync<JsonNode>())!;
        Assert.Equal(new[] { "incident", "invoice" }, body["emailEvents"]!.AsArray().Select(x => (string)x!).ToArray());

        Assert.Equal(HttpStatusCode.PreconditionFailed, (await apiA.PutAsync(url, new { emailEvents = new[] { "job" } }, createOnly: true)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await apiA.PutAsync(url, new { emailEvents = new[] { "job" } }, ifMatch: "\"v9\"")).StatusCode);
        var updated = await apiA.PutAsync(url, new { emailEvents = new[] { "job" } }, ifMatch: "\"v1\"");
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("\"v2\"", updated.Headers.ETag!.Tag);

        // Canal interno não é uma opção; eventos desconhecidos ou repetidos são rejeitados.
        Assert.Equal(HttpStatusCode.BadRequest, (await apiA.PutAsync(url, new { emailEvents = new[] { "internal" } }, ifMatch: "\"v2\"")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await apiA.PutAsync(url, new { emailEvents = new[] { "job", "job" } }, ifMatch: "\"v2\"")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await apiA.PutAsync(url, new { emailEvents = new[] { "job" }, extra = 1 }, ifMatch: "\"v2\"")).StatusCode);

        // Preferência de A não altera B.
        var other = await apiB.GetJsonAsync(url);
        Assert.Equal(0, (long)other["version"]!);
        Assert.Empty(other["emailEvents"]!.AsArray());

        // Cliente: sem categoria interna de SLA.
        const string curl = "/api/v1/cliente/notificacoes/preferencias";
        Assert.Equal(HttpStatusCode.BadRequest, (await apiC.PutAsync(curl, new { emailEvents = new[] { "sla" } }, createOnly: true)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await apiC.PutAsync(curl, new { emailEvents = new[] { "delivery" } }, createOnly: true)).StatusCode);

        var audits = await env.QueryAsync(db => db.Audit.Where(x => x.TenantId == t.TenantId && x.ResourceType == "notification_preference")
            .Select(x => x.Action).ToListAsync());
        Assert.Contains("notification.preferences.create", audits);
        Assert.Contains("notification.preferences.update", audits);
    }

    [Fact]
    public async Task External_transactional_message_extension_point_composes_and_sends_once()
    {
        var t = await env.Data.TenantAsync();
        _h.Email.Available = true;
        try
        {
            var aggregate = Guid.NewGuid();
            var eventId = await _h.PublishAsync(t.TenantId, new DomainEvent(TransactionalMessage.EventType, "challenge", aggregate, null, null));
            await _h.Cycle.DrainAsync();
            var d = await env.QueryAsync(db => db.NotificationDeliveries.SingleAsync(x => x.EventId == eventId));
            Assert.Equal("sent", d.State);
            Assert.Single(_h.Email.Sent, m => m.Body == "codigo-ficticio-" + aggregate);
            await env.ExecAsync("UPDATE sys.outbox SET state = 'pending', lease_until = NULL WHERE id = {0}", eventId);
            await _h.Cycle.DrainAsync();
            Assert.Single(_h.Email.Sent, m => m.Body == "codigo-ficticio-" + aggregate);
        }
        finally
        {
            _h.Email.Available = false;
        }
    }

    [Fact]
    public async Task NT_06_concurrent_dispatchers_and_repeated_outbox_events_produce_exactly_one_effect()
    {
        var t = await env.Data.TenantAsync();
        for (var i = 0; i < 3; i++) await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var events = new List<Guid>();
        for (var i = 0; i < 6; i++) events.Add(await _h.PublishAsync(t.TenantId, Incident(t, Guid.NewGuid(), $"OC-{i}")));
        var dispatcher = _h.Service<OutboxDispatcher>();

        for (var round = 0; round < 3; round++)
        {
            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => dispatcher.RunOnceAsync(limit: 2))));
            await _h.Cycle.DrainAsync();
            // Repetição: eventos voltam à fila como se a lease tivesse vencido antes da confirmação.
            foreach (var id in events)
                await env.ExecAsync("UPDATE sys.outbox SET state = 'processing', lease_until = {0} WHERE id = {1}",
                    env.Clock.GetUtcNow().AddSeconds(-1), id);
        }
        await _h.Cycle.DrainAsync();
        foreach (var id in events)
        {
            Assert.Equal(3, await env.QueryAsync(db => db.Notifications.CountAsync(n => n.EventId == id)));
            Assert.Equal(1, await env.QueryAsync(db => db.EventReceipts.CountAsync(r => r.EventId == id)));
            Assert.Equal("done", await env.QueryAsync(db => db.Outbox.Where(o => o.Id == id).Select(o => o.State).SingleAsync()));
        }
    }

    [Fact]
    public async Task RN_23_02_failing_consumer_retries_with_backoff_and_ends_in_review()
    {
        var t = await env.Data.TenantAsync();
        var id = await _h.PublishAsync(t.TenantId, new DomainEvent(FailingConsumer.EventType, "teste", Guid.NewGuid(), null, null));
        var dispatcher = _h.Service<OutboxDispatcher>();
        await dispatcher.RunOnceAsync();
        foreach (var wait in new[] { 1, 5, 15, 60, 180 })
        {
            var msg = await env.QueryAsync(db => db.Outbox.SingleAsync(o => o.Id == id));
            Assert.Equal("pending", msg.State);
            Assert.True(Math.Abs((msg.AvailableAt - (env.Clock.GetUtcNow() + TimeSpan.FromMinutes(wait))).TotalMilliseconds) < 1);
            Assert.Equal("InvalidOperationException", msg.LastError);
            await env.MakeDueAsync("sys.outbox", "available_at", id);
            await dispatcher.RunOnceAsync();
        }
        var final = await env.QueryAsync(db => db.Outbox.SingleAsync(o => o.Id == id));
        Assert.Equal("review", final.State);
        Assert.Equal(6, final.Retries);
        Assert.Equal(0, await env.QueryAsync(db => db.EventReceipts.CountAsync(r => r.EventId == id)));
    }
}
