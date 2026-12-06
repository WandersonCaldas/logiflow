using System.ComponentModel.DataAnnotations;
using LogiFlow.Api.Infrastructure.Http;

namespace LogiFlow.Api.Modules.Importacoes;

// Contratos HTTP do PK-06 (docs/modulos/08-importacoes.md; projeções ImportView/ImportDetail em projecoes.md).
// Acréscimos às projeções normativas (somente acréscimos):
//  - JobRef do envio/confirmação/retentativa leva `importId` (ficha do lote; o Location aponta para ela).
//  - ImportView: `format`, `fileName`, `templateVersion`, `channel`, `jobId`, `confirmedAt`, `finishedAt`; no
//    administrativo também `actorId`, `actorName`, `clientName`, `branchName` (colunas autor/cliente/filial da TL-08-01).
//  - ImportDetail: `retryable`, `counts` por resultado e, por linha, `reference`, `volumeIndex` e `failureCode`; os
//    erros por campo trazem `value` (valor seguro, mascarado quando é dado pessoal).

/// <summary>JobRef (api.md) + ficha do lote.</summary>
public sealed record ImportJobRef(Guid Id, string Status, Guid ImportId);

/// <summary>EP-08-06 / EP-08-13 · mode: all-valid (exige todas as linhas válidas) ou only-valid (seleção explícita).</summary>
public sealed record ImportConfirmInput([Required, MaxLength(20)] string Mode);

/// <summary>ImportView no portal administrativo (V + B + C + import_batch{...}).</summary>
public sealed record ImportView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, string Kind, string Status,
    string? Mode, int Total, int Valid, int Applied, int Failed, string? FailureCode, string Format, string FileName, string TemplateVersion,
    string Channel, Guid? JobId, DateTimeOffset? ConfirmedAt, DateTimeOffset? FinishedAt, Guid ActorId, string? ActorName, string? ClientName,
    string? BranchName);

/// <summary>ImportView no portal do cliente (sem filial, cliente e autor).</summary>
public sealed record ClientImportView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Kind, string Status, string? Mode, int Total, int Valid,
    int Applied, int Failed, string? FailureCode, string Format, string FileName, string TemplateVersion, Guid? JobId,
    DateTimeOffset? ConfirmedAt, DateTimeOffset? FinishedAt);

/// <summary>Linha do detalhe (ImportDetail.rows).</summary>
public sealed record ImportRowView(
    int Line, string GroupKey, string? Reference, int? VolumeIndex, IReadOnlyList<ImportFieldError> Errors, string Result, string? FailureCode,
    Guid? CreatedId);

/// <summary>Contagem de linhas por resultado.</summary>
public sealed record ImportCounts(int Valid, int Invalid, int Applied, int Skipped, int Failed);

/// <summary>ImportDetail (administrativo): ImportView + linhas paginadas (mesmo objeto).</summary>
public sealed record ImportDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, string Kind, string Status,
    string? Mode, int Total, int Valid, int Applied, int Failed, string? FailureCode, string Format, string FileName, string TemplateVersion,
    string Channel, Guid? JobId, DateTimeOffset? ConfirmedAt, DateTimeOffset? FinishedAt, Guid ActorId, string? ActorName, string? ClientName,
    string? BranchName, Page<ImportRowView> Rows, ImportCounts Counts, bool Retryable)
{
    public static ImportDetail Of(ImportView v, Page<ImportRowView> rows, ImportCounts counts, bool retryable) => new(
        v.Id, v.Version, v.CreatedAt, v.UpdatedAt, v.BranchId, v.ClientId, v.Kind, v.Status, v.Mode, v.Total, v.Valid, v.Applied, v.Failed,
        v.FailureCode, v.Format, v.FileName, v.TemplateVersion, v.Channel, v.JobId, v.ConfirmedAt, v.FinishedAt, v.ActorId, v.ActorName,
        v.ClientName, v.BranchName, rows, counts, retryable);
}

/// <summary>ImportDetail (cliente): códigos sanitizados.</summary>
public sealed record ClientImportDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Kind, string Status, string? Mode, int Total, int Valid,
    int Applied, int Failed, string? FailureCode, string Format, string FileName, string TemplateVersion, Guid? JobId,
    DateTimeOffset? ConfirmedAt, DateTimeOffset? FinishedAt, Page<ImportRowView> Rows, ImportCounts Counts, bool Retryable)
{
    public static ClientImportDetail Of(ClientImportView v, Page<ImportRowView> rows, ImportCounts counts, bool retryable) => new(
        v.Id, v.Version, v.CreatedAt, v.UpdatedAt, v.Kind, v.Status, v.Mode, v.Total, v.Valid, v.Applied, v.Failed, v.FailureCode, v.Format,
        v.FileName, v.TemplateVersion, v.JobId, v.ConfirmedAt, v.FinishedAt, rows, counts, retryable);
}
