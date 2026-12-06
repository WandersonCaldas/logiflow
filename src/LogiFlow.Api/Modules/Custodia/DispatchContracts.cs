using LogiFlow.Api.Infrastructure.Http;

namespace LogiFlow.Api.Modules.Custodia;

// =====================================================================================================================
// Interface PROVISÓRIA da expedição (PK-07) enquanto o PK-08 não entra na main. Espelha campo a campo o contrato
// congelado do PK-08 (Roteirizacao.IManifestRelease: GetForDispatchAsync/ActivateAsync, ManifestDispatchSnapshot e
// ManifestDispatchVolume), para que a ligação ao contrato real seja um adaptador trivial e esta interface possa ser
// removida. Regras do contrato (RN-15-02/RN-13-01): o romaneio FECHADO autoriza a conferência; a liberação chama
// ActivateAsync na MESMA transação que move a posse depósito → entregador de todos os volumes; revisão diferente da
// conferida → 409 (romaneio reaberto/regenerado). Nenhum método confirma a transação.
//
// Ramo produtivo fechado: sem PK-08 registra-se <see cref="ClosedDispatchManifests"/> — nenhum romaneio existe (404),
// logo nenhuma expedição é aberta. O teste de contrato registra uma implementação simulada.
// =====================================================================================================================

/// <summary>Volume esperado na conferência de saída (espelho de ManifestDispatchVolume).</summary>
public sealed record DispatchManifestVolume(Guid VolumeId, Guid ShipmentId, Guid ClientId, string Code, Guid StopId, int StopOrdinal);

/// <summary>Snapshot do romaneio fechado para a expedição (espelho de ManifestDispatchSnapshot).</summary>
public sealed record DispatchManifest(
    Guid ManifestId, string Number, int Revision, long Version, string Status, Guid RouteId, Guid BranchId, Guid StartDepotId, Guid EndDepotId,
    Guid CourierId, Guid VehicleId, DateTimeOffset WindowStart, DateTimeOffset WindowEnd, IReadOnlyList<DispatchManifestVolume> Volumes,
    bool PickupOnly);

public interface IDispatchManifests
{
    /// <summary>Romaneio fechado visível no escopo (404 fora dele; 409 ESTADO_INVALIDO se não estiver fechado).</summary>
    Task<DispatchManifest> GetForDispatchAsync(Guid manifestId, CancellationToken ct);

    /// <summary>closed + revisão corrente → executing; rota → executing. Revisão diferente → 409. Não confirma a transação.</summary>
    Task ActivateAsync(Guid manifestId, int revision, DateTimeOffset occurredAt, Guid? dispatchId, CancellationToken ct);
}

/// <summary>Ramo fechado até a integração com o PK-08: não há romaneios.</summary>
public sealed class ClosedDispatchManifests : IDispatchManifests
{
    public Task<DispatchManifest> GetForDispatchAsync(Guid manifestId, CancellationToken ct) => throw Errors.NotFound();

    public Task ActivateAsync(Guid manifestId, int revision, DateTimeOffset occurredAt, Guid? dispatchId, CancellationToken ct) =>
        throw Errors.State("Romaneios ainda não estão disponíveis para liberação.");
}
