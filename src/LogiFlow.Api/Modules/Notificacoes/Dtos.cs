using System.ComponentModel.DataAnnotations;

namespace LogiFlow.Api.Modules.Notificacoes;

/// <summary>NotificationView: I + notification{...}; recurso só quando continua autorizado.</summary>
public sealed record NotificationView(Guid Id, string Category, string Title, string Body, string? ResourceType, Guid? ResourceId,
    DateTimeOffset DeliveredAt, DateTimeOffset? ReadAt);

/// <summary>EP-23-02/05: ids ou all (mutuamente exclusivos).</summary>
public sealed record MarkReadRequest([MaxLength(500)] IReadOnlyList<Guid>? Ids, bool? All);

/// <summary>EP-23-16/17: substituição das categorias com opt-in de e-mail.</summary>
public sealed record PreferencesRequest([Required, MaxLength(20)] IReadOnlyList<string> EmailEvents);

/// <summary>PreferencesView.</summary>
public sealed record PreferencesView(long Version, IReadOnlyList<string> EmailEvents, bool SmtpAvailable);

/// <summary>JobRef (aceitação assíncrona).</summary>
public sealed record JobRef(Guid Id, string Status);

/// <summary>JobView: V + job{kind,status,progress,total,expiresAt,sourceId} + resultAvailable.</summary>
public sealed record JobView(Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Kind, string Status,
    int Progress, int Total, DateTimeOffset? ExpiresAt, Guid? SourceId, bool ResultAvailable);

public sealed record JobItemView(string ItemKey, string Status, string? Code, Guid? ResultResourceId);

/// <summary>JobDetail: JobView + items + resultResourceId.</summary>
public sealed record JobDetail(Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Kind, string Status,
    int Progress, int Total, DateTimeOffset? ExpiresAt, Guid? SourceId, bool ResultAvailable,
    Infrastructure.Http.Page<JobItemView> Items, Guid? ResultResourceId);

/// <summary>ClientJobView: campos de JobView sem referências internas não publicadas (sourceId).</summary>
public sealed record ClientJobView(Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Kind, string Status,
    int Progress, int Total, DateTimeOffset? ExpiresAt, bool ResultAvailable);

/// <summary>ClientJobDetail: ClientJobView + items.</summary>
public sealed record ClientJobDetail(Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Kind, string Status,
    int Progress, int Total, DateTimeOffset? ExpiresAt, bool ResultAvailable, Infrastructure.Http.Page<JobItemView> Items);

/// <summary>FileView: V + file_asset{purpose,sha256,sizeBytes,mime,safeName,state,expiresAt}; sem chave do objeto.</summary>
public sealed record FileView(Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Purpose, string Sha256,
    long SizeBytes, string Mime, string SafeName, string State, DateTimeOffset? ExpiresAt);
