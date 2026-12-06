using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using LogiFlow.Api.Modules.Auditoria.Retention;
using LogiFlow.Api.Modules.Importacoes;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Tests.Integration.Auditoria;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Notificacoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Importacoes.ImportacoesKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Importacoes;

/// <summary>M08 · importação (EP-08-01..14, TE-08-01, TE-08-02, RN-08-01..03, NT-05, RNF-05/09).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ImportacoesTests(TestEnvironment env)
{
    private readonly ImportHost _h = ImportHost.For(env);

    private Task<int> ShipmentsAsync(Guid tenant, Guid client) =>
        env.DbAsync(db => db.Shipments.CountAsync(s => s.TenantId == tenant && s.ClientId == client));

    /// <summary>
    /// TE-08-01: uma linha válida, uma inválida e dois volumes do mesmo pedido. A prévia agrupa os volumes, indica o
    /// erro com coluna e linha e cria zero pedidos; a confirmação só das válidas cria um pedido por grupo.
    /// </summary>
    [Fact]
    public async Task TE_08_01_preview_groups_volumes_flags_errors_by_line_and_column_and_creates_nothing()
    {
        var s = await ScenarioAsync(env);
        var op = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);
        var csv = BuildCsv(ImportKinds.Shipments,
        [
            ShipmentRow("PED-1", 1), ShipmentRow("ped-1 ", 2, kg: "2.25"), ShipmentRow("PED-2", 1), ShipmentRow("PED-3", 1, cep: "123"),
        ]);
        var id = await StartAsync(op.Api, "admin", csv, "pedidos.csv", Csv, ImportKinds.Shipments, s.T.Client1, s.T.BranchA);
        var received = await DetailAsync(op.Api, "admin", id);
        Assert.Equal("received", (string?)received["status"]);
        Assert.Equal(4, (int)received["total"]!);

        await _h.DrainAsync();
        var d = await DetailAsync(op.Api, "admin", id);
        Assert.Equal("ready", (string?)d["status"]);
        Assert.Equal(3, (int)d["valid"]!);
        Assert.Equal("csv", (string?)d["format"]);
        Assert.Equal("pedidos.csv", (string?)d["fileName"]);
        var rows = d["rows"]!["items"]!.AsArray();
        Assert.Equal([2, 3, 4, 5], rows.Select(r => (int)r!["line"]!));
        Assert.Equal("PED-1", (string?)rows[1]!["groupKey"]);
        Assert.Equal(2, (int)rows[1]!["volumeIndex"]!);
        var bad = rows[3]!;
        Assert.Equal("invalid", (string?)bad["result"]);
        var err = bad["errors"]!.AsArray().Single()!;
        Assert.Equal("/cep", (string?)err["field"]);
        Assert.Equal(5, (int)err["line"]!);
        Assert.Equal("123", (string?)err["value"]);
        Assert.Equal(1, (int)d["counts"]!["invalid"]!);
        // Prévia não grava objetos operacionais.
        Assert.Equal(0, await ShipmentsAsync(s.T.TenantId, s.T.Client1));

        // Filtro por resultado e arquivo de erros.
        var invalid = await DetailAsync(op.Api, "admin", id, "?result=invalid");
        Assert.Equal(1, (long)invalid["rows"]!["total"]!);
        await op.Api.GetAsync($"/api/v1/admin/importacoes/{id}?result=nada").AssertStatusAsync(HttpStatusCode.BadRequest);
        var errorsRes = await op.Api.GetAsync($"/api/v1/admin/importacoes/{id}/erros");
        Assert.Equal(HttpStatusCode.OK, errorsRes.StatusCode);
        Assert.Equal("attachment", errorsRes.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Contains("no-store", errorsRes.Headers.CacheControl?.ToString());
        var errorsCsv = Encoding.UTF8.GetString(await errorsRes.Content.ReadAsByteArrayAsync()).TrimStart('﻿');
        Assert.StartsWith("linha;referencia;volume;campo;valor;codigo;mensagem", errorsCsv);
        Assert.Contains("5;PED-3;1;cep;123;invalido;", errorsCsv);

        // Tudo válido é recusado com linha inválida; somente válidas aplica.
        await op.Api.PostAsync($"/api/v1/admin/importacoes/{id}/confirmar", new { mode = "all-valid" }, ifMatch: Tag(d))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        await op.Api.PostAsync($"/api/v1/admin/importacoes/{id}/confirmar", new { mode = "only-valid" })
            .AssertStatusAsync((HttpStatusCode)428, "PRECONDICAO_OBRIGATORIA");
        await op.Api.PostAsync($"/api/v1/admin/importacoes/{id}/confirmar", new { mode = "only-valid" }, ifMatch: "\"v999\"")
            .AssertStatusAsync((HttpStatusCode)412, "VERSAO_DESATUALIZADA");
        var key = Guid.NewGuid();
        var confirm = await (await op.Api.PostAsync($"/api/v1/admin/importacoes/{id}/confirmar", new { mode = "only-valid" }, key: key, ifMatch: Tag(d)))
            .JsonAsync(HttpStatusCode.Accepted);
        var replay = await (await op.Api.PostAsync($"/api/v1/admin/importacoes/{id}/confirmar", new { mode = "only-valid" }, key: key, ifMatch: Tag(d)))
            .JsonAsync(HttpStatusCode.Accepted);
        Assert.Equal((string?)confirm["id"], (string?)replay["id"]);
        Assert.Equal(id.ToString(), (string?)confirm["importId"]);

        await _h.DrainAsync();
        var done = await DetailAsync(op.Api, "admin", id);
        Assert.Equal("partial", (string?)done["status"]);
        Assert.Equal(3, (int)done["applied"]!);
        Assert.Equal("only-valid", (string?)done["mode"]);
        var applied = done["rows"]!["items"]!.AsArray();
        Assert.Equal((string?)applied[0]!["createdId"], (string?)applied[1]!["createdId"]);
        Assert.Equal("skipped", (string?)applied[3]!["result"]);
        Assert.False((bool)done["retryable"]!);
        var shipments = await env.DbAsync(db => db.Shipments.AsNoTracking().Where(x => x.TenantId == s.T.TenantId && x.ClientId == s.T.Client1)
            .OrderBy(x => x.Ref).ToListAsync());
        Assert.Equal(["PED-1", "PED-2"], shipments.Select(x => x.Ref));
        Assert.All(shipments, x => Assert.Equal("import", x.Channel));
        Assert.All(shipments, x => Assert.Equal(ShipmentStates.Requested, x.TrackingState));
        var vols = await env.DbAsync(db => db.Volumes.AsNoTracking().Where(v => v.TenantId == s.T.TenantId && v.ShipmentId == shipments[0].Id)
            .OrderBy(v => v.Ordinal).ToListAsync());
        Assert.Equal([1.5m, 2.25m], vols.Select(v => v.WeightKg));

        // Sem falha transitória: retentativa recusada (erro de dados exige nova importação).
        await op.Api.PostAsync($"/api/v1/admin/importacoes/{id}/retentar", new { }, ifMatch: Tag(done))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Reenvio do mesmo pedido: duplicata na prévia (referência já existente), sem novo pedido.
        var again = await StartAsync(op.Api, "admin", BuildCsv(ImportKinds.Shipments, [ShipmentRow("PED-2", 1)]), "de-novo.csv", Csv,
            ImportKinds.Shipments, s.T.Client1, s.T.BranchA);
        await _h.DrainAsync();
        var dup = await DetailAsync(op.Api, "admin", again);
        Assert.Equal("invalid", (string?)dup["status"]);
        Assert.Equal("duplicada", (string?)dup["rows"]!["items"]![0]!["errors"]![0]!["code"]);
        Assert.Equal(2, await ShipmentsAsync(s.T.TenantId, s.T.Client1));

        // Auditoria das ações relevantes.
        var trail = await env.AuditOfAsync(s.T.TenantId, "importacoes.");
        Assert.Contains(trail, a => a.Action == "importacoes.start" && a.ResourceId == id);
        Assert.Contains(trail, a => a.Action == "importacoes.validate" && a.ResourceId == id);
        Assert.Contains(trail, a => a.Action == "importacoes.apply" && a.ResourceId == id);
        Assert.Contains(trail, a => a.Action == "importacoes.apply.finish" && a.ResourceId == id);
        Assert.Contains(trail, a => a.Action == "importacoes.errors" && a.ResourceId == id);
    }

    /// <summary>
    /// TE-08-02: interromper o worker após gravar uma encomenda e antes do próximo grupo; retomar até concluir produz
    /// exatamente uma encomenda por referência e preserva o mapa de resultados.
    /// </summary>
    [Fact]
    public async Task TE_08_02_worker_interrupted_between_groups_resumes_without_duplicates()
    {
        var s = await ScenarioAsync(env);
        var op = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);
        var csv = BuildCsv(ImportKinds.Shipments, [ShipmentRow("R-1", 1), ShipmentRow("R-2", 1), ShipmentRow("R-2", 2), ShipmentRow("R-3", 1)]);
        var id = await StartAsync(op.Api, "admin", csv, "lote.csv", Csv, ImportKinds.Shipments, s.T.Client1, s.T.BranchA);
        await _h.DrainAsync();
        var ready = await DetailAsync(op.Api, "admin", id);
        Assert.Equal("ready", (string?)ready["status"]);

        _h.Faults.FailAfter[id] = 1;
        var job = Guid.Parse((string)(await (await op.Api.PostAsync($"/api/v1/admin/importacoes/{id}/confirmar", new { mode = "all-valid" },
            ifMatch: Tag(ready))).JsonAsync(HttpStatusCode.Accepted))["id"]!);
        await _h.DrainAsync();
        var mid = await DetailAsync(op.Api, "admin", id);
        Assert.Equal("applying", (string?)mid["status"]);
        Assert.Equal(1, (int)mid["applied"]!);
        Assert.Equal(1, await ShipmentsAsync(s.T.TenantId, s.T.Client1));
        var queued = await env.DbAsync(db => db.Jobs.AsNoTracking().SingleAsync(j => j.Id == job));
        Assert.Equal("queued", queued.Status);

        await env.MakeDueAsync("sys.job", "available_at", job);
        await _h.DrainAsync();
        var done = await DetailAsync(op.Api, "admin", id);
        Assert.Equal("completed", (string?)done["status"]);
        Assert.Equal(4, (int)done["applied"]!);
        var refs = await env.DbAsync(db => db.Shipments.AsNoTracking().Where(x => x.TenantId == s.T.TenantId && x.ClientId == s.T.Client1)
            .Select(x => new { x.Ref, x.Id }).ToListAsync());
        Assert.Equal(["R-1", "R-2", "R-3"], refs.Select(r => r.Ref).Order());
        var rows = done["rows"]!["items"]!.AsArray();
        foreach (var r in rows)
            Assert.Equal(refs.Single(x => x.Ref == (string)r!["groupKey"]!).Id.ToString(), (string?)r!["createdId"]);
        var final = await env.DbAsync(db => db.Jobs.AsNoTracking().SingleAsync(j => j.Id == job));
        Assert.Equal("completed", final.Status);
        Assert.Equal(2, final.Attempts);
        var items = await env.DbAsync(db => db.JobItems.AsNoTracking().Where(i => i.JobId == job).ToListAsync());
        Assert.Equal(3, items.Count);
        Assert.All(items, i => Assert.Equal("done", i.State));

        // Lote concluído: nova confirmação recusada.
        await op.Api.PostAsync($"/api/v1/admin/importacoes/{id}/confirmar", new { mode = "all-valid" }, ifMatch: Tag(done))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
    }

    /// <summary>Portal do cliente: XLSX de coletas, filial padrão inferida, histórico próprio e isolamento.</summary>
    [Fact]
    public async Task Client_portal_imports_pickups_from_xlsx_with_default_branch_and_isolation()
    {
        var s = await ScenarioAsync(env);
        var co = await SignedAsync(env, s.T, "CO", clientId: s.T.Client1);
        var xlsx = BuildXlsx(ImportKinds.Pickups, [PickupRow(env, "COL-1"), PickupRow(env, "COL-2", 3)]);
        var id = await StartAsync(co.Api, "client", xlsx, "coletas.xlsx", XlsxMime, ImportKinds.Pickups);
        await _h.DrainAsync();
        var d = await DetailAsync(co.Api, "client", id);
        Assert.Equal("ready", (string?)d["status"]);
        Assert.Equal("xlsx", (string?)d["format"]);
        Assert.Null(d["branchId"]);
        Assert.Null(d["actorId"]);
        Assert.Equal(0, await env.DbAsync(db => db.Pickups.CountAsync(p => p.TenantId == s.T.TenantId)));

        await (await co.Api.PostAsync($"/api/v1/cliente/importacoes/{id}/confirmar", new { mode = "all-valid" }, ifMatch: Tag(d)))
            .JsonAsync(HttpStatusCode.Accepted);
        await _h.DrainAsync();
        var done = await DetailAsync(co.Api, "client", id);
        Assert.Equal("completed", (string?)done["status"]);
        var pickups = await env.DbAsync(db => db.Pickups.AsNoTracking().Where(p => p.TenantId == s.T.TenantId).OrderBy(p => p.Ref).ToListAsync());
        Assert.Equal(["COL-1", "COL-2"], pickups.Select(p => p.Ref));
        Assert.All(pickups, p => Assert.Equal(s.T.BranchA, p.BranchId));
        Assert.All(pickups, p => Assert.Equal("import", p.Channel));
        Assert.Equal(3, pickups[1].ExpectedVolumes);
        Assert.Equal("Portão lateral; tocar \"interfone\"", pickups[0].Notes);

        var list = await co.Api.GetJsonAsync("/api/v1/cliente/importacoes?kind=pickups&status=completed");
        Assert.Equal(1, (long)list["total"]!);

        // Outro cliente, filial fora do alcance e outro tenant: mesmo 404.
        var other = await SignedAsync(env, s.T, "CA", clientId: s.T.Client2);
        await other.Api.GetAsync($"/api/v1/cliente/importacoes/{id}").AssertStatusAsync(HttpStatusCode.NotFound, "NAO_ENCONTRADO");
        Assert.Equal(0, (long)(await other.Api.GetJsonAsync("/api/v1/cliente/importacoes"))["total"]!);
        var opB = await SignedAsync(env, s.T, "OP", [s.T.BranchB]);
        await opB.Api.GetAsync($"/api/v1/admin/importacoes/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Equal(0, (long)(await opB.Api.GetJsonAsync("/api/v1/admin/importacoes"))["total"]!);
        var t2 = await env.Data.TenantAsync();
        var foreign = await SignedAsync(env, t2, "OP", allBranches: true);
        await foreign.Api.GetAsync($"/api/v1/admin/importacoes/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        await foreign.Api.GetAsync($"/api/v1/admin/importacoes/{id}/erros").AssertStatusAsync(HttpStatusCode.NotFound);

        // Administrativo da filial vê o lote do cliente (com cliente, filial e autor); cliente não vê lotes do administrativo.
        var opA = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);
        var adminView = await DetailAsync(opA.Api, "admin", id);
        Assert.Equal("client", (string?)adminView["channel"]);
        Assert.Equal("Loja Exemplo Um", (string?)adminView["clientName"]);
        var adminBatch = await StartAsync(opA.Api, "admin", BuildCsv(ImportKinds.Pickups, [PickupRow(env, "COL-9")]), "adm.csv", Csv,
            ImportKinds.Pickups, s.T.Client1, s.T.BranchA);
        await co.Api.GetAsync($"/api/v1/cliente/importacoes/{adminBatch}").AssertStatusAsync(HttpStatusCode.NotFound);
    }

    /// <summary>Capacidades por perfil e portal (autorização negativa) e modelos para download.</summary>
    [Fact]
    public async Task Capabilities_and_models()
    {
        var s = await ScenarioAsync(env);
        var au = await SignedAsync(env, s.T, "AU", allBranches: true);
        var cl = await SignedAsync(env, s.T, "CL", clientId: s.T.Client1);
        var co = await SignedAsync(env, s.T, "CO", clientId: s.T.Client1);
        var csv = BuildCsv(ImportKinds.Pickups, [PickupRow(env, "X-1")]);

        await UploadAsync(au.Api, "admin", csv, "a.csv", Csv, ImportKinds.Pickups, s.T.Client1, s.T.BranchA).AssertStatusAsync(HttpStatusCode.Forbidden, "SEM_PERMISSAO");
        await UploadAsync(cl.Api, "client", csv, "a.csv", Csv, ImportKinds.Pickups).AssertStatusAsync(HttpStatusCode.Forbidden);
        await cl.Api.GetAsync("/api/v1/cliente/importacoes/modelo?kind=pickups&format=csv").AssertStatusAsync(HttpStatusCode.Forbidden);
        await co.Api.GetAsync("/api/v1/admin/importacoes").AssertStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal(0, (long)(await cl.Api.GetJsonAsync("/api/v1/cliente/importacoes"))["total"]!);
        Assert.Equal(0, (long)(await au.Api.GetJsonAsync("/api/v1/admin/importacoes"))["total"]!);
        await au.Api.GetAsync("/api/v1/admin/importacoes?desconhecido=1").AssertStatusAsync(HttpStatusCode.BadRequest);

        var model = await au.Api.GetAsync("/api/v1/admin/importacoes/modelo?kind=shipments&format=csv");
        Assert.Equal(HttpStatusCode.OK, model.StatusCode);
        Assert.Equal("modelo-encomendas-v1.csv", model.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var header = Encoding.UTF8.GetString(await model.Content.ReadAsByteArrayAsync()).TrimStart('﻿').Trim();
        Assert.Equal(string.Join(';', ImportTemplates.Shipments.Select(c => c.Name)), header);
        Assert.Contains("origem_complemento", header);

        var xlsx = await co.Api.GetAsync("/api/v1/cliente/importacoes/modelo?kind=pickups&format=xlsx");
        Assert.Equal(XlsxMime, xlsx.Content.Headers.ContentType?.MediaType);
        var bytes = await xlsx.Content.ReadAsByteArrayAsync();
        // O modelo entregue passa pela mesma inspeção do envio (sem macros, fórmulas ou vínculos) e tem cabeçalho exato.
        using var ms = new MemoryStream(bytes);
        LogiFlow.Api.Modules.Notificacoes.Files.FileInspector.Inspect(ms, "modelo.xlsx", XlsxMime,
            new HashSet<LogiFlow.Api.Modules.Notificacoes.FileKind> { LogiFlow.Api.Modules.Notificacoes.FileKind.Xlsx });
        var empty = Assert.Throws<LogiFlow.Api.Infrastructure.Http.ProblemException>(() => ImportService.Precheck(ms, "xlsx", ImportKinds.Pickups));
        Assert.Equal("vazio", empty.Errors!.Single().Code);
        await co.Api.GetAsync("/api/v1/cliente/importacoes/modelo?kind=outro&format=csv").AssertStatusAsync(HttpStatusCode.BadRequest);
    }

    /// <summary>NT-05: formatos, cabeçalho, tamanho, MIME/extensão, estrutura de XLSX, limite de linhas e quarentena.</summary>
    [Fact]
    public async Task NT_05_rejects_invalid_files_and_quarantine_outcomes()
    {
        var s = await ScenarioAsync(env);
        var op = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);
        Task<HttpResponseMessage> Up(byte[] data, string name, string mime, string kind = ImportKinds.Shipments) =>
            UploadAsync(op.Api, "admin", data, name, mime, kind, s.T.Client1, s.T.BranchA);

        // Cabeçalho: coluna ausente, desconhecida ou repetida → MODELO_INVALIDO com detalhes.
        var cols = ImportTemplates.Shipments.Select(c => c.Name).ToList();
        var missing = BuildCsv(ImportKinds.Shipments, [ShipmentRow("A", 1)], cols.Where(c => c != "peso_kg").Append("peso").ToList());
        var res = await Up(missing, "a.csv", Csv);
        var problem = await res.JsonAsync(HttpStatusCode.BadRequest);
        Assert.Equal("MODELO_INVALIDO", (string?)problem["code"]);
        Assert.Contains(problem["errors"]!.AsArray(), e => (string?)e!["field"] == "/peso_kg" && (string?)e["code"] == "ausente");
        Assert.Contains(problem["errors"]!.AsArray(), e => (string?)e!["field"] == "/peso" && (string?)e["code"] == "desconhecida");
        // Tipo errado de modelo (coletas enviado como encomendas).
        await Up(BuildCsv(ImportKinds.Pickups, [PickupRow(env, "P")]), "p.csv", Csv).AssertStatusAsync(HttpStatusCode.BadRequest, "MODELO_INVALIDO");
        // XLSX: primeira planilha com nome errado, células mescladas, fórmula.
        await Up(BuildXlsx(ImportKinds.Shipments, [ShipmentRow("A", 1)], sheetName: "Planilha1"), "a.xlsx", XlsxMime)
            .AssertStatusAsync(HttpStatusCode.BadRequest, "MODELO_INVALIDO");
        await Up(BuildXlsx(ImportKinds.Shipments, [ShipmentRow("A", 1)], merged: true), "a.xlsx", XlsxMime)
            .AssertStatusAsync(HttpStatusCode.BadRequest, "ENTRADA_INVALIDA");
        await Up(BuildXlsx(ImportKinds.Shipments, [ShipmentRow("A", 1)], formula: true), "a.xlsx", XlsxMime)
            .AssertStatusAsync(HttpStatusCode.UnsupportedMediaType, "TIPO_NAO_SUPORTADO");
        // Extensão/MIME incoerentes com o conteúdo, formato não aceito, CSV fora de UTF-8 e aspas abertas.
        var csv = BuildCsv(ImportKinds.Shipments, [ShipmentRow("A", 1)]);
        await Up(csv, "a.xlsx", XlsxMime).AssertStatusAsync(HttpStatusCode.UnsupportedMediaType, "TIPO_NAO_SUPORTADO");
        await Up(FileSamples.PngWithText(), "a.png", "image/png").AssertStatusAsync(HttpStatusCode.UnsupportedMediaType, "TIPO_NAO_SUPORTADO");
        await Up(csv, "a.csv", "application/pdf").AssertStatusAsync(HttpStatusCode.UnsupportedMediaType);
        await Up([.. csv, 0xC3, 0x28], "a.csv", Csv).AssertStatusAsync(HttpStatusCode.UnsupportedMediaType);
        await Up([.. csv, .. Encoding.UTF8.GetBytes("\"aberta;x\r\n")], "a.csv", Csv).AssertStatusAsync(HttpStatusCode.BadRequest, "ENTRADA_INVALIDA");
        // Tamanho acima de 10 MiB e mais de 10 mil linhas.
        await Up([.. csv, .. Encoding.UTF8.GetBytes(new string('x', 10 * 1024 * 1024))], "a.csv", Csv).AssertStatusAsync((HttpStatusCode)413, "ARQUIVO_GRANDE");
        var many = BuildCsv(ImportKinds.Shipments, Enumerable.Range(1, ImportTemplates.MaxRows + 1).Select(i => ShipmentRow("M-" + i, 1)));
        await Up(many, "a.csv", Csv).AssertStatusAsync((HttpStatusCode)413, "LOTE_GRANDE");
        await Up(BuildCsv(ImportKinds.Shipments, []), "a.csv", Csv).AssertStatusAsync(HttpStatusCode.BadRequest, "ENTRADA_INVALIDA");
        // Sem Idempotency-Key → 428; campos desconhecidos → 400; filial fora do alcance → 404.
        var content = new MultipartFormDataContent { { new ByteArrayContent(csv), "file", "a.csv" }, { new StringContent("shipments"), "kind" } };
        await op.Api.SendAsync(HttpMethod.Post, "/api/v1/admin/importacoes", null, idempotent: false, content: content)
            .AssertStatusAsync((HttpStatusCode)428, "PRECONDICAO_OBRIGATORIA");
        await Up(FileSamples.XlsxBomb(), "a.xlsx", XlsxMime).AssertStatusAsync((HttpStatusCode)413, "ARQUIVO_GRANDE");
        await Up(FileSamples.XlsxWithMacro(), "a.xlsx", XlsxMime).AssertStatusAsync(HttpStatusCode.UnsupportedMediaType, "TIPO_NAO_SUPORTADO");
        await UploadAsync(op.Api, "admin", csv, "a.csv", Csv, ImportKinds.Shipments, s.T.Client1, s.T.BranchB).AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Equal(0, (long)(await op.Api.GetJsonAsync("/api/v1/admin/importacoes"))["total"]!);

        // Repetição com a mesma chave devolve o mesmo lote.
        var key = Guid.NewGuid();
        var first = await (await UploadAsync(op.Api, "admin", csv, "a.csv", Csv, ImportKinds.Shipments, s.T.Client1, s.T.BranchA, key)).JsonAsync(HttpStatusCode.Accepted);
        var second = await (await UploadAsync(op.Api, "admin", csv, "a.csv", Csv, ImportKinds.Shipments, s.T.Client1, s.T.BranchA, key)).JsonAsync(HttpStatusCode.Accepted);
        Assert.Equal((string?)first["importId"], (string?)second["importId"]);

        // Quarentena: arquivo rejeitado pela varredura → lote falhou, sem linhas nem pedidos.
        var infected = BuildCsv(ImportKinds.Shipments, [ShipmentRow(MarkerScanner.Marker, 1)]);
        var bad = await StartAsync(op.Api, "admin", infected, "b.csv", Csv, ImportKinds.Shipments, s.T.Client1, s.T.BranchA);
        await _h.DrainAsync();
        var rejected = await DetailAsync(op.Api, "admin", bad);
        Assert.Equal("failed", (string?)rejected["status"]);
        Assert.Equal("ARQUIVO_REJEITADO", (string?)rejected["failureCode"]);
        Assert.Equal(0, (long)rejected["rows"]!["total"]!);
        Assert.False((bool)rejected["retryable"]!);
        Assert.Equal(0, await ShipmentsAsync(s.T.TenantId, s.T.Client1));
    }

    /// <summary>RN-08-02: divergência em dados comuns invalida o grupo; índices contíguos; referência repetida em coletas.</summary>
    [Fact]
    public async Task Grouping_rules_and_domain_revalidation_in_preview()
    {
        var s = await ScenarioAsync(env);
        var op = await SignedAsync(env, s.T, "OS", allBranches: true);
        var divergent = ShipmentRow("G-1", 2);
        divergent["destinatario"] = "Outra Pessoa Fictícia";
        var rows = new[]
        {
            ShipmentRow("G-1", 1), divergent, ShipmentRow("G-2", 1), ShipmentRow("G-2", 3), ShipmentRow("G-3", 1, kg: "1.000,5"),
            ShipmentRow("G-4", 1, kg: "200000"), // acima do limite do cadastro de volumes: recusado pelo comando do PK-04
        };
        rows[2]["servico"] = "EXPRESSO";
        var id = await StartAsync(op.Api, "admin", BuildCsv(ImportKinds.Shipments, rows), "g.csv", Csv, ImportKinds.Shipments, s.T.Client1, s.T.BranchA);
        await _h.DrainAsync();
        var d = await DetailAsync(op.Api, "admin", id);
        Assert.Equal("invalid", (string?)d["status"]);
        var items = d["rows"]!["items"]!.AsArray();
        JsonNode Err(int line) => items.Single(r => (int)r!["line"]! == line)!["errors"]![0]!;
        Assert.Equal("grupo-invalido", (string?)Err(2)["code"]);
        Assert.Equal("divergente", (string?)Err(3)["code"]);
        Assert.Equal("/destinatario", (string?)Err(3)["field"]);
        Assert.Equal("O***", (string?)Err(3)["value"]); // dado pessoal mascarado
        Assert.Equal("nao-contiguo", (string?)Err(4)["code"]);
        Assert.Equal("/peso_kg", (string?)Err(6)["field"]);
        Assert.Equal("/peso_kg", (string?)Err(7)["field"]);
        Assert.Equal(7, (int)Err(7)["line"]!);
        Assert.Equal(0, await ShipmentsAsync(s.T.TenantId, s.T.Client1));
        await op.Api.PostAsync($"/api/v1/admin/importacoes/{id}/confirmar", new { mode = "only-valid" }, ifMatch: Tag(d))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        var pickups = await StartAsync(op.Api, "admin", BuildCsv(ImportKinds.Pickups, [PickupRow(env, "P-1"), PickupRow(env, "p-1")]), "p.csv", Csv,
            ImportKinds.Pickups, s.T.Client1, s.T.BranchA);
        await _h.DrainAsync();
        var p = await DetailAsync(op.Api, "admin", pickups);
        Assert.All(p["rows"]!["items"]!.AsArray(), r => Assert.Equal("repetida", (string?)r!["errors"]![0]!["code"]));
    }

    /// <summary>Falha transitória esgotada: grupos ficam retentáveis; retentar aplica sem duplicar (EP-08-07).</summary>
    [Fact]
    public async Task Exhausted_transient_failure_is_retryable()
    {
        var s = await ScenarioAsync(env);
        var co = await SignedAsync(env, s.T, "CO", clientId: s.T.Client1);
        var id = await StartAsync(co.Api, "client", BuildCsv(ImportKinds.Shipments, [ShipmentRow("T-1", 1), ShipmentRow("T-2", 1)]), "t.csv", Csv,
            ImportKinds.Shipments);
        await _h.DrainAsync();
        var ready = await DetailAsync(co.Api, "client", id);
        var job = Guid.Parse((string)(await (await co.Api.PostAsync($"/api/v1/cliente/importacoes/{id}/confirmar", new { mode = "all-valid" },
            ifMatch: Tag(ready))).JsonAsync(HttpStatusCode.Accepted))["id"]!);
        // A 1ª tentativa é interrompida após o primeiro grupo; as cinco seguintes, antes de qualquer grupo
        // (a última encerra o lote como retentável).
        for (var i = 0; i < 6; i++)
        {
            _h.Faults.FailAfter[id] = i == 0 ? 1 : 0;
            await env.MakeDueAsync("sys.job", "available_at", job);
            await _h.Factory.Services.GetRequiredService<LogiFlow.Api.Modules.Notificacoes.Jobs.JobRunner>().RunOnceAsync();
        }
        _h.Faults.FailAfter.TryRemove(id, out _);
        var partial = await DetailAsync(co.Api, "client", id);
        Assert.Equal("partial", (string?)partial["status"]);
        Assert.Equal("ERRO_TRANSITORIO", (string?)partial["failureCode"]);
        Assert.True((bool)partial["retryable"]!);
        Assert.Equal(1, await ShipmentsAsync(s.T.TenantId, s.T.Client1));

        await (await co.Api.PostAsync($"/api/v1/cliente/importacoes/{id}/retentar", new { }, ifMatch: Tag(partial))).JsonAsync(HttpStatusCode.Accepted);
        await _h.DrainAsync();
        var done = await DetailAsync(co.Api, "client", id);
        Assert.Equal("completed", (string?)done["status"]);
        Assert.Equal(2, await ShipmentsAsync(s.T.TenantId, s.T.Client1));
        Assert.Contains(await env.AuditOfAsync(s.T.TenantId, "importacoes.retry-client"), a => a.ResourceId == id);
    }

    /// <summary>M24: retenção de 30 dias (D04) e anonimização dos contatos nas linhas importadas.</summary>
    [Fact]
    public async Task Retention_and_privacy_extensions()
    {
        var policies = _h.Factory.Services.GetServices<IRetentionPolicy>();
        Assert.Contains(policies, p => p.Category == "importacoes.lote" && p.DefaultDays == 30);
        var sources = _h.Factory.Services.GetServices<LogiFlow.Api.Modules.Auditoria.Privacy.IPersonalDataSource>();
        var source = Assert.Single(sources, x => x.Category == "importacoes.linha-contato");

        var s = await ScenarioAsync(env);
        var op = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);
        var row = ShipmentRow("RET-1", 1);
        row["email"] = "titular.importacao@exemplo.test";
        var id = await StartAsync(op.Api, "admin", BuildCsv(ImportKinds.Shipments, [row]), "r.csv", Csv, ImportKinds.Shipments, s.T.Client1, s.T.BranchA);
        await _h.DrainAsync();

        await using (var db = env.MigratorDb())
        {
            var subject = new LogiFlow.Api.Modules.Auditoria.Privacy.PrivacySubject(s.T.TenantId, s.T.Client1, Guid.NewGuid(), "Titular.Importacao@exemplo.test");
            var extract = await source.ExtractAsync(db, subject, default);
            Assert.Contains(extract, x => x.Field == "linhaImportada" && x.Value!.Contains("RET-1"));
            var other = new LogiFlow.Api.Modules.Auditoria.Privacy.PrivacySubject(s.T.TenantId, s.T.Client2, Guid.NewGuid(), "titular.importacao@exemplo.test");
            Assert.Empty(await source.ExtractAsync(db, other, default));
            Assert.Equal(1, await source.AnonymizeAsync(db, subject, default));
            Assert.Empty(await source.ExtractAsync(db, subject, default));
        }

        // Lote com mais de 30 dias (sem mexer no relógio compartilhado).
        await env.Data.ExecuteAsync(async db =>
        {
            var b = await db.ImportBatches.SingleAsync(x => x.Id == id);
            b.CreatedAt = env.Clock.GetUtcNow().AddDays(-31);
        });
        var runner = _h.Factory.Services.GetRequiredService<RetentionRunner>();
        var outcomes = await runner.RunAsync(() => env.MigratorDb(), s.T.TenantId);
        Assert.Equal(1, outcomes.Single(o => o.Category == "importacoes.lote").Purged);
        var batch = await env.DbAsync(db => db.ImportBatches.AsNoTracking().SingleAsync(b => b.Id == id));
        Assert.NotNull(batch.PurgedAt);
        var file = await env.DbAsync(db => db.Files.AsNoTracking().SingleAsync(f => f.Id == batch.FileId));
        Assert.Equal("removed", file.State);
        Assert.Equal(0, outcomes.Where(o => o.Category == "arquivos.anexo-sem-vinculo").Sum(o => o.Purged));
    }
}
