using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Tests.Integration.Notificacoes;

/// <summary>NT-05, TE-23-02, RN-23-03 e NT-23 para arquivos: quarentena, varredura (clamd), EXIF e download escopado.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class FileTests(TestEnvironment env)
{
    private readonly M23Host _h = M23Host.For(env);
    private const string Url = "/api/v1/admin/arquivos";

    public static Task<HttpResponseMessage> UploadAsync(ApiClient api, byte[] data, string name, string mime, string purpose = "proof",
        Guid? key = null, bool idempotent = true, IDictionary<string, string>? fields = null)
    {
        var content = new MultipartFormDataContent();
        var f = new ByteArrayContent(data);
        f.Headers.ContentType = MediaTypeHeaderValue.Parse(mime);
        content.Add(f, "file", name);
        content.Add(new StringContent(purpose), "purpose");
        foreach (var (k, v) in fields ?? new Dictionary<string, string>()) content.Add(new StringContent(v), k);
        return api.SendAsync(HttpMethod.Post, Url, null, idempotent, key, content: content);
    }

    private static async Task<JsonNode> AcceptedAsync(HttpResponseMessage res)
    {
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == HttpStatusCode.Accepted, $"{(int)res.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage res, HttpStatusCode status, string code)
    {
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == status, $"esperado {(int)status}, obtido {(int)res.StatusCode}: {body}");
        Assert.Equal(code, (string?)JsonNode.Parse(body)!["code"]);
    }

    [Fact]
    public async Task NT_05_valid_files_go_through_quarantine_scan_and_metadata_removal_before_download()
    {
        var t = await env.Data.TenantAsync();
        var op = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        using var api = await _h.SignInAsync(op.Email);

        var samples = new (byte[] Data, string Name, string Mime, string Purpose)[]
        {
            (FileSamples.JpegWithExif(), "foto da entrega.JPG", "image/jpeg", "proof"),
            (FileSamples.PngWithText(), "../../etc/assinatura.png", "image/png", "incident"),
            (FileSamples.Pdf(), "comprovante.pdf", "application/pdf", "custody"),
        };
        var ids = new List<(string Id, byte[] Original, string Mime)>();
        foreach (var s in samples)
        {
            var view = await AcceptedAsync(await UploadAsync(api, s.Data, s.Name, s.Mime, s.Purpose));
            Assert.Equal("quarantined", (string?)view["state"]);
            Assert.Null(view["objectKey"]);
            var id = (string)view["id"]!;
            ids.Add((id, s.Data, s.Mime));
            // Quarentena bloqueia download.
            await AssertProblemAsync(await api.GetAsync($"{Url}/{id}/conteudo"), HttpStatusCode.Conflict, "ARQUIVO_PENDENTE");
        }
        var names = await env.QueryAsync(db => db.Files.Where(f => f.TenantId == t.TenantId).Select(f => f.SafeName).ToListAsync());
        Assert.Contains("foto da entrega.jpg", names);
        Assert.Contains("assinatura.png", names);

        await _h.Cycle.DrainAsync();

        foreach (var (id, original, mime) in ids)
        {
            var meta = await api.GetJsonAsync($"{Url}/{id}");
            Assert.Equal("clean", (string?)meta["state"]);
            var res = await api.GetAsync($"{Url}/{id}/conteudo");
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Equal(mime, res.Content.Headers.ContentType!.MediaType);
            Assert.Equal("attachment", res.Content.Headers.ContentDisposition!.DispositionType);
            Assert.True(res.Headers.CacheControl!.NoStore && res.Headers.CacheControl.Private);
            Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
            var bytes = await res.Content.ReadAsByteArrayAsync();
            Assert.Equal((string?)meta["sha256"], Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
            Assert.Equal((long)meta["sizeBytes"]!, bytes.Length);
            if (mime.StartsWith("image/"))
            {
                // EXIF/metadados removidos pelo reprocessamento.
                Assert.DoesNotContain(FileSamples.Marker, Encoding.Latin1.GetString(bytes));
                Assert.DoesNotContain("Exif", Encoding.Latin1.GetString(bytes));
                Assert.NotEqual(original, bytes);
            }
            else
            {
                Assert.Equal(original, bytes);
            }
        }
        var actions = await env.QueryAsync(db => db.Audit.Where(a => a.TenantId == t.TenantId && a.ResourceType == "file_asset")
            .Select(a => a.Action).ToListAsync());
        Assert.Equal(3, actions.Count(a => a == "file.upload"));
        Assert.Equal(3, actions.Count(a => a == "file.clean"));
        Assert.Equal(3, actions.Count(a => a == "file.download"));
    }

    [Fact]
    public async Task NT_05_invalid_dataset_is_rejected_with_normative_codes()
    {
        var t = await env.Data.TenantAsync();
        var op = await env.Data.UserAsync(t, "OS", [t.BranchA]);
        using var api = await _h.SignInAsync(op.Email);
        var png = FileSamples.PngWithText();

        // Extensão divergente do conteúdo, MIME divergente, executável disfarçado, tipo fora da finalidade.
        await AssertProblemAsync(await UploadAsync(api, png, "foto.pdf", "application/pdf"), HttpStatusCode.UnsupportedMediaType, "TIPO_NAO_SUPORTADO");
        await AssertProblemAsync(await UploadAsync(api, png, "foto.png", "image/jpeg"), HttpStatusCode.UnsupportedMediaType, "TIPO_NAO_SUPORTADO");
        await AssertProblemAsync(await UploadAsync(api, [.. "MZ"u8.ToArray(), 0x90, 0x00, 0x03, 0x00], "foto.png", "image/png"),
            HttpStatusCode.UnsupportedMediaType, "TIPO_NAO_SUPORTADO");
        await AssertProblemAsync(await UploadAsync(api, FileSamples.Csv(), "dados.csv", "text/csv", purpose: "proof"),
            HttpStatusCode.UnsupportedMediaType, "TIPO_NAO_SUPORTADO");
        await AssertProblemAsync(await UploadAsync(api, FileSamples.Csv(), "dados.exe", "application/octet-stream", purpose: "finance"),
            HttpStatusCode.UnsupportedMediaType, "TIPO_NAO_SUPORTADO");
        await AssertProblemAsync(await UploadAsync(api, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3], "corrompida.png", "image/png"),
            HttpStatusCode.UnsupportedMediaType, "TIPO_NAO_SUPORTADO");

        // Tamanho: imagem acima de 10 MiB, corpo acima do limite global, PDF com mais de 50 páginas.
        var big = new byte[10 * 1024 * 1024 + 1];
        png.AsSpan(0, 8).CopyTo(big);
        await AssertProblemAsync(await UploadAsync(api, big, "grande.png", "image/png"), HttpStatusCode.RequestEntityTooLarge, "ARQUIVO_GRANDE");
        var huge = new byte[17 * 1024 * 1024];
        "%PDF-"u8.CopyTo(huge);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await UploadAsync(api, huge, "enorme.pdf", "application/pdf")).StatusCode);
        await AssertProblemAsync(await UploadAsync(api, FileSamples.Pdf(51), "longo.pdf", "application/pdf"), HttpStatusCode.RequestEntityTooLarge, "ARQUIVO_GRANDE");

        // XLSX: bomba de descompressão, macro e fórmula; XLSX válido aceito na finalidade financeira.
        const string xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        await AssertProblemAsync(await UploadAsync(api, FileSamples.XlsxBomb(), "bomba.xlsx", xlsx, "finance"), HttpStatusCode.RequestEntityTooLarge, "ARQUIVO_GRANDE");
        await AssertProblemAsync(await UploadAsync(api, FileSamples.XlsxWithMacro(), "macro.xlsx", xlsx, "finance"), HttpStatusCode.UnsupportedMediaType, "TIPO_NAO_SUPORTADO");
        await AssertProblemAsync(await UploadAsync(api, FileSamples.Xlsx("<c r=\"A1\"><f>SUM(B1:B2)</f></c>"), "formula.xlsx", xlsx, "finance"),
            HttpStatusCode.UnsupportedMediaType, "TIPO_NAO_SUPORTADO");
        await AcceptedAsync(await UploadAsync(api, FileSamples.Xlsx(), "planilha.xlsx", xlsx, "finance"));

        // Contrato: finalidade inválida, campo desconhecido, sem chave de idempotência.
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(api, png, "foto.png", "image/png", purpose: "outro")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(api, png, "foto.png", "image/png",
            fields: new Dictionary<string, string> { ["path"] = "/tmp/x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(api, png, "foto.png", "image/png",
            fields: new Dictionary<string, string> { ["ownerType"] = "proof", ["ownerId"] = Guid.NewGuid().ToString() })).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await UploadAsync(api, png, "foto.png", "image/png", idempotent: false)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await UploadAsync(api, png, "foto.png", "image/png",
            fields: new Dictionary<string, string> { ["branchId"] = t.BranchB.ToString() })).StatusCode);

        // Idempotência: mesma chave e conteúdo → mesmo arquivo; conteúdo diferente → 409.
        var key = Guid.NewGuid();
        var first = await AcceptedAsync(await UploadAsync(api, png, "foto.png", "image/png", key: key));
        var again = await AcceptedAsync(await UploadAsync(api, png, "foto.png", "image/png", key: key));
        Assert.Equal((string?)first["id"], (string?)again["id"]);
        await AssertProblemAsync(await UploadAsync(api, FileSamples.JpegWithExif(), "foto.jpg", "image/jpeg", key: key), HttpStatusCode.Conflict, "CHAVE_REUTILIZADA");
        Assert.Equal(2, await env.QueryAsync(db => db.Files.CountAsync(f => f.TenantId == t.TenantId)));
    }

    [Fact]
    public async Task NT_05_eicar_is_rejected_by_scanner_and_never_served()
    {
        var t = await env.Data.TenantAsync();
        var op = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        using var api = await _h.SignInAsync(op.Email);
        var view = await AcceptedAsync(await UploadAsync(api, FileSamples.Eicar(), "eicar.csv", "text/csv", "finance"));
        var id = (string)view["id"]!;
        await AssertProblemAsync(await api.GetAsync($"{Url}/{id}/conteudo"), HttpStatusCode.Conflict, "ARQUIVO_PENDENTE");

        await _h.Service<ScanWorker>().RunOnceAsync();
        var meta = await api.GetJsonAsync($"{Url}/{id}");
        Assert.Equal("rejected", (string?)meta["state"]);
        await AssertProblemAsync(await api.GetAsync($"{Url}/{id}/conteudo"), HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        var f = await env.QueryAsync(db => db.Files.SingleAsync(x => x.Id == Guid.Parse(id)));
        Assert.Equal("malware", f.RejectReason);
        Assert.True(await env.QueryAsync(db => db.Outbox.AnyAsync(o => o.AggregateId == f.Id && o.EventType == "arquivo.rejeitado")));
    }

    [Fact]
    public async Task Scanner_unavailable_keeps_file_in_quarantine_with_backoff()
    {
        var t = await env.Data.TenantAsync();
        var op = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var down = M23Host.With(env, b => b.UseSetting("LogiFlow:Scanner:Port", "1"));
        using var api = await down.SignInAsync(op.Email);
        var id = Guid.Parse((string)(await AcceptedAsync(await UploadAsync(api, FileSamples.Csv(), "dados.csv", "text/csv", "finance")))["id"]!);
        await down.Service<ScanWorker>().RunOnceAsync();
        var f = await env.QueryAsync(db => db.Files.SingleAsync(x => x.Id == id));
        Assert.Equal("quarantined", f.State);
        Assert.Equal(1, f.ScanAttempts);
        Assert.True(Math.Abs((f.ScanAfter!.Value - (env.Clock.GetUtcNow() + TimeSpan.FromMinutes(1))).TotalMilliseconds) < 1);
        await AssertProblemAsync(await api.GetAsync($"{Url}/{id}/conteudo"), HttpStatusCode.Conflict, "ARQUIVO_PENDENTE");

        // Com o scanner de volta, a próxima varredura devida libera o arquivo.
        await env.MakeDueAsync("io.file_asset", "scan_after", id);
        await _h.Service<ScanWorker>().RunOnceAsync();
        Assert.Equal("clean", await env.QueryAsync(db => db.Files.Where(x => x.Id == id).Select(x => x.State).SingleAsync()));
    }

    [Fact]
    public async Task TE_23_02_download_requires_author_scope_and_current_grant()
    {
        var t = await env.Data.TenantAsync();
        var author = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var peer = await env.Data.UserAsync(t, "OS", allBranches: true);
        using var api = await _h.SignInAsync(author.Email);
        var id = (string)(await AcceptedAsync(await UploadAsync(api, FileSamples.Pdf(), "prova.pdf", "application/pdf")))["id"]!;
        await _h.Cycle.DrainAsync();
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync($"{Url}/{id}/conteudo")).StatusCode);

        // Upload temporário (sem dono) é restrito ao autor.
        using var other = await _h.SignInAsync(peer.Email);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Url}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Url}/{id}/conteudo")).StatusCode);

        // Vinculado a um dono, quem tem a capacidade da finalidade (comprovantes.download) passa a ler.
        await env.ExecAsync("UPDATE io.file_asset SET owner_type = 'proof', owner_id = {0} WHERE id = {1}", Guid.NewGuid(), Guid.Parse(id));
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync($"{Url}/{id}/conteudo")).StatusCode);
        await env.RevokeCapabilityAsync(t.Roles["OS"], "comprovantes.download");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Url}/{id}/conteudo")).StatusCode);

        // Revogação da capacidade do endpoint e do vínculo.
        await env.RevokeCapabilityAsync(t.Roles["OP"], "notificacoes.read-file");
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync($"{Url}/{id}/conteudo")).StatusCode);
        await env.GrantCapabilityAsync(t.Roles["OP"], "notificacoes.read-file");
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync($"{Url}/{id}/conteudo")).StatusCode);
        await env.ExecAsync("UPDATE iam.membership SET active = false WHERE id = {0}", author.Membership);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync($"{Url}/{id}/conteudo")).StatusCode);
    }

    [Fact]
    public async Task NT_23_correlation_id_flows_from_upload_command_to_scan_event()
    {
        var t = await env.Data.TenantAsync();
        var op = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        using var api = await _h.SignInAsync(op.Email);
        var correlation = Guid.NewGuid().ToString();

        var content = new MultipartFormDataContent();
        var f = new ByteArrayContent(FileSamples.Pdf());
        f.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");
        content.Add(f, "file", "doc.pdf");
        content.Add(new StringContent("proof"), "purpose");
        var req = new HttpRequestMessage(HttpMethod.Post, Url) { Content = content };
        req.Headers.Add("Origin", ApiFactory.Origin);
        req.Headers.Add("X-CSRF-Token", api.CsrfCookie());
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", api.AccessToken);
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        req.Headers.Add("X-Correlation-Id", correlation);
        var res = await api.Http.SendAsync(req);
        Assert.Equal(correlation, res.Headers.GetValues("X-Correlation-Id").Single());
        var id = Guid.Parse((string)(await res.Content.ReadFromJsonAsync<JsonNode>())!["id"]!);
        await _h.Cycle.DrainAsync();

        Assert.Equal(correlation, await env.QueryAsync(db => db.Files.Where(x => x.Id == id).Select(x => x.CorrelationId).SingleAsync()));
        var audits = await env.QueryAsync(db => db.Audit.Where(a => a.ResourceId == id).Select(a => new { a.Action, a.CorrelationId, a.ServiceActor }).ToListAsync());
        Assert.All(audits, a => Assert.Equal(correlation, a.CorrelationId));
        Assert.Contains(audits, a => a.Action == "file.upload");
        Assert.Contains(audits, a => a.Action == "file.clean" && a.ServiceActor == ScanWorker.Actor);
        var evt = await env.QueryAsync(db => db.Outbox.SingleAsync(o => o.AggregateId == id));
        Assert.Equal("arquivo.liberado", evt.EventType);
        Assert.Equal(correlation, evt.CorrelationId);
        Assert.Equal("done", evt.State);
    }
}
