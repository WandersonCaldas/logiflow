using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Custodia;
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
/// Implementação simulada do contrato de liberação de romaneio (espelho do IManifestRelease do PK-08) para o teste de
/// contrato da expedição enquanto o PK-08 não entra na main.
/// </summary>
public sealed class FakeManifests : IDispatchManifests
{
    private readonly ConcurrentDictionary<Guid, DispatchManifest> _items = new();
    public ConcurrentBag<(Guid Manifest, Guid? Dispatch)> Activated { get; } = [];
    public bool FailActivate { get; set; }

    public DispatchManifest Add(Guid branchId, Guid depotId, Guid courierId, Guid vehicleId, IReadOnlyList<Vol> volumes, int revision = 1, string status = "closed")
    {
        var id = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;
        var m = new DispatchManifest(id, "ROM-" + id.ToString("N")[..6].ToUpperInvariant(), revision, 3, status, Guid.CreateVersion7(), branchId, depotId,
            depotId, courierId, vehicleId, now, now.AddHours(8),
            volumes.Select((v, i) => new DispatchManifestVolume(v.Id, v.ShipmentId, Guid.Empty, v.Code, Guid.CreateVersion7(), i + 1)).ToList(), volumes.Count == 0);
        _items[id] = m;
        return m;
    }

    public void Reopen(Guid id) => _items[id] = _items[id] with { Revision = _items[id].Revision + 1 };

    public DispatchManifest Get(Guid id) => _items[id];

    public Task<DispatchManifest> GetForDispatchAsync(Guid manifestId, CancellationToken ct)
    {
        if (!_items.TryGetValue(manifestId, out var m)) throw Errors.NotFound();
        if (m.Status != "closed") throw Errors.State("Somente romaneio fechado autoriza a conferência de saída.");
        return Task.FromResult(m);
    }

    public Task ActivateAsync(Guid manifestId, int revision, DateTimeOffset occurredAt, Guid? dispatchId, CancellationToken ct)
    {
        if (FailActivate) throw new InvalidOperationException("Falha injetada na ativação do romaneio.");
        var m = _items[manifestId];
        if (m.Status != "closed") throw Errors.State("Somente romaneio fechado pode ser liberado.");
        if (m.Revision != revision) throw Errors.State("O romaneio foi reaberto ou regenerado.");
        _items[manifestId] = m with { Status = "executing" };
        Activated.Add((manifestId, dispatchId));
        return Task.CompletedTask;
    }
}
