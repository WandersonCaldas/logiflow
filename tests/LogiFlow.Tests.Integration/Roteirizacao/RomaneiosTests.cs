using System.Net;
using System.Text;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Roteirizacao;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;
using static LogiFlow.Tests.Integration.Roteirizacao.RoteirizacaoTestKit;

namespace LogiFlow.Tests.Integration.Roteirizacao;

/// <summary>M15 · romaneios versionados, PDF, reabertura, liberação (contrato PK-07) e encerramento (EP-15-01..08).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class RomaneiosTests(TestEnvironment env)
{
    /// <summary>
    /// TE-15-01: romaneio fechado gera PDF da revisão; reabertura invalida a revisão e exige novo fechamento; após a
    /// liberação (PK-07) a reabertura ordinária é recusada.
    /// </summary>
    [Fact]
    public async Task TE_15_01_close_pdf_reopen_new_revision_and_refuse_after_release()
    {
        var r = await RouteScenarioAsync(env);
        var (routeId, manifest) = await PublishedWithManifestAsync(r);
        var id = Id(manifest);
        Assert.Equal("draft", (string?)manifest["status"]);
        Assert.Matches(@"^ROM-[A-Z0-9]+-\d{4}-\d{6}$", (string)manifest["number"]!);
        // Segundo romaneio ativo para a mesma rota → 409.
        await r.Os.PostAsync("/api/v1/admin/romaneios", new { routeId }).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        // Rascunho não tem arquivo.
        await r.Os.GetAsync($"/api/v1/admin/romaneios/{id}/arquivo").AssertStatusAsync(HttpStatusCode.Conflict);

        var op = await SignedAsync(env, r.T, "OP", [r.T.BranchA]);
        var closed = await PostVersionedAsync(op.Api, $"/api/v1/admin/romaneios/{id}/fechar", new { }, manifest);
        Assert.Equal("closed", (string?)closed["status"]);
        Assert.Equal(1, (int)closed["currentRevision"]!);
        Assert.Equal(4, closed["volumes"]!.AsArray().Count);
        // PDF pendente até o job rodar.
        await op.Api.GetAsync($"/api/v1/admin/romaneios/{id}/arquivo").AssertStatusAsync(HttpStatusCode.Conflict, "ARQUIVO_PENDENTE");
        await RunJobsAsync(env);
        var res = await op.Api.GetAsync($"/api/v1/admin/romaneios/{id}/arquivo");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/pdf", res.Content.Headers.ContentType?.MediaType);
        var pdf = await res.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        // OP não reabre; OS reabre com motivo e a revisão 1 fica substituída.
        var current = await op.Api.GetJsonAsync($"/api/v1/admin/romaneios/{id}");
        await op.Api.PostAsync($"/api/v1/admin/romaneios/{id}/reabrir", new { reason = "Troca de veículo" }, ifMatch: Tag(current))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        var reopened = await PostVersionedAsync(r.Os, $"/api/v1/admin/romaneios/{id}/reabrir", new { reason = "Inclusão de volume" }, current);
        Assert.Equal("draft", (string?)reopened["status"]);
        Assert.Equal(2, (int)reopened["currentRevision"]!);
        Assert.NotNull(reopened["revisions"]![0]!["supersededAt"]);
        // Liberação de revisão antiga recusada pelo contrato (PK-07).
        var reclosed = await PostVersionedAsync(r.Os, $"/api/v1/admin/romaneios/{id}/fechar", new { }, reopened);
        await RunJobsAsync(env);
        Assert.Equal(2, reclosed["revisions"]!.AsArray().Count);
        var stale = await Assert.ThrowsAnyAsync<Exception>(() => AsSystemAsync(env, r.T, async (sp, _) =>
        {
            await sp.GetRequiredService<IManifestRelease>().ActivateAsync(id, 1, env.Clock.GetUtcNow(), null, default);
            return true;
        }));
        Assert.Contains("revisão", stale.Message);
        // Revisão 1 continua baixável (histórico), revisão 2 é a corrente.
        await op.Api.GetAsync($"/api/v1/admin/romaneios/{id}/arquivo?revision=1").AssertStatusAsync(HttpStatusCode.OK);

        var snapshot = await AsSystemAsync(env, r.T, async (sp, _) => await sp.GetRequiredService<IManifestRelease>().GetForDispatchAsync(id, default));
        Assert.Equal(2, snapshot.Revision);
        Assert.Equal(4, snapshot.Volumes.Count);
        await AsSystemAsync(env, r.T, async (sp, _) =>
        {
            await sp.GetRequiredService<IManifestRelease>().ActivateAsync(id, 2, env.Clock.GetUtcNow(), Guid.NewGuid(), default);
            return true;
        });
        var executing = await r.Os.GetJsonAsync($"/api/v1/admin/romaneios/{id}");
        Assert.Equal("executing", (string?)executing["status"]);
        Assert.Equal("executing", (string?)(await r.Os.GetJsonAsync($"/api/v1/admin/rotas/{routeId}"))["status"]);
        await r.Os.PostAsync($"/api/v1/admin/romaneios/{id}/reabrir", new { reason = "Correção" }, ifMatch: Tag(executing))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        var route = await r.Os.GetJsonAsync($"/api/v1/admin/rotas/{routeId}");
        await r.Os.PostAsync($"/api/v1/admin/rotas/{routeId}/despublicar", new { reason = "Correção" }, ifMatch: Tag(route))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        await using var db = env.MigratorDb();
        Assert.Equal(2, await db.ManifestRevisions.CountAsync(x => x.ManifestId == id && x.FileId != null));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == id && a.Action == "romaneios.reopen"));
    }

    /// <summary>
    /// TE-15-02: encerramento recusado enquanto houver volume com o entregador; após entrega e retorno ao depósito, o
    /// romaneio encerra, a rota conclui e as reservas são liberadas.
    /// </summary>
    [Fact]
    public async Task TE_15_02_finish_requires_no_volume_with_courier_and_releases_reservations()
    {
        var r = await RouteScenarioAsync(env);
        var (routeId, manifest) = await PublishedWithManifestAsync(r);
        var id = Id(manifest);
        var closed = await PostVersionedAsync(r.Os, $"/api/v1/admin/romaneios/{id}/fechar", new { }, manifest);
        await r.Os.PostAsync($"/api/v1/admin/romaneios/{id}/encerrar", new { occurredAt = env.Clock.GetUtcNow() }, ifMatch: Tag(closed))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        var volumes = closed["volumes"]!.AsArray().Select(v => Guid.Parse((string)v!["id"]!)).ToList();
        var byShipment = closed["volumes"]!.AsArray().GroupBy(v => (string)v!["shipmentId"]!).ToDictionary(g => g.Key, g => g.Select(v => Guid.Parse((string)v!["id"]!)).ToList());
        var now = env.Clock.GetUtcNow().AddMinutes(-40);
        await AsSystemAsync(env, r.T, async (sp, _) =>
        {
            await sp.GetRequiredService<IManifestRelease>().ActivateAsync(id, 1, now, null, default);
            await sp.GetRequiredService<ICustodyLedger>().MoveAsync(new CustodyMove(volumes, new HolderRef(HolderKinds.Courier, r.Courier, r.T.BranchA),
                "dispatch-load", now, "manifest", id), default);
            return true;
        });
        var executing = await r.Os.GetJsonAsync($"/api/v1/admin/romaneios/{id}");
        Assert.Equal(4, executing["remainingVolumeIds"]!.AsArray().Count);
        var problem = await (await r.Os.PostAsync($"/api/v1/admin/romaneios/{id}/encerrar", new { occurredAt = now }, ifMatch: Tag(executing)))
            .JsonAsync(HttpStatusCode.Conflict);
        Assert.Contains("posse do entregador", (string?)problem["detail"]);

        // PK-09: entrega da primeira encomenda e insucesso da segunda pelos resultados de entrega (desfecho da parada
        // registrado pelo M16); depois os volumes da segunda voltam ao depósito (M12).
        var later = env.Clock.GetUtcNow().AddMinutes(-5);
        await Entregas.EntregasTestKit.ReasonsAsync(r.Os);
        var file = await Entregas.EntregasTestKit.FileAsync(env, r.T, r.S.Os.Membership);
        var draft = await (await r.Os.PostAsync("/api/v1/admin/comprovantes", Entregas.EntregasTestKit.ProofBody(r.Shipments[0], file, later)))
            .JsonAsync(HttpStatusCode.Created);
        var proof = await PostVersionedAsync(r.Os, $"/api/v1/admin/comprovantes/{Id(draft)}/validar", new { }, draft);
        var first = await r.Os.GetJsonAsync($"/api/v1/admin/entregas/{r.Shipments[0]}");
        Assert.Equal(id.ToString(), (string?)first["manifestId"]);
        await PostVersionedAsync(r.Os, $"/api/v1/admin/entregas/{r.Shipments[0]}/concluir", new
        {
            volumeIds = byShipment[r.Shipments[0].ToString()], courierId = r.Courier, occurredAt = later, proofId = Id(proof),
        }, first);
        var second = await r.Os.GetJsonAsync($"/api/v1/admin/entregas/{r.Shipments[1]}");
        await PostVersionedAsync(r.Os, $"/api/v1/admin/entregas/{r.Shipments[1]}/tentativas", new
        {
            volumeIds = byShipment[r.Shipments[1].ToString()], courierId = r.Courier, stopId = (string?)second["stopId"], occurredAt = later, reasonCode = "AUSENTE",
        }, second, HttpStatusCode.Created);
        await AsSystemAsync(env, r.T, async (sp, _) =>
        {
            await sp.GetRequiredService<ICustodyLedger>().MoveAsync(new CustodyMove(byShipment[r.Shipments[1].ToString()],
                new HolderRef(HolderKinds.Depot, r.T.DepotA, r.T.BranchA), "return-receive", later, "manifest", id), default);
            return true;
        });
        executing = await r.Os.GetJsonAsync($"/api/v1/admin/romaneios/{id}");
        Assert.Empty(executing["remainingVolumeIds"]!.AsArray());
        // Encerramento antes da saída → 400; futuro → 400; PL não encerra.
        await r.Os.PostAsync($"/api/v1/admin/romaneios/{id}/encerrar", new { occurredAt = now.AddHours(-1) }, ifMatch: Tag(executing))
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        var pl = await SignedAsync(env, r.T, "PL", [r.T.BranchA]);
        await pl.Api.PostAsync($"/api/v1/admin/romaneios/{id}/encerrar", new { occurredAt = later }, ifMatch: Tag(executing))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        var finished = await PostVersionedAsync(r.Os, $"/api/v1/admin/romaneios/{id}/encerrar", new { occurredAt = later, notes = "Retorno conferido" }, executing);
        Assert.Equal("finished", (string?)finished["status"]);
        Assert.Equal(2, (int)finished["outcome"]!["delivered"]!);
        Assert.Equal(2, (int)finished["outcome"]!["atDepot"]!);
        Assert.Equal(1, (int)finished["outcome"]!["stopsExecuted"]!);
        Assert.Equal(1, (int)finished["outcome"]!["stopsFailed"]!);
        Assert.Equal("completed", (string?)(await r.Os.GetJsonAsync($"/api/v1/admin/rotas/{routeId}"))["status"]);

        await using var db = env.MigratorDb();
        Assert.Equal(0, await db.RouteReservations.CountAsync(x => x.RouteId == routeId && x.Active));
        Assert.Equal(1, await db.Outbox.CountAsync(o => o.AggregateId == id && o.EventType == "romaneio.encerrado"));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == id && a.Action == "romaneios.finish"));
        // Recursos livres: o entregador pode ser reservado de novo no mesmo intervalo.
        Assert.Equal(0, await db.RouteReservations.CountAsync(x => x.ResourceId == r.Courier && x.Active));
    }

    /// <summary>EP-15-07: lote de impressão gera um PDF único no resultado do job; isolamento por filial e tenant.</summary>
    [Fact]
    public async Task Batch_print_and_scope()
    {
        var r = await RouteScenarioAsync(env);
        var (_, manifest) = await PublishedWithManifestAsync(r);
        var id = Id(manifest);
        var closed = await PostVersionedAsync(r.Os, $"/api/v1/admin/romaneios/{id}/fechar", new { }, manifest);
        await RunJobsAsync(env);

        var accepted = await (await r.Os.PostAsync("/api/v1/admin/romaneios/impressao", new
        {
            items = new object[]
            {
                new { itemKey = Guid.NewGuid(), id, version = (long)closed["version"]!, action = "imprimir", payload = new { revision = (int?)null } },
                new { itemKey = Guid.NewGuid(), id = Guid.NewGuid(), version = 1L, action = "imprimir", payload = new { revision = (int?)null } },
            },
        })).JsonAsync(HttpStatusCode.Accepted);
        await RunJobsAsync(env);
        Assert.Equal("partial", (string?)(await JobAsync(r.Os, Id(accepted)))["status"]);

        var list = await r.Os.GetJsonAsync("/api/v1/admin/romaneios?status=closed");
        Assert.Equal(1, (long)list["total"]!);
        var plB = await SignedAsync(env, r.T, "PL", [r.T.BranchB]);
        await plB.Api.GetAsync($"/api/v1/admin/romaneios/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        await plB.Api.GetAsync($"/api/v1/admin/romaneios/{id}/arquivo").AssertStatusAsync(HttpStatusCode.NotFound);
        var other = await env.Data.TenantAsync();
        var os2 = await SignedAsync(env, other, "OS", allBranches: true);
        await os2.Api.GetAsync($"/api/v1/admin/romaneios/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        var au = await SignedAsync(env, r.T, "AU", allBranches: true);
        await au.Api.GetAsync($"/api/v1/admin/romaneios/{id}/arquivo").AssertStatusAsync(HttpStatusCode.OK);
        await au.Api.PostAsync("/api/v1/admin/romaneios", new { routeId = Guid.NewGuid() }).AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    /// <summary>M24: contato congelado no snapshot do romaneio é extraído e anonimizado pelas chaves derivadas.</summary>
    [Fact]
    public async Task Privacy_source_extracts_and_anonymizes_snapshot_contacts()
    {
        var r = await RouteScenarioAsync(env, 1);
        var (_, manifest) = await PublishedWithManifestAsync(r);
        var id = Id(manifest);
        await PostVersionedAsync(r.Os, $"/api/v1/admin/romaneios/{id}/fechar", new { }, manifest);

        var source = env.Factory.Services.GetServices<IPersonalDataSource>().Single(s => s.Category == "roteirizacao.romaneio-contato");
        var byEmail = new PrivacySubject(r.T.TenantId, null, Guid.NewGuid(), "Destino@Exemplo.test");
        var byPhone = new PrivacySubject(r.T.TenantId, r.T.Client1, Guid.NewGuid(), "+55 (11) 93333-4444");
        var items = await AsSystemAsync(env, r.T, (_, db) => source.ExtractAsync(db, byEmail, default));
        Assert.Contains(items, i => i.Field == "contato" && i.Value == "Destinatária Fictícia");
        Assert.Equal(1, await AsSystemAsync(env, r.T, (_, db) => source.AnonymizeAsync(db, byPhone, default)));
        Assert.Empty(await AsSystemAsync(env, r.T, (_, db) => source.ExtractAsync(db, byEmail, default)));
        await using var check = env.MigratorDb();
        var json = (await check.ManifestRevisions.AsNoTracking().SingleAsync(x => x.ManifestId == id)).SnapshotJson;
        Assert.DoesNotContain("Destinatária Fictícia", json);
        Assert.DoesNotContain("destino@exemplo.test", json);
        Assert.Contains("Contato anonimizado", json);
        // Outro cliente: nada encontrado.
        var otherClient = new PrivacySubject(r.T.TenantId, r.T.Client2, Guid.NewGuid(), "destino@exemplo.test");
        Assert.Equal(0, await AsSystemAsync(env, r.T, (_, db) => source.AnonymizeAsync(db, otherClient, default)));
    }
}
