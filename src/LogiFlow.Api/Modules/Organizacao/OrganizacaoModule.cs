namespace LogiFlow.Api.Modules.Organizacao;

public static class OrganizacaoModule
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<OrganizacaoService>();
    }

    /// <summary>provision-tenant (RN-03-01) e seed-demo (somente Development).</summary>
    public static void RegisterCommands() => Provisioning.OrgCommands.Register();
}
