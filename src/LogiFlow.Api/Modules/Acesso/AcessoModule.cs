namespace LogiFlow.Api.Modules.Acesso;

public static class AcessoModule
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<SessionService>();
    }
}
