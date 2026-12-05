using System.Diagnostics;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace LogiFlow.Api.Infrastructure.Http;

/// <summary>requestId e correlationId em logs, respostas e trilha (RNF-23).</summary>
public sealed class CorrelationMiddleware(RequestDelegate next, ILogger<CorrelationMiddleware> log)
{
    public const string Header = "X-Correlation-Id";

    public async Task InvokeAsync(HttpContext http, RequestContext rc)
    {
        var incoming = http.Request.Headers[Header].ToString();
        var correlation = Guid.TryParse(incoming, out var g) ? g.ToString() : Guid.NewGuid().ToString();
        rc.CorrelationId = correlation;
        rc.RequestId = Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier;
        http.Response.Headers[Header] = correlation;
        using (log.BeginScope(new Dictionary<string, object> { ["correlationId"] = correlation, ["requestId"] = rc.RequestId }))
        {
            await next(http);
        }
    }
}

/// <summary>Cabeçalhos de segurança da API (o Nginx aplica CSP/HSTS das páginas).</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext http)
    {
        var h = http.Response.Headers;
        h.XContentTypeOptions = "nosniff";
        h["Referrer-Policy"] = "no-referrer";
        h.XFrameOptions = "DENY";
        h["Cross-Origin-Resource-Policy"] = "same-origin";
        if (http.Request.Path.StartsWithSegments("/api")) h.CacheControl = "no-store";
        return next(http);
    }
}

/// <summary>Filtros desconhecidos retornam 400 (contrato Q).</summary>
public sealed class UnknownQueryFilter : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext ctx)
    {
        var action = (ControllerActionDescriptor)ctx.ActionDescriptor;
        var allowed = action.MethodInfo.GetCustomAttributes(typeof(AllowedQueryAttribute), true)
            .OfType<AllowedQueryAttribute>().FirstOrDefault();
        var query = ctx.HttpContext.Request.Query;
        if (query.Count == 0) return;
        var unknown = query.Keys.Where(k => allowed is null || !allowed.Names.Contains(k)).ToList();
        if (unknown.Count > 0)
        {
            ctx.Result = new ProblemResult(new ProblemException(400, "ENTRADA_INVALIDA", "Filtro não suportado.",
                unknown.Select(k => new FieldError($"/query/{k}", "desconhecido", "Parâmetro não suportado.")).ToList()));
        }
    }

    public void OnActionExecuted(ActionExecutedContext ctx) { }
}

/// <summary>Readiness: banco acessível com o papel runtime e schema na versão esperada.</summary>
public sealed class ReadinessCheck(IDbContextFactory<AppDbContext> factory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            var pending = await db.Database.GetPendingMigrationsAsync(ct);
            return pending.Any() ? HealthCheckResult.Unhealthy("schema desatualizado") : HealthCheckResult.Healthy();
        }
        catch (Exception)
        {
            return HealthCheckResult.Unhealthy("banco indisponível");
        }
    }
}
