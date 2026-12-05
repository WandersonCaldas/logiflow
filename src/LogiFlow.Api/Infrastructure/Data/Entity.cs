namespace LogiFlow.Api.Infrastructure.Data;

/// <summary>Metadados comuns das tabelas editáveis (docs/fundacao/dados.md).</summary>
public abstract class Entity
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    /// <summary>Versão crescente iniciada em 1; token de concorrência (ETag "v{version}").</summary>
    public long Version { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>Tabela com escopo de empresa (T).</summary>
public abstract class TenantEntity : Entity
{
    public Guid TenantId { get; set; }
}

/// <summary>Endereço (tipo Address de docs/fundacao/tipos.md), armazenado como valor composto JSONB.</summary>
public sealed class Address
{
    public string Cep { get; set; } = "";
    public string Uf { get; set; } = "";
    public string Municipality { get; set; } = "";
    public string? IbgeCode { get; set; }
    public string Street { get; set; } = "";
    public string Number { get; set; } = "";
    public string? Complement { get; set; }
    public string District { get; set; } = "";
    public decimal? Lat { get; set; }
    public decimal? Lng { get; set; }
}
