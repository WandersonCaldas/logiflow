namespace LogiFlow.Api.Modules.Acesso;

public static class AcessoModule
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<SessionService>();
        services.AddScoped<AccessPolicy>();
        services.AddScoped<MembersService>();
        services.AddScoped<RolesService>();
        services.AddScoped<InvitationService>();
        services.AddScoped<CredentialService>();
    }
}
