using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Notificacoes;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Auditoria.M24Kit;

namespace LogiFlow.Tests.Integration.Auditoria;

/// <summary>
/// M24 · RF-24-02, RN-24-03, TE-24-02, EP-24-04..07, NT-07 e NT-16 (duplo ator, legal hold e anonimização que preserva
/// chaves). Titulares são membros fictícios do tenant (fonte M02); fontes de cliente chegam com o PK-03.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class PrivacyTests(TestEnvironment env)
{
    private static async Task<JsonNode> Body(HttpResponseMessage res, HttpStatusCode expected) => await res.JsonAsync(expected);

    /// <summary>EP-24-04/05/06: registro, projeções positivas, referência cifrada e leitura sensível auditada.</summary>
    [Fact]
    public async Task Case_is_registered_with_protected_subject_and_listed_by_filters()
    {
        var t = await env.Data.TenantAsync();
        var pp = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var subject = "titular.registro@exemplo.test";
        var res = await pp.Api.PostAsync(Cases, NewCase("access", subject, t.Client1));
        var view = await Body(res, HttpStatusCode.Created);
        var id = (string)view["id"]!;
        Assert.Equal($"{Cases}/{id}", res.Headers.Location?.ToString());
        Assert.Equal("\"v1\"", res.Headers.ETag?.ToString());
        Assert.Equal("received", (string?)view["status"]);
        Assert.Equal("access", (string?)view["caseType"]);
        Assert.Equal(t.Client1.ToString(), (string?)view["clientId"]);
        Assert.False((bool)view["legalHold"]!);
        Assert.StartsWith("PRV-", (string?)view["protocol"]);
        Assert.Null(view["subjectRef"]);
        Assert.Equal(
            new[] { "caseType", "clientId", "createdAt", "dueDate", "id", "legalHold", "protocol", "receivedAt", "status", "updatedAt", "version" },
            view.AsObject().Select(p => p.Key).Order().ToArray());

        var detail = await pp.Api.GetJsonAsync($"{Cases}/{id}");
        Assert.Equal("t***@exemplo.test", (string?)detail["subjectHint"]);
        Assert.Equal("receive", (string?)detail["timeline"]![0]!["action"]);

        // Referência só cifrada no banco; trilha e linha do tempo sem a referência.
        var stored = await env.DbAsync(db => db.PrivacyCases.AsNoTracking().SingleAsync(c => c.Id == Guid.Parse(id)));
        Assert.DoesNotContain(subject, stored.SubjectRef);
        var trail = await env.AuditOfAsync(t.TenantId, "privacidade.caso");
        Assert.Contains(trail, a => a.Action == "privacidade.caso.registrar" && a.ResourceId == stored.Id);
        Assert.Contains(trail, a => a.Action == "privacidade.caso.consultar" && a.ResourceId == stored.Id && a.ActorId == pp.Membership);
        Assert.All(trail, a => Assert.DoesNotContain(subject, a.ChangesJson + a.Reason));

        await pp.Api.CreateCaseAsync(NewCase("elimination", "outro.titular@exemplo.test"));
        Assert.Equal(1, (long)(await pp.Api.GetJsonAsync($"{Cases}?type=access"))["total"]!);
        Assert.Equal(1, (long)(await pp.Api.GetJsonAsync($"{Cases}?clientId={t.Client1}"))["total"]!);
        Assert.Equal(2, (long)(await pp.Api.GetJsonAsync($"{Cases}?status=received&legalHold=false"))["total"]!);
        Assert.Equal(1, (long)(await pp.Api.GetJsonAsync($"{Cases}?q={view["protocol"]}"))["total"]!);
        await pp.Api.GetAsync($"{Cases}?status=aberto").AssertStatusAsync(HttpStatusCode.BadRequest);
        await pp.Api.GetAsync($"{Cases}?type=outro").AssertStatusAsync(HttpStatusCode.BadRequest);
        await pp.Api.PostAsync(Cases, NewCase("outro", "x@exemplo.test")).AssertStatusAsync(HttpStatusCode.BadRequest);
        await pp.Api.PostAsync(Cases, NewCase("access", "x@exemplo.test", dueDate: "2020-01-01")).AssertStatusAsync(HttpStatusCode.BadRequest);
        await pp.Api.PostAsync(Cases, NewCase("access", "x@exemplo.test", clientId: Guid.NewGuid())).AssertStatusAsync(HttpStatusCode.BadRequest);
    }

    /// <summary>Autorização por capacidade específica e isolamento entre tenants (lista, total, detalhe e comando).</summary>
    [Fact]
    public async Task Privacy_requires_specific_capability_and_is_isolated_by_tenant()
    {
        var a = await env.Data.TenantAsync();
        var b = await env.Data.TenantAsync();
        var pp = await AccessHelpers.SignedAsync(env, a, "PP", allBranches: true);
        var id = (string)(await pp.Api.CreateCaseAsync(NewCase("access", "isolado@exemplo.test")))["id"]!;

        foreach (var role in new[] { "TA", "AU", "OS" })
        {
            var other = await AccessHelpers.SignedAsync(env, a, role, allBranches: true);
            await other.Api.GetAsync(Cases).AssertStatusAsync(HttpStatusCode.Forbidden, "SEM_PERMISSAO");
            await other.Api.GetAsync($"{Cases}/{id}").AssertStatusAsync(HttpStatusCode.Forbidden);
            await other.Api.PostAsync(Cases, NewCase("access", "x@exemplo.test")).AssertStatusAsync(HttpStatusCode.Forbidden);
            await other.Api.ActAsync(id, "hold", version: 1).AssertStatusAsync(HttpStatusCode.Forbidden);
        }

        var foreign = await AccessHelpers.SignedAsync(env, b, "PP", allBranches: true);
        Assert.Equal(0, (long)(await foreign.Api.GetJsonAsync(Cases))["total"]!);
        await foreign.Api.GetAsync($"{Cases}/{id}").AssertStatusAsync(HttpStatusCode.NotFound, "NAO_ENCONTRADO");
        await foreign.Api.ActAsync(id, "hold", version: 1).AssertStatusAsync(HttpStatusCode.NotFound);
        await foreign.Api.PostAsync(Cases, NewCase("access", "x@exemplo.test", a.Client1)).AssertStatusAsync(HttpStatusCode.BadRequest);
    }

    /// <summary>EP-24-07: If-Match obrigatório, versão divergente, replay idempotente e concorrência entre dois responsáveis.</summary>
    [Fact]
    public async Task Actions_require_precondition_and_handle_replay_and_concurrency()
    {
        var t = await env.Data.TenantAsync();
        var pp1 = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var pp2 = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var id = (string)(await pp1.Api.CreateCaseAsync(NewCase("access", "concorrencia@exemplo.test")))["id"]!;

        await pp1.Api.PostAsync($"{Cases}/{id}/acoes", new { action = "hold", reason = "Processo fictício" })
            .AssertStatusAsync(HttpStatusCode.PreconditionRequired, "PRECONDICAO_OBRIGATORIA");
        await pp1.Api.ActAsync(id, "hold", version: 7).AssertStatusAsync(HttpStatusCode.PreconditionFailed, "VERSAO_DESATUALIZADA");
        await pp1.Api.ActAsync(id, "verify", version: 1).AssertStatusAsync(HttpStatusCode.BadRequest); // sem evidência
        await pp1.Api.ActAsync(id, "execute", version: 1).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        await pp1.Api.ActAsync(id, "fechar", version: 1).AssertStatusAsync(HttpStatusCode.BadRequest);

        var key = Guid.NewGuid();
        var first = await Body(await pp1.Api.ActAsync(id, "verify", 1, evidenceRef: "ATD-0001 conferido", key: key), HttpStatusCode.OK);
        Assert.Equal("verified", (string?)first["status"]);
        Assert.Equal(pp1.Membership.ToString(), (string?)first["reviewerId"]);
        var replay = await Body(await pp1.Api.ActAsync(id, "verify", 1, evidenceRef: "ATD-0001 conferido", key: key), HttpStatusCode.OK);
        Assert.Equal((long)first["version"]!, (long)replay["version"]!);
        await pp1.Api.ActAsync(id, "verify", 1, evidenceRef: "ATD-0002", key: key).AssertStatusAsync(HttpStatusCode.Conflict, "CHAVE_REUTILIZADA");

        // Dois responsáveis com a mesma versão: só um comando vence.
        var v = (long)first["version"]!;
        var results = await Task.WhenAll(
            pp1.Api.ActAsync(id, "hold", v, reason: "Processo fictício A"),
            pp2.Api.ActAsync(id, "hold", v, reason: "Processo fictício B"));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict);
        Assert.Equal(1, await env.DbAsync(db => db.LegalHolds.CountAsync(h => h.CaseId == Guid.Parse(id) && h.Active)));
        // Evidência só cifrada; dica mascarada na linha do tempo.
        var action = await env.DbAsync(db => db.PrivacyActions.AsNoTracking().SingleAsync(x => x.CaseId == Guid.Parse(id) && x.Action == "verify"));
        Assert.DoesNotContain("ATD-0001", action.EvidenceRef);
    }

    /// <summary>
    /// TE-24-02 · NT-07/NT-16 com duplo ator: quem propõe não aprova (mesma conta, mesmo após novo login); retenção legal
    /// impede a eliminação sem apagar dados; após liberar, a anonimização retira o contato e mantém as chaves.
    /// </summary>
    [Fact]
    public async Task Elimination_requires_two_actors_respects_legal_hold_and_keeps_keys()
    {
        var t = await env.Data.TenantAsync();
        var titular = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        using (var s = env.Factory.NewClient()) await s.SignInAsync(titular.Email); // sessão ativa a ser revogada
        var pp1 = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var pp2 = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);

        var id = (string)(await pp1.Api.CreateCaseAsync(NewCase("elimination", titular.Email.ToUpperInvariant())))["id"]!;
        await pp1.Api.ActOkAsync(id, "verify", evidenceRef: "ATD-9001");
        await pp1.Api.ActOkAsync(id, "propose", resolution: "Anonimizar conta e vínculos do titular");
        await pp1.Api.ActAsync(id, "approve").AssertStatusAsync(HttpStatusCode.UnprocessableEntity, "REGRA_VIOLADA");

        // Mesma conta em nova sessão continua sendo o mesmo ator.
        var again = env.Factory.NewClient();
        await again.SignInAsync(pp1.Email, membershipId: pp1.Membership, mfaCode: pp1.RecoveryCodes.Dequeue());
        await again.ActAsync(id, "approve").AssertStatusAsync(HttpStatusCode.UnprocessableEntity, "REGRA_VIOLADA");

        var dual = Guid.NewGuid().ToString();
        var denied = await again.SendCorrelatedAsync(HttpMethod.Post, $"{Cases}/{id}/acoes",
            new { action = "approve", reason = "Tentativa fictícia" }, dual,
            ifMatch: $"\"v{(long)(await again.GetJsonAsync($"{Cases}/{id}"))["version"]!}\"");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, denied.StatusCode);
        // A recusa é desfeita com o comando, mas fica na trilha restrita de segurança (sem dados do titular).
        Assert.True(await env.DbAsync(db => db.SecurityEvents.AnyAsync(e => e.EventType == "privacy-dual-control" && e.CorrelationId == dual)));

        var approved = await pp2.Api.ActOkAsync(id, "approve");
        Assert.Equal("approved", (string?)approved["status"]);

        // Retenção legal: execução bloqueada e nada é alterado.
        await pp2.Api.ActOkAsync(id, "hold");
        await pp2.Api.ActAsync(id, "execute").AssertStatusAsync(HttpStatusCode.UnprocessableEntity, "REGRA_VIOLADA");
        var intact = await env.DbAsync(db => db.Accounts.AsNoTracking().SingleAsync(a => a.Id == titular.Account));
        Assert.Equal(titular.Email.ToLowerInvariant(), intact.EmailNorm);
        Assert.True(await env.DbAsync(db => db.Memberships.AnyAsync(m => m.Id == titular.Membership && m.Active)));

        await pp2.Api.ActOkAsync(id, "release-hold");
        var executed = await pp2.Api.ActOkAsync(id, "execute");
        Assert.Equal("executed", (string?)executed["status"]);

        var acc = await env.DbAsync(db => db.Accounts.AsNoTracking().SingleAsync(a => a.Id == titular.Account));
        Assert.Equal($"anonimo-{titular.Account:N}@anonimizado.invalid", acc.EmailNorm);
        Assert.Equal("Titular anonimizado", acc.Name);
        Assert.False(acc.Active);
        var member = await env.DbAsync(db => db.Memberships.AsNoTracking().SingleAsync(m => m.Id == titular.Membership));
        Assert.False(member.Active); // vínculo preservado (chave), inativo
        Assert.False(await env.DbAsync(db => db.Sessions.AnyAsync(s => s.AccountId == titular.Account && s.RevokedAt == null)));
        Assert.NotEqual(HttpStatusCode.OK, (await env.Factory.NewClient().LoginAsync(titular.Email)).StatusCode);

        var exec = (await env.AuditOfAsync(t.TenantId, "privacidade.caso.execute")).Single();
        Assert.Contains("anonymized:iam.membro", exec.ChangesJson);
        Assert.DoesNotContain(titular.Email, exec.ChangesJson, StringComparison.OrdinalIgnoreCase);

        await pp2.Api.ActAsync(id, "respond").AssertStatusAsync(HttpStatusCode.BadRequest); // resposta obrigatória
        Assert.Equal("responded", (string?)(await pp2.Api.ActOkAsync(id, "respond", resolution: "Titular informado da eliminação"))["status"]);
        Assert.Equal("closed", (string?)(await pp2.Api.ActOkAsync(id, "respond", resolution: "Encerrado sem pendências"))["status"]);
        await pp2.Api.ActAsync(id, "hold").AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        var detail = await pp2.Api.GetJsonAsync($"{Cases}/{id}");
        Assert.Equal(pp2.Membership.ToString(), (string?)detail["approverId"]);
        Assert.Equal(new[] { "receive", "verify", "propose", "approve", "hold", "release-hold", "execute", "respond", "respond" },
            detail["timeline"]!.AsArray().Select(x => (string)x!["action"]!).ToArray());
    }

    /// <summary>Conta compartilhada com outra empresa: só os vínculos deste tenant são afetados (dado de outro controlador).</summary>
    [Fact]
    public async Task Elimination_of_shared_account_only_affects_this_tenant()
    {
        var a = await env.Data.TenantAsync();
        var b = await env.Data.TenantAsync();
        var titular = await env.Data.UserAsync(a, "OP", [a.BranchA]);
        var otherMembership = await env.Data.MembershipAsync(titular.Account, b, "OP", [b.BranchA]);
        var pp1 = await AccessHelpers.SignedAsync(env, a, "PP", allBranches: true);
        var pp2 = await AccessHelpers.SignedAsync(env, a, "PP", allBranches: true);
        var id = (string)(await pp1.Api.CreateCaseAsync(NewCase("elimination", titular.Email)))["id"]!;
        await pp1.Api.ActOkAsync(id, "verify", evidenceRef: "ATD-1");
        await pp1.Api.ActOkAsync(id, "propose", resolution: "Anonimizar");
        await pp2.Api.ActOkAsync(id, "approve");
        await pp2.Api.ActOkAsync(id, "execute");

        var acc = await env.DbAsync(db => db.Accounts.AsNoTracking().SingleAsync(x => x.Id == titular.Account));
        Assert.Equal(titular.Email.ToLowerInvariant(), acc.EmailNorm);
        Assert.False(await env.DbAsync(db => db.Memberships.Where(m => m.Id == titular.Membership).Select(m => m.Active).SingleAsync()));
        Assert.True(await env.DbAsync(db => db.Memberships.Where(m => m.Id == otherMembership).Select(m => m.Active).SingleAsync()));
    }

    /// <summary>Acesso/portabilidade: extrato JSON por job, só ao solicitante; bloqueio inativa vínculos sem descartar.</summary>
    [Fact]
    public async Task Access_produces_extract_job_and_block_restricts_without_discarding()
    {
        var t = await env.Data.TenantAsync();
        var titular = await env.Data.UserAsync(t, "OS", allBranches: true);
        var pp1 = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var id = (string)(await pp1.Api.CreateCaseAsync(NewCase("portability", titular.Email)))["id"]!;
        await pp1.Api.ActOkAsync(id, "verify", evidenceRef: "ATD-2");
        await pp1.Api.ActOkAsync(id, "propose", resolution: "Fornecer extrato estruturado");
        await pp1.Api.ActOkAsync(id, "approve"); // não irreversível: o mesmo responsável pode deferir
        await pp1.Api.ActOkAsync(id, "execute");

        var jobId = await env.DbAsync(db => db.Jobs.Where(j => j.TenantId == t.TenantId && j.Kind == "privacidade.extrato")
            .Select(j => j.Id).SingleAsync());
        await M23Host.For(env).Cycle.DrainAsync();
        var json = JsonNode.Parse(await pp1.Api.DownloadTextAsync($"/api/v1/admin/processamentos/{jobId}/resultado"))!;
        var section = json["categories"]!.AsArray().Single(c => (string?)c!["category"] == "iam.membro")!;
        Assert.Contains(section["items"]!.AsArray(), i => (string?)i!["field"] == "email" && (string?)i["value"] == titular.Email.ToLowerInvariant());
        Assert.Contains(section["items"]!.AsArray(), i => (string?)i!["field"] == "perfil");

        var pp2 = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        await pp2.Api.GetAsync($"/api/v1/admin/processamentos/{jobId}/resultado").AssertStatusAsync(HttpStatusCode.NotFound);

        var block = (string)(await pp1.Api.CreateCaseAsync(NewCase("block", titular.Email)))["id"]!;
        await pp1.Api.ActOkAsync(block, "verify", evidenceRef: "ATD-3");
        await pp1.Api.ActOkAsync(block, "hold"); // bloqueio é permitido sob retenção legal
        await pp1.Api.ActOkAsync(block, "propose", resolution: "Restringir acesso");
        await pp1.Api.ActOkAsync(block, "approve");
        await pp1.Api.ActOkAsync(block, "execute");
        Assert.False(await env.DbAsync(db => db.Memberships.Where(m => m.Id == titular.Membership).Select(m => m.Active).SingleAsync()));
        var acc = await env.DbAsync(db => db.Accounts.AsNoTracking().SingleAsync(x => x.Id == titular.Account));
        Assert.Equal(titular.Email.ToLowerInvariant(), acc.EmailNorm); // sem descarte

        var reject = (string)(await pp1.Api.CreateCaseAsync(NewCase("correction", titular.Email)))["id"]!;
        await pp1.Api.ActOkAsync(reject, "verify", evidenceRef: "ATD-4");
        Assert.Equal("denied", (string?)(await pp1.Api.ActOkAsync(reject, "reject"))["status"]);
        Assert.Equal("responded", (string?)(await pp1.Api.ActOkAsync(reject, "respond", resolution: "Recusa comunicada"))["status"]);
    }
}
