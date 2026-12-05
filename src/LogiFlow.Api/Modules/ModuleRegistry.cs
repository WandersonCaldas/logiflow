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
    }

    /// <summary>Comandos de container por módulo (Commands.Register).</summary>
    public static void RegisterCommands()
    {
        Organizacao.OrganizacaoModule.RegisterCommands();
    }
}
