namespace LogiFlow.Api.Modules.Cadastros;

// =====================================================================================================================
// Contratos estáveis do PK-03 para os pacotes seguintes (PK-04 núcleo, PK-05 tarifas, PK-08 planejamento,
// PK-09 execução, PK-11 SLA). Todas as consultas rodam no escopo RLS da unidade de trabalho corrente; nenhum método
// muda estado. Os "probes" são pontos de extensão: o pacote dono da operação registra a implementação
// (services.AddScoped<IProbe, Impl>()) e o PK-03 os consulta antes de inativar/retirar vínculo. Sem implementação
// registrada o ramo produtivo fica fechado (nenhuma dependência é reportada).
// =====================================================================================================================

/// <summary>Dependência escopada devolvida em 409 DEPENDENCIA_ATIVA (somente o que o ator pode ver).</summary>
public sealed record CadastroDependency(string Type, Guid? Id, string? Label, int Count = 1);

/// <summary>Operações abertas que impedem retirar a associação cliente × filial (M04) — PK-04/PK-07 implementam.</summary>
public interface IClientDependencyProbe
{
    Task<IReadOnlyList<CadastroDependency>> ForClientBranchAsync(Guid clientId, Guid branchId, CancellationToken ct);
}

/// <summary>Reservas/rotas ativas que impedem inativar entregador ou veículo (M05) — PK-08 implementa.</summary>
public interface IFleetDependencyProbe
{
    Task<IReadOnlyList<CadastroDependency>> ForCourierAsync(Guid courierId, CancellationToken ct);
    Task<IReadOnlyList<CadastroDependency>> ForVehicleAsync(Guid vehicleId, CancellationToken ct);
}

/// <summary>
/// RN-05-02: rotas publicadas/ativas que colidem com um bloqueio do recurso no intervalo. O bloqueio só é confirmado
/// após replanejamento; a resposta 409 lista as rotas (type "route"). PK-08 implementa.
/// </summary>
public interface IRouteConflictProbe
{
    Task<IReadOnlyList<CadastroDependency>> ConflictsAsync(Guid? courierId, Guid? vehicleId, DateTimeOffset startAt,
        DateTimeOffset endAt, CancellationToken ct);
}

// ---------------------------------------------------------------------------------------------------- consultas

/// <summary>Fotografia de cliente para pedidos (M09/M10) e tarifas (M07).</summary>
/// <param name="BillingTrigger">Condição efetiva: a do cliente ou, se ausente, a da política da empresa vigente.</param>
/// <param name="ContactRestricted">Restrição LGPD (M24): não usar e-mail/documento de cobrança em comunicações.</param>
public sealed record ClientSnapshot(
    Guid Id, string Code, string Name, bool Active, bool PortalEnabled, Guid? DefaultBranchId,
    IReadOnlyList<Guid> BranchIds, string BillingTrigger, bool ContactRestricted);

public interface IClientCatalog
{
    /// <summary>Cliente visível no escopo corrente ou null.</summary>
    Task<ClientSnapshot?> FindAsync(Guid clientId, CancellationToken ct);

    /// <summary>RN-04-01/permissoes.md: nova operação exige cliente ativo e associação ativa com filial ativa.</summary>
    Task<bool> CanOrderAsync(Guid clientId, Guid branchId, CancellationToken ct);
}

/// <summary>Versão de serviço resolvida (snapshot capturado no aceite; PK-05 referencia o ID da versão).</summary>
public sealed record ServiceSnapshot(
    Guid Id, string Code, string Name, int Revision, string Kind, decimal MaxVolumeKg, decimal MaxShipmentKg,
    decimal MaxCubicM, int MaxVolumes, bool ContactRequired, IReadOnlyList<string> ProofKinds, int MaxAttempts,
    Guid SlaPolicyId, DateTimeOffset EffectiveAt, bool Active);

public interface IServiceCatalog
{
    /// <summary>Linha de versão pelo ID (qualquer estado), ou null.</summary>
    Task<ServiceSnapshot?> FindVersionAsync(Guid serviceVersionId, CancellationToken ct);

    /// <summary>Versão vigente do código no instante (última com effectiveAt ≤ at). Inativa = encerrado.</summary>
    Task<ServiceSnapshot?> ResolveAsync(string code, DateTimeOffset at, CancellationToken ct);

    /// <summary>Todas as versões do código em ordem de vigência (histórico para comparação no aceite).</summary>
    Task<IReadOnlyList<ServiceSnapshot>> VersionsAsync(string code, CancellationToken ct);
}

/// <summary>Política de SLA resolvida com o calendário vigente fixado (RN-20-01).</summary>
public sealed record SlaPolicySnapshot(
    Guid Id, string Code, int Revision, string Mode, int Minutes, int AlertMinutes, IReadOnlyList<string> PauseCodes,
    DateTimeOffset EffectiveAt, CalendarSnapshot Calendar)
{
    /// <summary>Vencimento a partir do início no fuso da filial (prazo original).</summary>
    public DateTimeOffset DueAt(DateTimeOffset start, TimeZoneInfo zone) => BusinessCalendar.DueAt(start, Minutes, Mode, Calendar, zone);
}

public interface ISlaPolicyCatalog
{
    /// <summary>
    /// Resolve a versão vigente no instante para o código da política referenciada e fixa o calendário vigente do
    /// código do calendário no mesmo instante. Versões posteriores não alteram o resultado de instantes anteriores.
    /// </summary>
    Task<SlaPolicySnapshot?> ResolveAsync(Guid policyId, DateTimeOffset at, CancellationToken ct);
}

public interface ICalendarCatalog
{
    /// <summary>Versão vigente no instante do código do calendário referenciado (a própria linha se nenhuma vigente).</summary>
    Task<CalendarSnapshot?> ResolveAsync(Guid calendarId, DateTimeOffset at, CancellationToken ct);
}

/// <summary>Parâmetros operacionais vigentes (M25, SettingsInput). Decimais tipados.</summary>
public sealed record SettingsSnapshot(
    int Revision, bool AllowCoverageException, int RedeliveryRequestHours, int MaxExtraAttempts, int MaxBackdateHours,
    string BillingTrigger, int BulkLimit, decimal TravelFactor, decimal TravelSpeedKmh, int DefaultStopMinutes);

public interface IOperationalSettings
{
    Task<SettingsSnapshot> ResolveAsync(DateTimeOffset at, CancellationToken ct);
}

/// <summary>Motivo resolvido para nova ocorrência (snapshot persistido junto do código, RN-25-02).</summary>
public sealed record ReasonSnapshot(
    Guid Id, string Code, int Revision, string Category, int Severity, string Label, string? PublicLabel,
    bool RequiresEvidence, bool BlocksProgress, bool Active);

public interface IReasonCatalog
{
    /// <summary>Motivo pelo código estável; inativos retornam com Active=false (não selecionáveis em novas ocorrências).</summary>
    Task<ReasonSnapshot?> ResolveAsync(string code, CancellationToken ct);
}

/// <summary>Resultado da checagem de disponibilidade (M05) para atribuição (PK-08).</summary>
/// <param name="Reason">inactive, blocked, no-window, outside-window ou null quando disponível.</param>
public sealed record AvailabilityCheck(bool Available, string? Reason);

public interface IFleetAvailability
{
    /// <summary>Entregador ou veículo livre no intervalo segundo janelas e bloqueios ativos (bloqueio prevalece).</summary>
    Task<AvailabilityCheck> CheckAsync(Guid? courierId, Guid? vehicleId, DateTimeOffset startAt, DateTimeOffset endAt, CancellationToken ct);

    /// <summary>TE-05-02: carga cabe no veículo (peso, cubagem e quantidade). Retorna os limites violados.</summary>
    Task<IReadOnlyList<string>> CapacityViolationsAsync(Guid vehicleId, Load load, CancellationToken ct);
}

/// <summary>Entrada da consulta de elegibilidade (EP-06-04/05) já validada sintaticamente.</summary>
public sealed record EligibilityRequest(
    Guid ClientId, Guid? BranchId, Organizacao.AddressInput Address, Guid ServiceId, IReadOnlyList<VolumeInput>? Volumes,
    int? ExpectedVolumes, string Operation, WindowInput? Window);

public interface IEligibilityService
{
    /// <summary>
    /// Ensaio de cobertura (RN-06-01/02): resolve a versão vigente do serviço pelo código, a área de menor faixa, os
    /// limites e a janela. <paramref name="clientPortal"/> omite área interna e privilégios de exceção.
    /// </summary>
    Task<EligibilityView> CheckAsync(EligibilityRequest request, bool clientPortal, CancellationToken ct);
}
