using LogiFlow.Api.Modules.Organizacao;

namespace LogiFlow.Api.Modules.Cadastros;

/// <summary>
/// PK-03 · M04, M05, M06, M25 e persistência da política de SLA (M20). Os contratos de <c>Contracts.cs</c> são os pontos
/// de consumo dos pacotes seguintes; os "probes" são registrados pelos pacotes donos das operações.
/// </summary>
public static class CadastrosModule
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<CadastroKit>();
        services.AddScoped<ConfiguracoesService>();
        services.AddScoped<IOperationalSettings>(sp => sp.GetRequiredService<ConfiguracoesService>());
        services.AddScoped<ICalendarCatalog>(sp => sp.GetRequiredService<ConfiguracoesService>());
        services.AddScoped<ISlaPolicyCatalog>(sp => sp.GetRequiredService<ConfiguracoesService>());
        services.AddScoped<IReasonCatalog>(sp => sp.GetRequiredService<ConfiguracoesService>());
        services.AddScoped<ClientesService>();
        services.AddScoped<IClientCatalog>(sp => sp.GetRequiredService<ClientesService>());
        services.AddScoped<FrotaService>();
        services.AddScoped<IFleetAvailability>(sp => sp.GetRequiredService<FrotaService>());
        services.AddScoped<ServicosService>();
        services.AddScoped<IServiceCatalog>(sp => sp.GetRequiredService<ServicosService>());
        services.AddScoped<IEligibilityService>(sp => sp.GetRequiredService<ServicosService>());
        services.AddScoped<IOrganizacaoDependencyProbe, CadastrosBranchProbe>();
    }

    /// <summary>
    /// M24 (PK-12): fontes de dados pessoais do M04 (contato de cobrança do cliente e destinatários). Sem política de
    /// retenção própria: cadastros vigentes não têm prazo de expurgo (D04); eliminação é por solicitação do titular.
    /// </summary>
    public static void AddPrivacyExtensions(IServiceCollection services)
    {
        services.AddSingleton<Auditoria.Privacy.IPersonalDataSource, ClientContactSource>();
        services.AddSingleton<Auditoria.Privacy.IPersonalDataSource, RecipientSource>();
    }
}
