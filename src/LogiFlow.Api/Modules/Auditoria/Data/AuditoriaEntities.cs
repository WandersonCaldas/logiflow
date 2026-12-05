using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Auditoria.Data;

/// <summary>
/// audit.privacy_case — solicitação de titular (M24). A referência do titular é segredo: guardada cifrada (Data
/// Protection) e exibida apenas como dica mascarada. Logs e trilha nunca recebem a referência bruta.
/// </summary>
public sealed class PrivacyCase : TenantEntity
{
    public Guid? ClientId { get; set; }
    /// <summary>Protocolo legível e único por tenant (PRV-AAAAMMDD-XXXXXX).</summary>
    public string Protocol { get; set; } = "";
    /// <summary>access, correction, portability, block, elimination.</summary>
    public string CaseType { get; set; } = "";
    /// <summary>Referência do titular cifrada (subjectRef:secret).</summary>
    public string SubjectRef { get; set; } = "";
    /// <summary>Dica mascarada da referência (ex.: t***@exemplo.test), calculada na criação.</summary>
    public string SubjectHint { get; set; } = "";
    /// <summary>Canal do controlador por onde o caso chegou (e-mail, formulário, presencial…).</summary>
    public string Channel { get; set; } = "";
    public DateTimeOffset ReceivedAt { get; set; }
    public DateOnly DueDate { get; set; }
    /// <summary>PrivacyStatus: received, verified, in-analysis, approved, denied, executed, responded, closed.</summary>
    public string Status { get; set; } = "received";
    /// <summary>Retenção legal: marca independente do estado; impede descarte.</summary>
    public bool LegalHold { get; set; }
    public Guid? ReviewerId { get; set; }
    /// <summary>Proposta de decisão (primeira validação) e seu autor (conta), para a dupla decisão.</summary>
    public Guid? ProposerId { get; set; }
    public Guid? ProposerAccountId { get; set; }
    public string? Proposal { get; set; }
    public Guid? ApproverId { get; set; }
    public Guid? ApproverAccountId { get; set; }
    /// <summary>Notas protegidas (cifradas): evidência de verificação e resolução, sem documento cru.</summary>
    public string? ProtectedNotes { get; set; }
    /// <summary>Motivo do registro (sem dado do titular).</summary>
    public string Reason { get; set; } = "";
}

/// <summary>audit.privacy_action — linha do tempo append-only da tratativa (runtime só INSERT/SELECT).</summary>
public sealed class PrivacyAction
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid CaseId { get; set; }
    public string Action { get; set; } = "";
    public string FromStatus { get; set; } = "";
    public string ToStatus { get; set; } = "";
    public string Reason { get; set; } = "";
    /// <summary>Referência de evidência cifrada (ex.: protocolo do atendimento de verificação).</summary>
    public string? EvidenceRef { get; set; }
    public string? EvidenceHint { get; set; }
    public string? Resolution { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorAccountId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

/// <summary>
/// audit.legal_hold — retenção legal que impede descarte. Escopo: cliente (quando informado) e categoria de retenção
/// (null = todas). Origem opcional em um caso de privacidade. Liberação é registrada, nunca apagada.
/// </summary>
public sealed class LegalHold : TenantEntity
{
    public Guid? ClientId { get; set; }
    public Guid? CaseId { get; set; }
    public string? Category { get; set; }
    public string Reason { get; set; } = "";
    public Guid PlacedBy { get; set; }
    public DateTimeOffset PlacedAt { get; set; }
    public bool Active { get; set; } = true;
    public Guid? ReleasedBy { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public string? ReleaseReason { get; set; }
}
