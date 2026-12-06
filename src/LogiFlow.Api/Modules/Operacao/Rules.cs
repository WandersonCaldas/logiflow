using System.Security.Cryptography;
using System.Text;
using LogiFlow.Api.Infrastructure.Http;

namespace LogiFlow.Api.Modules.Operacao;

/// <summary>ShipmentStatus (tipos.md).</summary>
public static class ShipmentStates
{
    public const string Requested = "requested";
    public const string Accepted = "accepted";
    public const string InOperation = "in-operation";
    public const string Delivered = "delivered";
    public const string ClosedPartially = "closed-partially";
    public const string Returned = "returned";
    public const string Canceled = "canceled";

    public static readonly IReadOnlyList<string> All = [Requested, Accepted, InOperation, Delivered, ClosedPartially, Returned, Canceled];
}

/// <summary>VolumeStatus (tipos.md).</summary>
public static class VolumeStates
{
    public const string NoCustody = "no-custody";
    public const string AtDepot = "at-depot";
    public const string WithCourier = "with-courier";
    public const string InTransfer = "in-transfer";
    public const string Delivered = "delivered";
    public const string Returned = "returned";
    public const string Lost = "lost";

    public static readonly IReadOnlyList<string> All = [NoCustody, AtDepot, WithCourier, InTransfer, Delivered, Returned, Lost];
    public static bool Terminal(string s) => s is Delivered or Returned or Lost;
}

/// <summary>PickupStatus (tipos.md).</summary>
public static class PickupStates
{
    public const string Requested = "requested";
    public const string Scheduled = "scheduled";
    public const string Assigned = "assigned";
    public const string Collected = "collected";
    public const string Failed = "failed";
    public const string Canceled = "canceled";

    public static readonly IReadOnlyList<string> All = [Requested, Scheduled, Assigned, Collected, Failed, Canceled];
}

/// <summary>Holder.kind (tipos.md).</summary>
public static class HolderKinds
{
    public const string None = "none";
    public const string Depot = "depot";
    public const string Courier = "courier";
    public const string Transfer = "transfer";
    public const string Recipient = "recipient";
    public const string Returned = "returned";
    public const string Lost = "lost";

    public static readonly IReadOnlyList<string> All = [None, Depot, Courier, Transfer, Recipient, Returned, Lost];

    /// <summary>Estado do volume correspondente ao holder.</summary>
    public static string VolumeState(string kind) => kind switch
    {
        None => VolumeStates.NoCustody,
        Depot => VolumeStates.AtDepot,
        Courier => VolumeStates.WithCourier,
        Transfer => VolumeStates.InTransfer,
        Recipient => VolumeStates.Delivered,
        Returned => VolumeStates.Returned,
        Lost => VolumeStates.Lost,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// Transições de posse do M12 (estados e transições): sem posse → entregador/depósito; entregador → depósito, entregue
    /// ou devolvido; depósito → entregador ou transferência; transferência → depósito. Perda só via M19 (PK-09), a partir de posse ativa.
    /// </summary>
    public static bool CanMove(string from, string to) => (from, to) switch
    {
        (None, Courier) or (None, Depot) => true,
        (Courier, Depot) or (Courier, Recipient) or (Courier, Returned) => true,
        (Depot, Courier) or (Depot, Transfer) => true,
        (Transfer, Depot) => true,
        // PK-09 · M19: baixa por perda aprovada (proposta + aprovação por outro supervisor) a partir de posse ativa.
        (Depot, Lost) or (Courier, Lost) or (Transfer, Lost) => true,
        _ => false,
    };
}

/// <summary>Regras puras do M09/M10 (transições, projeção de estado e códigos opacos).</summary>
public static class OperacaoRules
{
    // ---------------------------------------------------------------- coleta (M09 · estados e transições)

    /// <summary>Aceite/agendamento: somente solicitada.</summary>
    public static bool CanSchedule(string s) => s == PickupStates.Requested;

    /// <summary>Reagendamento: agendada, atribuída ou insucesso → agendada.</summary>
    public static bool CanReschedule(string s) => s is PickupStates.Scheduled or PickupStates.Assigned or PickupStates.Failed;

    /// <summary>Atribuição: agendada (ou reatribuição de atribuída).</summary>
    public static bool CanAssign(string s) => s is PickupStates.Scheduled or PickupStates.Assigned;

    /// <summary>Recolhimento com posse: somente atribuída (posse fica com o entregador).</summary>
    public static bool CanCollect(string s) => s == PickupStates.Assigned;

    /// <summary>Insucesso: agendada ou atribuída.</summary>
    public static bool CanFail(string s) => s is PickupStates.Scheduled or PickupStates.Assigned;

    /// <summary>Cancelamento antes de posse: administrativo em solicitada/agendada/atribuída/insucesso; cliente só solicitada.</summary>
    public static bool CanCancel(string s, bool clientPortal) => clientPortal
        ? s == PickupStates.Requested
        : s is PickupStates.Requested or PickupStates.Scheduled or PickupStates.Assigned or PickupStates.Failed;

    // ---------------------------------------------------------------- encomenda (M10)

    /// <summary>Alteração direta: somente antes do aceite.</summary>
    public static bool CanEdit(string s) => s == ShipmentStates.Requested;

    /// <summary>Cancelamento pré-posse: solicitada ou aceita sem posse (cliente só solicitada).</summary>
    public static bool CanCancelShipment(string state, bool anyCustody, bool clientPortal) => clientPortal
        ? state == ShipmentStates.Requested
        : (state is ShipmentStates.Requested or ShipmentStates.Accepted) && !anyCustody;

    /// <summary>
    /// Projeção em ordem de precedência (M10 · detalhes operacionais): cancelada; entregue; devolvida; parcialmente
    /// concluída; em operação com qualquer movimento após aceite; aceita; solicitada.
    /// </summary>
    public static string Project(bool canceled, bool accepted, IReadOnlyCollection<string> volumeStates, bool anyMovement)
    {
        if (canceled) return ShipmentStates.Canceled;
        if (volumeStates.Count > 0)
        {
            if (volumeStates.All(s => s == VolumeStates.Delivered)) return ShipmentStates.Delivered;
            if (volumeStates.All(s => s == VolumeStates.Returned)) return ShipmentStates.Returned;
            if (volumeStates.All(VolumeStates.Terminal)) return ShipmentStates.ClosedPartially;
        }
        if (accepted && anyMovement) return ShipmentStates.InOperation;
        if (accepted) return ShipmentStates.Accepted;
        return ShipmentStates.Requested;
    }

    /// <summary>VolumeCounts: previsto, entregue, devolvido, perdido e pendente.</summary>
    public static VolumeCounts Counts(IReadOnlyCollection<string> volumeStates)
    {
        var delivered = volumeStates.Count(s => s == VolumeStates.Delivered);
        var returned = volumeStates.Count(s => s == VolumeStates.Returned);
        var lost = volumeStates.Count(s => s == VolumeStates.Lost);
        return new VolumeCounts(volumeStates.Count, delivered, returned, lost, volumeStates.Count - delivered - returned - lost);
    }

    // ---------------------------------------------------------------- referências e códigos

    /// <summary>Referência externa normalizada: aparada, espaços colapsados e maiúsculas (unicidade por cliente).</summary>
    public static string NormalizeRef(string r) =>
        string.Join(' ', r.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    /// <summary>Alfabeto Crockford (sem I, L, O, U): legível, sem ambiguidade na digitação e seguro para Code 128/QR.</summary>
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>Texto aleatório opaco (sem PII nem sequência previsível).</summary>
    public static string RandomCode(string prefix, int length)
    {
        var bytes = RandomNumberGenerator.GetBytes(length);
        var sb = new StringBuilder(prefix, prefix.Length + length);
        foreach (var b in bytes) sb.Append(Alphabet[b & 31]);
        return sb.ToString();
    }

    /// <summary>Código de rastreio da encomenda: LF + 10 símbolos (50 bits).</summary>
    public static string NewTrackingCode() => RandomCode("LF", 10);

    /// <summary>Código do volume: V + 12 símbolos (60 bits).</summary>
    public static string NewVolumeCode() => RandomCode("V", 12);

    /// <summary>Código lido (teclado/QR): aparado e em maiúsculas; somente o alfabeto dos códigos opacos.</summary>
    public static string? NormalizeScan(string? raw)
    {
        var v = (raw ?? "").Trim().ToUpperInvariant();
        if (v.Length is < 4 or > 40 || !v.All(c => char.IsAsciiLetterOrDigit(c))) return null;
        return v;
    }

    // ---------------------------------------------------------------- janelas

    public static void RequireWindow(string field, DateTimeOffset? start, DateTimeOffset? end)
    {
        if (start is null || end is null) throw Errors.Field(field, "obrigatorio", "Informe início e fim da janela.");
        if (end <= start) throw Errors.Field(field + "/endAt", "invalido", "O fim da janela deve ser posterior ao início.");
        if (end.Value - start.Value > TimeSpan.FromDays(31)) throw Errors.Field(field + "/endAt", "invalido", "A janela pode ter até 31 dias.");
    }
}

/// <summary>VolumeCounts (projecoes.md).</summary>
public sealed record VolumeCounts(int Expected, int Delivered, int Returned, int Lost, int Pending);
