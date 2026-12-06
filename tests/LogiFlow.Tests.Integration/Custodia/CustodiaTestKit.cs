using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Roteirizacao;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Operacao;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Custodia;

/// <summary>Volume fictício de encomenda aceita: id e código opaco.</summary>
public sealed record Vol(Guid Id, string Code, Guid ShipmentId);

/// <summary>Preparação dos testes do PK-07 (dados 100% fictícios).</summary>
public static class CustodiaTestKit
{
    /// <summary>Encomenda aceita no portal administrativo e os seus volumes.</summary>
    public static async Task<IReadOnlyList<Vol>> VolumesAsync(OpsScenario s, string reference, int volumes = 2, Guid? clientId = null, Guid? branchId = null)
    {
        var accepted = await AcceptedShipmentAsync(s, reference, volumes, clientId, branchId);
        var sid = Id(accepted);
        return accepted["volumes"]!.AsArray().Select(v => new Vol(Guid.Parse((string)v!["id"]!), (string)v["code"]!, sid)).ToList();
    }

    public static async Task<JsonNode> VolumeAsync(ApiClient api, Guid id) => await api.GetJsonAsync($"/api/v1/admin/custodia/volumes/{id}");

    public static async Task<HttpResponseMessage> ReceiveAsync(ApiClient api, Guid volumeId, Guid depotId, DateTimeOffset at, string condition = "ok",
        string? ifMatch = null, Guid? key = null, Guid? sourceMovementId = null)
    {
        ifMatch ??= Tag(await VolumeAsync(api, volumeId));
        return await api.PostAsync($"/api/v1/admin/custodia/volumes/{volumeId}/receber",
            new { depotId, sourceMovementId, occurredAt = at, condition }, key: key, ifMatch: ifMatch);
    }

    public static async Task<JsonNode> ReceivedAsync(ApiClient api, Guid volumeId, Guid depotId, DateTimeOffset at, string condition = "ok") =>
        await (await ReceiveAsync(api, volumeId, depotId, at, condition)).JsonAsync(HttpStatusCode.OK);

    public static async Task<JsonNode> MovementsAsync(ApiClient api, Guid volumeId) =>
        await api.GetJsonAsync($"/api/v1/admin/custodia/volumes/{volumeId}/movimentos");

    /// <summary>Evidência de custódia limpa enviada pelo vínculo (Arrange direto: o upload real passa pelo scanner).</summary>
    public static async Task<Guid> EvidenceAsync(TestEnvironment env, TenantSeed t, Guid uploader, Guid? branchId = null)
    {
        var id = Guid.CreateVersion7();
        await env.Data.ExecuteAsync(db =>
        {
            db.Files.Add(new FileAsset
            {
                Id = id, TenantId = t.TenantId, BranchId = branchId, UploaderId = uploader, Purpose = "custody", ObjectKey = $"test/evidencia/{id}",
                Sha256 = new string('a', 64), SizeBytes = 10, Mime = "image/png", SafeName = "evidencia.png", State = "clean",
            });
            return Task.CompletedTask;
        });
        return id;
    }
}

/// <summary>
/// Decorador do contrato real do PK-08 (IManifestRelease) para injetar falha na ativação do romaneio e provar que a
/// liberação desfaz a mudança de posse (TE-13-01).
/// </summary>
public sealed class FailingManifestRelease(ManifestService inner) : IManifestRelease
{
    public static volatile bool Fail;

    public Task<ManifestDispatchSnapshot> GetForDispatchAsync(Guid manifestId, CancellationToken ct) => inner.GetForDispatchAsync(manifestId, ct);

    public Task ActivateAsync(Guid manifestId, int revision, DateTimeOffset occurredAt, Guid? dispatchId, CancellationToken ct) =>
        Fail ? throw new InvalidOperationException("Falha injetada na ativação do romaneio.") : inner.ActivateAsync(manifestId, revision, occurredAt, dispatchId, ct);
}
