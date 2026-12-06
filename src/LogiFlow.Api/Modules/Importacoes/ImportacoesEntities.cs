using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Importacoes;

// PK-06 · M08 (importação, validação e lotes). Configuração EF em ImportacoesModel; RLS e grants em Sql/security.sql
// (bloco PK-06). O conteúdo normalizado das linhas contém contatos (dados pessoais): retenção de 30 dias (D04) e fonte
// M24 próprias (ImportacoesPrivacy).

/// <summary>Valores de <c>ImportStatus</c> (tipos.md).</summary>
public static class ImportStatuses
{
    public const string Received = "received";
    public const string Validating = "validating";
    public const string Ready = "ready";
    public const string Invalid = "invalid";
    public const string Applying = "applying";
    public const string Completed = "completed";
    public const string Partial = "partial";
    public const string Failed = "failed";

    public static readonly string[] All = [Received, Validating, Ready, Invalid, Applying, Completed, Partial, Failed];
}

/// <summary>Resultado de uma linha (dados.md · io.import_row).</summary>
public static class RowResults
{
    public const string Valid = "valid";
    public const string Invalid = "invalid";
    public const string Applied = "applied";
    public const string Skipped = "skipped";
    public const string Failed = "failed";

    public static readonly string[] All = [Valid, Invalid, Applied, Skipped, Failed];
}

public static class ImportKinds
{
    public const string Shipments = "shipments";
    public const string Pickups = "pickups";

    public static readonly string[] All = [Shipments, Pickups];
}

/// <summary>
/// io.import_batch — escopo T/B/C. Lote de importação de uma planilha: arquivo de origem congelado (io.file_asset em
/// quarentena/limpo), estado do processamento e contadores por linha.
/// </summary>
public sealed class ImportBatch : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    /// <summary>Autor (@iam.membership).</summary>
    public Guid ActorId { get; set; }
    /// <summary>Arquivo de origem (@io.file_asset, finalidade "import").</summary>
    public Guid FileId { get; set; }
    /// <summary>shipments ou pickups.</summary>
    public string Kind { get; set; } = ImportKinds.Shipments;
    /// <summary>csv ou xlsx (detectado pelo conteúdo).</summary>
    public string Format { get; set; } = "csv";
    /// <summary>Portal de origem: admin ou client (o portal cliente só enxerga e opera os próprios lotes).</summary>
    public string Channel { get; set; } = "admin";
    /// <summary>Versão do modelo de cabeçalhos aceito (ImportTemplates.Version).</summary>
    public string TemplateVersion { get; set; } = "";
    public string Status { get; set; } = ImportStatuses.Received;
    /// <summary>all-valid ou only-valid (definido na confirmação).</summary>
    public string? Mode { get; set; }
    public int Total { get; set; }
    public int Valid { get; set; }
    public int Applied { get; set; }
    public int Failed { get; set; }
    public string? FailureCode { get; set; }
    /// <summary>Job corrente (validação ou aplicação) no M23.</summary>
    public Guid? JobId { get; set; }
    public DateTimeOffset? ValidatedAt { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>Expurgo da retenção (D04): arquivo removido e conteúdo normalizado descartado.</summary>
    public DateTimeOffset? PurgedAt { get; set; }
}

/// <summary>
/// io.import_row — escopo T/B/C herdado do lote (materializado). Uma linha física da planilha: chave do grupo
/// (referência normalizada), conteúdo normalizado, erros por campo e resultado. UQ (lote, linha).
/// </summary>
public sealed class ImportRow : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid BatchId { get; set; }
    public int Line { get; set; }
    public string GroupKey { get; set; } = "";
    /// <summary>Referência como enviada (exibição).</summary>
    public string? Reference { get; set; }
    /// <summary>Índice do volume (encomendas).</summary>
    public int? VolumeIndex { get; set; }
    /// <summary>Colunas normalizadas (JSON objeto coluna → texto). Descartado na retenção/anonimização.</summary>
    public string? NormalizedJson { get; set; }
    /// <summary>ImportFieldError[] em JSON.</summary>
    public string ErrorsJson { get; set; } = "[]";
    public string Result { get; set; } = RowResults.Valid;
    /// <summary>Código da falha na aplicação (ERRO_TRANSITORIO permite retentativa; demais exigem nova importação).</summary>
    public string? FailureCode { get; set; }
    /// <summary>Encomenda ou coleta criada pela linha (ou pelo grupo).</summary>
    public Guid? CreatedId { get; set; }
}
