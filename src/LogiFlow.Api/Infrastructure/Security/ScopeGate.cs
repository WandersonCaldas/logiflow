using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace LogiFlow.Api.Infrastructure.Security;

/// <summary>
/// Filtro global: abre a transação da unidade de trabalho, resolve e aplica o contexto (RLS), confere etapa da sessão,
/// portal da rota e capacidade efetiva. Commit antes da escrita da resposta; exceção faz rollback.
/// </summary>
public sealed class ScopeGate(AppDbContext db, RequestContext rc, SessionResolver resolver) : IAsyncActionFilter, IOrderedFilter
{
    public int Order => -1000;

    public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate next)
    {
        var action = (ControllerActionDescriptor)ctx.ActionDescriptor;
        var isPublic = Has<PublicEndpointAttribute>(action);
        var capability = Get<CapabilityAttribute>(action)?.Key;
        var stages = Get<SessionStagesAttribute>(action)?.Stages;
        var http = ctx.HttpContext;
        var ct = http.RequestAborted;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.ApplyAsync(ScopeValues.None, ct);

        var authenticated = http.User.Identity?.IsAuthenticated == true;
        if (!isPublic)
        {
            if (!authenticated) throw Errors.Unauthorized();
            await resolver.ResolveAsync(http.User, ct);
            if (stages is not null)
            {
                if (!stages.Contains(rc.Stage!)) throw Errors.Forbidden("Conclua a autenticação para continuar.");
            }
            else if (!rc.IsReady)
            {
                throw Errors.Forbidden("Selecione um contexto para continuar.");
            }

            var path = http.Request.Path.Value ?? "";
            var portal = path.StartsWith("/api/v1/admin", StringComparison.Ordinal) ? "admin"
                : path.StartsWith("/api/v1/cliente", StringComparison.Ordinal) ? "client" : null;
            if (portal is not null && rc.Portal != portal) throw Errors.Forbidden();
            if (capability is not null && !rc.Has(capability)) throw Errors.Forbidden();
            if (portal is not null && capability is null)
                throw new InvalidOperationException($"Endpoint {action.DisplayName} sem capacidade declarada.");
        }

        var executed = await next();
        if (executed.Exception is not null && !executed.ExceptionHandled) return; // rollback no dispose

        await tx.CommitAsync(ct);
    }

    private static bool Has<T>(ControllerActionDescriptor a) where T : Attribute => Get<T>(a) is not null;

    private static T? Get<T>(ControllerActionDescriptor a) where T : Attribute =>
        a.MethodInfo.GetCustomAttributes(typeof(T), true).OfType<T>().FirstOrDefault()
        ?? a.ControllerTypeInfo.GetCustomAttributes(typeof(T), true).OfType<T>().FirstOrDefault();
}
