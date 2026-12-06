using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Operacao;

namespace LogiFlow.Api.Modules.Custodia;

/// <summary>Status da sessão de conciliação física (ops.reconciliation).</summary>
public static class ReconciliationStates
{
    public const string Open = "open";
    public const string Resolved = "resolved";
    public static readonly IReadOnlyList<string> All = [Open, Resolved];
}

/// <summary>Resultado por volume/código na conferência (M12/M13).</summary>
public static class ScanResults
{
    public const string Ok = "ok";
    public const string Missing = "missing";
    public const string Unexpected = "unexpected";
    public const string Duplicate = "duplicate";
    public const string Damaged = "damaged";
    public static readonly IReadOnlyList<string> All = [Ok, Missing, Unexpected, Duplicate, Damaged];
}

/// <summary>ReconciliationResolution.decision (tipos.md).</summary>
public static class Decisions
{
    public const string AcceptCount = "accept-count";
    public const string KeepBlocked = "keep-blocked";
    public const string Release = "release";
    public const string ResolveLoss = "resolve-loss";
    public static readonly IReadOnlyList<string> All = [AcceptCount, KeepBlocked, Release, ResolveLoss];
}

/// <summary>Status da expedição (ops.dispatch).</summary>
public static class DispatchStates
{
    public const string Open = "open";
    public const string Checked = "checked";
    public const string Released = "released";
    public const string Canceled = "canceled";
    public static readonly IReadOnlyList<string> All = [Open, Checked, Released, Canceled];
}

/// <summary>TransferStatus (tipos.md).</summary>
public static class TransferStates
{
    public const string Prepared = "prepared";
    public const string InTransit = "in-transit";
    public const string Partial = "partial";
    public const string Received = "received";
    public const string ClosedWithDiscrepancy = "closed-with-discrepancy";
    public const string Canceled = "canceled";
    public static readonly IReadOnlyList<string> All = [Prepared, InTransit, Partial, Received, ClosedWithDiscrepancy, Canceled];
    public static bool Arriving(string s) => s is InTransit or Partial;
}

/// <summary>Status do item da transferência (ops.transfer_volume).</summary>
public static class TransferVolumeStates
{
    public const string Planned = "planned";
    public const string InTransit = "in-transit";
    public const string Received = "received";
    public const string Resolved = "resolved";
    public static readonly IReadOnlyList<string> All = [Planned, InTransit, Received, Resolved];
}

/// <summary>Motivo estável do bloqueio de volume em disputa.</summary>
public static class BlockReasons
{
    public const string Damaged = "damaged";
    public const string Unexpected = "unexpected";
    public const string Missing = "missing";
    public const string Transfer = "transfer";
    public static readonly IReadOnlyList<string> All = [Damaged, Unexpected, Missing, Transfer];
}

/// <summary>Volume esperado numa conferência (id e código opaco).</summary>
public sealed record ExpectedVolume(Guid VolumeId, string Code);

/// <summary>Divergência agregada (DispatchDetail.discrepancies / TransferDetail.discrepancies).</summary>
public sealed record Discrepancy(string? Code, string Reason, int Count);

/// <summary>Resultado puro da comparação esperado × lido.</summary>
/// <param name="Expected">Resultado de cada esperado: ok, missing ou damaged.</param>
/// <param name="Unexpected">Códigos válidos lidos fora da lista esperada (uma vez cada).</param>
/// <param name="Duplicates">Códigos válidos lidos mais de uma vez e a quantidade de leituras extras.</param>
/// <param name="Invalid">Leituras fora do formato dos códigos opacos (contadas, nunca retidas).</param>
public sealed record ScanComparison(
    IReadOnlyList<(ExpectedVolume Volume, string Result)> Expected, IReadOnlyList<string> Unexpected,
    IReadOnlyList<(string Code, int Extra)> Duplicates, int Invalid)
{
    public bool Exact => Expected.All(e => e.Result == ScanResults.Ok) && Unexpected.Count == 0 && Duplicates.Count == 0 && Invalid == 0;
}

/// <summary>Regras puras do PK-07 (M12 conferência/compensação, M13 expedição/transferência).</summary>
public static class CustodiaRules
{
    /// <summary>Limite de leituras por comando (estação de leitura e lotes): 2× o maior lote operacional.</summary>
    public const int MaxScans = 1000;

    public const int MaxVolumes = 500;

    /// <summary>Tolerância de relógio para ocorrido no futuro (dispositivo adiantado).</summary>
    public static readonly TimeSpan FutureSkew = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Ações que admitem compensação direta (RN-12-03). As demais têm efeitos downstream (coleta recolhida,
    /// transferência embarcada/recebida, romaneio em execução) e exigem a reversão no módulo dono primeiro.
    /// </summary>
    public static readonly IReadOnlySet<string> Reversible = new HashSet<string>(StringComparer.Ordinal)
    {
        "depot-receive", "depot-sort", "reconciliation-accept",
    };

    /// <summary>Compara esperados e leituras: ausente, excedente, duplicado e avariado aparecem separados (RN-13-02).</summary>
    public static ScanComparison Compare(IReadOnlyList<ExpectedVolume> expected, IEnumerable<string?> scans, IEnumerable<string?>? damaged = null)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var order = new List<string>();
        var invalid = 0;
        foreach (var raw in scans)
        {
            var code = OperacaoRules.NormalizeScan(raw);
            if (code is null)
            {
                invalid++;
                continue;
            }
            if (counts.TryGetValue(code, out var n)) counts[code] = n + 1;
            else
            {
                counts[code] = 1;
                order.Add(code);
            }
        }
        var damagedSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in damaged ?? [])
        {
            var code = OperacaoRules.NormalizeScan(raw);
            if (code is null) invalid++;
            else damagedSet.Add(code);
        }
        // Avariado também conta como lido (o volume está presente, porém avariado).
        foreach (var code in damagedSet.Where(c => !counts.ContainsKey(c)))
        {
            counts[code] = 1;
            order.Add(code);
        }
        var expectedCodes = new HashSet<string>(expected.Select(e => e.Code), StringComparer.Ordinal);
        var results = expected.Select(e => (e, damagedSet.Contains(e.Code) ? ScanResults.Damaged
            : counts.ContainsKey(e.Code) ? ScanResults.Ok : ScanResults.Missing)).ToList();
        var unexpected = order.Where(c => !expectedCodes.Contains(c)).ToList();
        var duplicates = order.Where(c => counts[c] > 1).Select(c => (c, counts[c] - 1)).ToList();
        return new ScanComparison(results, unexpected, duplicates, invalid);
    }

    /// <summary>
    /// Estado agregado da transferência após saída (RN-13-03): todos recebidos → received; todos recebidos ou tratados
    /// com ao menos um tratado → closed-with-discrepancy; algum recebido/tratado → partial; senão in-transit.
    /// </summary>
    public static string TransferStatus(IReadOnlyCollection<string> itemStates)
    {
        if (itemStates.Count == 0) return TransferStates.InTransit;
        var received = itemStates.Count(s => s == TransferVolumeStates.Received);
        var resolved = itemStates.Count(s => s == TransferVolumeStates.Resolved);
        if (received == itemStates.Count) return TransferStates.Received;
        if (received + resolved == itemStates.Count) return TransferStates.ClosedWithDiscrepancy;
        return received + resolved > 0 ? TransferStates.Partial : TransferStates.InTransit;
    }

    /// <summary>Conferência: aberta ou conferida (nova leitura substitui a anterior).</summary>
    public static bool CanCheck(string s) => s is DispatchStates.Open or DispatchStates.Checked;

    /// <summary>Cancelamento da abertura: aberta ou conferida.</summary>
    public static bool CanCancelDispatch(string s) => s is DispatchStates.Open or DispatchStates.Checked;

    /// <summary>
    /// Ocorrido de comando físico: até <see cref="FutureSkew"/> no futuro e no máximo <paramref name="maxBackdateHours"/>
    /// no passado (política M25). A comparação com o último evento físico do volume fica no livro de custódia.
    /// </summary>
    public static DateTimeOffset OccurredAt(DateTimeOffset? at, DateTimeOffset now, int maxBackdateHours, string field = "/occurredAt")
    {
        if (at is not { } v) throw Errors.Field(field, "obrigatorio", "Informe o horário do evento.");
        if (v > now + FutureSkew) throw Errors.Field(field, "futuro", "O horário do evento não pode estar no futuro.");
        if (v < now - TimeSpan.FromHours(maxBackdateHours))
            throw Errors.Field(field, "retroativo", $"Registro retroativo limitado a {maxBackdateHours} h.");
        return v;
    }

    /// <summary>Posição interna de triagem: 1 a 60 caracteres imprimíveis, aparados.</summary>
    public static string SortingLabel(string? raw)
    {
        var v = (raw ?? "").Trim();
        if (v.Length == 0) throw Errors.Field("/sortingLabel", "obrigatorio", "Informe a posição de triagem.");
        if (v.Length > 60 || v.Any(char.IsControl)) throw Errors.Field("/sortingLabel", "invalido", "Use até 60 caracteres, sem controle.");
        return v;
    }

    /// <summary>Decisão de tratativa válida para o resultado do item (conciliação física).</summary>
    public static bool DecisionApplies(string result, string decision, bool hasVolume) => (result, decision) switch
    {
        (ScanResults.Ok, _) => false,
        (_, Decisions.ResolveLoss) => hasVolume,
        (_, Decisions.KeepBlocked) => hasVolume,
        (ScanResults.Missing, Decisions.Release) => true,
        (ScanResults.Missing, Decisions.AcceptCount) => false,
        (_, Decisions.Release) => hasVolume,
        (_, Decisions.AcceptCount) => true,
        _ => false,
    };
}
