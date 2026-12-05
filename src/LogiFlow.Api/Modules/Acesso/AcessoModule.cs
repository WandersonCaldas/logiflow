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
        // Entrega SMTP de convites/redefinições via outbox M23.
        services.AddSingleton<AcessoEmailDelivery>();
        services.AddSingleton<Notificacoes.Outbox.IEventConsumer>(sp => sp.GetRequiredService<AcessoEmailDelivery>());
        services.AddSingleton<Notificacoes.Outbox.IExternalMessageComposer>(sp => sp.GetRequiredService<AcessoEmailDelivery>());
    }
}
