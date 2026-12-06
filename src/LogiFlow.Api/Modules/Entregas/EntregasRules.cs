using LogiFlow.Api.Modules.Operacao;

namespace LogiFlow.Api.Modules.Entregas;

public static class AttemptOutcomes
{
    public const string Success = "success";
    public const string Failure = "failure";
    public const string Reversal = "reversal";
    public static readonly IReadOnlyList<string> All = [Success, Failure, Reversal];
}

/// <summary>IncidentStatus (tipos.md).</summary>
public static class IncidentStates
{
    public const string Open = "open";
    public const string InAnalysis = "in-analysis";
    public const string AwaitingClient = "awaiting-client";
    public const string Resolved = "resolved";
    public const string Reopened = "reopened";
    public static readonly IReadOnlyList<string> All = [Open, InAnalysis, AwaitingClient, Resolved, Reopened];
}

public static class IncidentActions
{
    public const string Assign = "assign";
    public const string Publish = "publish";
    public const string Resolve = "resolve";
    public const string Reopen = "reopen";
    public const string AwaitClient = "await-client";
    public static readonly IReadOnlyList<string> All = [Assign, Publish, Resolve, Reopen, AwaitClient];
}

public static class CorrectionStates
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public static readonly IReadOnlyList<string> All = [Pending, Approved, Rejected];
}

/// <summary>ProofStatus (tipos.md).</summary>
public static class ProofStates
{
    public const string Draft = "draft";
    public const string Validated = "validated";
    public const string Linked = "linked";
    public const string Published = "published";
    public const string Invalidated = "invalidated";
    public static readonly IReadOnlyList<string> All = [Draft, Validated, Linked, Published, Invalidated];
}

public static class ProofKinds
{
    public const string Delivery = "delivery";
    public const string Return = "return";
    public static readonly IReadOnlyList<string> All = [Delivery, Return];
}

public static class ProofMethods
{
    public const string Manual = "manual";
    public const string Photo = "photo";
    public const string Signature = "signature";
    public const string Document = "document";
    public static readonly IReadOnlyList<string> All = [Manual, Photo, Signature, Document];
}

public static class ReverseKinds
{
    public const string Redelivery = "redelivery";
    public const string Return = "return";
    public const string Loss = "loss";
    public static readonly IReadOnlyList<string> All = [Redelivery, Return, Loss];
}

/// <summary>ReverseStatus (tipos.md).</summary>
public static class ReverseStates
{
    public const string Requested = "requested";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Scheduled = "scheduled";
    public const string Executing = "executing";
    public const string Partial = "partial";
    public const string Completed = "completed";
    public const string Canceled = "canceled";
    public static readonly IReadOnlyList<string> All = [Requested, Approved, Rejected, Scheduled, Executing, Partial, Completed, Canceled];
    public static bool Closed(string s) => s is Rejected or Completed or Canceled;
}

public static class ReverseVolumeStates
{
    public const string Pending = "pending";
    public const string Scheduled = "scheduled";
    public const string Delivered = "delivered";
    public const string Returned = "returned";
    public const string Lost = "lost";
    public const string Released = "released";
    public static readonly IReadOnlyList<string> All = [Pending, Scheduled, Delivered, Returned, Lost, Released];
    public static bool Resolved(string s) => s is Delivered or Returned or Lost;
}

/// <summary>Regras puras de M16–M19 (transições, limites e desfechos), cobertas por testes unitários.</summary>
public static class EntregasRules
{
    // ---------------------------------------------------------------- M16

    /// <summary>Encomenda ativa para resultado de entrega: aceita, não cancelada e não encerrada por completo.</summary>
    public static bool ShipmentActive(string trackingState) =>
        trackingState is ShipmentStates.Accepted or ShipmentStates.InOperation;

    /// <summary>
    /// Limite de tentativas (D02): tentativas de sucesso/insucesso vigentes (sem as compensadas) contra o máximo do
    /// serviço acrescido das tentativas concedidas pela supervisão nas tratativas aprovadas.
    /// </summary>
    public static bool LimitReached(int effectiveAttempts, int serviceMax, int granted) => effectiveAttempts >= Math.Max(1, serviceMax) + Math.Max(0, granted);

    /// <summary>
    /// Desfecho da parada quando todos os volumes designados têm resultado (inclusive insucesso): executada se todos
    /// foram entregues; sem sucesso nos demais casos. Null enquanto algum volume não tiver resultado.
    /// </summary>
    public static string? StopOutcome(IReadOnlyCollection<(bool HasResult, bool Delivered)> volumes)
    {
        if (volumes.Count == 0 || volumes.Any(v => !v.HasResult)) return null;
        return volumes.All(v => v.Delivered) ? "executed" : "failed";
    }

    /// <summary>
    /// Desfecho terminal da encomenda (detalhes operacionais do M16): entregue integral conta na pontualidade; retorno
    /// integral, perda ou misto terminal encerram fora do denominador de pontualidade. Null enquanto houver pendência.
    /// </summary>
    public static (string Outcome, bool OnTimeEligible)? TerminalOutcome(IReadOnlyCollection<string> volumeStates)
    {
        if (volumeStates.Count == 0 || !volumeStates.All(VolumeStates.Terminal)) return null;
        if (volumeStates.All(s => s == VolumeStates.Delivered)) return ("delivered", true);
        if (volumeStates.All(s => s == VolumeStates.Returned)) return ("returned", false);
        if (volumeStates.All(s => s == VolumeStates.Lost)) return ("lost", false);
        return ("mixed", false);
    }

    /// <summary>Chave canônica de um conjunto de volumes (ordenado, sem repetição).</summary>
    public static string VolumeKey(IEnumerable<Guid> ids) => string.Join(',', ids.Distinct().OrderBy(x => x).Select(x => x.ToString("N")));

    // ---------------------------------------------------------------- M17

    /// <summary>Transição da ocorrência por ação (estados e transições do M17). Null = ação não permitida no estado.</summary>
    public static string? IncidentNext(string status, string action) => (status, action) switch
    {
        (IncidentStates.Resolved, IncidentActions.Reopen) => IncidentStates.Reopened,
        (IncidentStates.Resolved, _) => null,
        (_, IncidentActions.Reopen) => null,
        (_, IncidentActions.Assign) => IncidentStates.InAnalysis,
        (IncidentStates.AwaitingClient, IncidentActions.AwaitClient) => null,
        (_, IncidentActions.AwaitClient) => IncidentStates.AwaitingClient,
        (_, IncidentActions.Resolve) => IncidentStates.Resolved,
        (_, IncidentActions.Publish) => status,
        _ => null,
    };

    // ---------------------------------------------------------------- M18

    /// <summary>Comprovante pode ser invalidado diretamente (motivo) somente antes do vínculo.</summary>
    public static bool ProofDirectlyInvalidable(string status) => status is ProofStates.Draft or ProofStates.Validated;

    /// <summary>Tipo de anexo aceito pelo método: foto/assinatura digitalizada são imagens; documento é PDF.</summary>
    public static bool MethodAccepts(string method, string mime) => method switch
    {
        ProofMethods.Photo or ProofMethods.Signature => mime is "image/jpeg" or "image/png",
        ProofMethods.Document => mime == "application/pdf",
        ProofMethods.Manual => mime is "image/jpeg" or "image/png" or "application/pdf",
        _ => false,
    };

    /// <summary>
    /// Formatos exigidos pelo serviço (D02): o método precisa estar entre os aceitos; manual dispensa arquivo, os demais
    /// exigem ao menos um anexo compatível.
    /// </summary>
    public static string? ProofProblem(string method, IReadOnlyCollection<string> serviceKinds, IReadOnlyCollection<string> fileMimes)
    {
        if (!serviceKinds.Contains(method))
            return $"O serviço aceita comprovante por {string.Join(", ", serviceKinds.Select(MethodLabel))}.";
        if (method != ProofMethods.Manual && fileMimes.Count == 0) return $"Comprovante por {MethodLabel(method)} exige ao menos um arquivo.";
        if (fileMimes.Any(m => !MethodAccepts(method, m))) return "Há arquivo incompatível com o método do comprovante.";
        return null;
    }

    public static string MethodLabel(string method) => method switch
    {
        ProofMethods.Manual => "registro manual",
        ProofMethods.Photo => "foto",
        ProofMethods.Signature => "assinatura",
        ProofMethods.Document => "documento",
        _ => method,
    };

    // ---------------------------------------------------------------- M19

    /// <summary>Decisão somente sobre tratativa solicitada.</summary>
    public static bool CanDecide(string status) => status == ReverseStates.Requested;

    /// <summary>Programação de nova janela: reentrega aprovada ou já programada.</summary>
    public static bool CanSchedule(string kind, string status) =>
        kind == ReverseKinds.Redelivery && status is ReverseStates.Approved or ReverseStates.Scheduled;

    /// <summary>Cancelamento antes de movimento: solicitada, aprovada ou programada (sem volume resolvido).</summary>
    public static bool CanCancel(string status, bool anyResolved) =>
        !anyResolved && status is ReverseStates.Requested or ReverseStates.Approved or ReverseStates.Scheduled;

    /// <summary>Confirmação de devolução: devolução aprovada/programada/em execução/parcial.</summary>
    public static bool CanConfirmReturn(string kind, string status) =>
        kind == ReverseKinds.Return && status is ReverseStates.Approved or ReverseStates.Scheduled or ReverseStates.Executing or ReverseStates.Partial;

    /// <summary>Estado da tratativa a partir dos volumes: todos resolvidos → concluída; algum resolvido → parcial.</summary>
    public static string Progress(string current, IReadOnlyCollection<string> volumeStates)
    {
        var active = volumeStates.Where(s => s != ReverseVolumeStates.Released).ToList();
        if (active.Count == 0) return current;
        if (active.All(ReverseVolumeStates.Resolved)) return ReverseStates.Completed;
        if (active.Any(ReverseVolumeStates.Resolved)) return ReverseStates.Partial;
        return current;
    }

    /// <summary>Solicitação de reentrega pelo cliente dentro da janela configurada (D02: 48 h) após o insucesso.</summary>
    public static bool WithinRedeliveryWindow(DateTimeOffset failedAt, DateTimeOffset now, int hours) => now <= failedAt.AddHours(hours);
}
