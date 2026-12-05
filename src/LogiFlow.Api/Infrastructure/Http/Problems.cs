using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Infrastructure.Http;

/// <summary>Erro normativo (docs/fundacao/api.md) convertido em application/problem+json.</summary>
public class ProblemException(int status, string code, string detail, IReadOnlyList<FieldError>? errors = null)
    : Exception(detail)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyList<FieldError>? Errors { get; } = errors;
    public long? CurrentVersion { get; init; }
    public IReadOnlyList<object>? Dependencies { get; init; }
    public TimeSpan? RetryAfter { get; init; }
}

public sealed record FieldError(string Field, string Code, string Message, int? Line = null);

public static class Errors
{
    public static ProblemException Invalid(string detail, params FieldError[] errors) => new(400, "ENTRADA_INVALIDA", detail, errors);
    public static ProblemException Field(string field, string code, string message) =>
        new(400, "ENTRADA_INVALIDA", "Revise os campos informados.", [new FieldError(field, code, message)]);
    public static ProblemException Unauthorized(string detail = "Sessão inválida ou expirada.") => new(401, "SESSAO_INVALIDA", detail);
    public static ProblemException Forbidden(string detail = "Acesso restrito para o seu perfil.") => new(403, "SEM_PERMISSAO", detail);
    /// <summary>Mesmo corpo para ausência e recurso de outro escopo.</summary>
    public static ProblemException NotFound() => new(404, "NAO_ENCONTRADO", "Registro não encontrado.");
    public static ProblemException State(string detail) => new(409, "ESTADO_INVALIDO", detail);
    public static ProblemException ActiveDependency(string detail, IReadOnlyList<object>? deps = null) =>
        new(409, "DEPENDENCIA_ATIVA", detail) { Dependencies = deps };
    public static ProblemException Duplicate(string detail) => new(409, "REFERENCIA_DUPLICADA", detail);
    public static ProblemException KeyReused() => new(409, "CHAVE_REUTILIZADA", "A chave de idempotência já foi usada com outro conteúdo.");
    public static ProblemException Expired(string detail) => new(410, "RESULTADO_EXPIRADO", detail);
    public static ProblemException StaleVersion(long current) =>
        new(412, "VERSAO_DESATUALIZADA", "Alguém alterou o registro. Compare com a versão atual.") { CurrentVersion = current };
    public static ProblemException PreconditionRequired(string detail = "Informe a versão atual (If-Match) para alterar o registro.") =>
        new(428, "PRECONDICAO_OBRIGATORIA", detail);
    public static ProblemException Rule(string detail) => new(422, "REGRA_VIOLADA", detail);
    public static ProblemException TooMany(TimeSpan retryAfter) =>
        new(429, "LIMITE_REQUISICOES", "Muitas tentativas. Aguarde para tentar novamente.") { RetryAfter = retryAfter };
}

/// <summary>Converte exceções em problem+json sem vazar SQL, stack trace ou dados de outro escopo.</summary>
public sealed class ProblemExceptionHandler(ILogger<ProblemExceptionHandler> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception ex, CancellationToken ct)
    {
        var pe = ex switch
        {
            ProblemException p => p,
            Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException => new ProblemException(412, "VERSAO_DESATUALIZADA",
                "Alguém alterou o registro. Compare com a versão atual."),
            BadHttpRequestException { StatusCode: 413 } => new ProblemException(413, "ARQUIVO_GRANDE", "O conteúdo excede o tamanho permitido."),
            BadHttpRequestException => new ProblemException(400, "ENTRADA_INVALIDA", "Requisição inválida."),
            OperationCanceledException when http.RequestAborted.IsCancellationRequested => null,
            _ => null,
        };
        if (pe is null)
        {
            if (http.RequestAborted.IsCancellationRequested) return true;
            log.LogError(ex, "Erro interno não tratado");
            pe = new ProblemException(500, "ERRO_INTERNO", "Não foi possível concluir. Tente novamente com o protocolo informado.");
        }
        await WriteAsync(http, pe, ct);
        return true;
    }

    public static async Task WriteAsync(HttpContext http, ProblemException pe, CancellationToken ct = default)
    {
        var traceId = Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier;
        var problem = new Dictionary<string, object?>
        {
            ["type"] = $"https://logiflow.dev/problemas/{pe.Code.ToLowerInvariant().Replace('_', '-')}",
            ["title"] = Titles.GetValueOrDefault(pe.Status, "Erro"),
            ["status"] = pe.Status,
            ["code"] = pe.Code,
            ["detail"] = pe.Message,
            ["traceId"] = traceId,
        };
        if (pe.Errors is { Count: > 0 }) problem["errors"] = pe.Errors;
        if (pe.CurrentVersion is not null) problem["currentVersion"] = pe.CurrentVersion;
        if (pe.Dependencies is { Count: > 0 }) problem["dependencies"] = pe.Dependencies;
        if (pe.RetryAfter is { } ra) http.Response.Headers.RetryAfter = ((int)Math.Ceiling(ra.TotalSeconds)).ToString();
        http.Response.StatusCode = pe.Status;
        http.Response.Headers.CacheControl = "no-store";
        await http.Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json", ct);
    }

    private static readonly Dictionary<int, string> Titles = new()
    {
        [400] = "Entrada inválida", [401] = "Sessão inválida", [403] = "Sem permissão", [404] = "Não encontrado",
        [409] = "Conflito", [410] = "Expirado", [412] = "Versão desatualizada", [413] = "Conteúdo grande",
        [415] = "Tipo não suportado", [422] = "Regra violada", [428] = "Pré-condição obrigatória",
        [429] = "Limite de requisições", [500] = "Erro interno", [503] = "Indisponível",
    };
}

/// <summary>400 de validação de modelo no formato normativo, com JSON Pointer.</summary>
public static class ModelValidation
{
    public static IActionResult ToProblem(ActionContext ctx)
    {
        var errors = ctx.ModelState
            .Where(kv => kv.Value?.Errors.Count > 0)
            .SelectMany(kv => kv.Value!.Errors.Select(e => new FieldError(ToPointer(kv.Key), "invalido",
                string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Valor inválido." : e.ErrorMessage)))
            .ToList();
        var pe = new ProblemException(400, "MODELO_INVALIDO", "Revise os campos informados.", errors);
        return new ProblemResult(pe);
    }

    private static string ToPointer(string key)
    {
        if (string.IsNullOrEmpty(key) || key == "$") return "/";
        var k = key.TrimStart('$', '.');
        var parts = k.Replace("]", "").Split(['.', '['], StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Length > 0 && char.IsUpper(p[0]) ? char.ToLowerInvariant(p[0]) + p[1..] : p);
        return "/" + string.Join('/', parts);
    }
}

public sealed class ProblemResult(ProblemException pe) : IActionResult
{
    public Task ExecuteResultAsync(ActionContext context) => ProblemExceptionHandler.WriteAsync(context.HttpContext, pe);
}
