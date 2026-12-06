using LogiFlow.Api.Infrastructure;

namespace LogiFlow.Api.Modules;

/// <summary>Registro de serviços por módulo. Cada módulo expõe um método Add* próprio, chamado aqui.</summary>
public static class ModuleRegistry
{
    public static void AddModules(IServiceCollection services, LogiFlowOptions options)
    {
        Acesso.AcessoModule.Add(services);
        Organizacao.OrganizacaoModule.Add(services);
        Notificacoes.NotificacoesModule.Add(services, options);
        // PK-03 · cadastros, regras versionadas, cobertura e frota
        Cadastros.CadastrosModule.Add(services);
        Auditoria.AuditoriaModule.Add(services); // PK-12
        Tarifas.TarifasModule.Add(services); // PK-05
        Operacao.OperacaoModule.Add(services); // PK-04
        Importacoes.ImportacoesModule.Add(services); // PK-06
        Roteirizacao.RoutingModule.Add(services); // PK-08
        Custodia.CustodiaModule.Add(services); // PK-07
        Entregas.EntregasModule.Add(services); // PK-09
        Indicadores.IndicadoresModule.Add(services, options); // PK-11
        Financeiro.FinanceiroModule.Add(services); // PK-10
    }

    /// <summary>
    /// PK-12 · M24: fontes de dados pessoais (<c>IPersonalDataSource</c>) e políticas de retenção (<c>IRetentionPolicy</c>)
    /// de cada módulo. Usado pela API e pela rotina <c>retention-run</c>; módulos donos de dados pessoais acrescentam a
    /// própria linha aqui (ex.: clientes e destinatários no PK-03).
    /// </summary>
    public static void AddPrivacyExtensions(IServiceCollection services)
    {
        Auditoria.AuditoriaModule.AddOwnExtensions(services);
        Cadastros.CadastrosModule.AddPrivacyExtensions(services); // PK-03
        Tarifas.TarifasModule.AddPrivacyExtensions(services); // PK-05
        Operacao.OperacaoModule.AddPrivacyExtensions(services); // PK-04
        Importacoes.ImportacoesModule.AddPrivacyExtensions(services); // PK-06
        Roteirizacao.RoutingModule.AddPrivacyExtensions(services); // PK-08
        Entregas.EntregasModule.AddPrivacyExtensions(services); // PK-09
        Financeiro.FinanceiroModule.AddPrivacyExtensions(services); // PK-10
    }

    /// <summary>Comandos de container por módulo (Commands.Register).</summary>
    public static void RegisterCommands()
    {
        Organizacao.OrganizacaoModule.RegisterCommands();
        Auditoria.AuditoriaModule.RegisterCommands(); // PK-12
    }
}
