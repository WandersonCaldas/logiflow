using LogiFlow.Api;
using System.Threading.RateLimiting;
using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
var options = builder.Configuration.GetSection(LogiFlowOptions.Section).Get<LogiFlowOptions>() ?? new LogiFlowOptions();

// Comandos executados no container (migrate e rotinas restritas).
if (args.Length > 0 && Commands.IsCommand(args[0]))
{
    return await Commands.RunAsync(args, builder.Configuration, options);
}

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(o =>
{
    o.IncludeScopes = true;
    o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    o.UseUtcTimestamp = true;
});

builder.Services.AddLogiFlow(builder.Configuration, options);

builder.WebHost.ConfigureKestrel(k =>
{
    k.Limits.MaxRequestBodySize = 16 * 1024 * 1024;
    k.AddServerHeader = false;
});

var app = builder.Build();
app.UseLogiFlow();
await app.RunAsync();
return 0;

public partial class Program;

namespace LogiFlow.Api
{
    public static class Composition
    {
        public static IServiceCollection AddLogiFlow(this IServiceCollection services, IConfiguration config, LogiFlowOptions options)
        {
            services.Configure<LogiFlowOptions>(config.GetSection(LogiFlowOptions.Section));
            services.AddSingleton(TimeProvider.System);
            services.AddHttpContextAccessor();

            // Banco: papel runtime sem BYPASSRLS; contexto por transação (DbScope).
            // Construído a partir de IOptions (configuração final do host, inclusive em testes).
            services.AddSingleton(sp => Database.BuildDataSource(
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<LogiFlowOptions>>().Value, migrator: false));
            services.AddDbContext<AppDbContext>((sp, b) => Database.Configure(b, sp.GetRequiredService<Npgsql.NpgsqlDataSource>()),
                optionsLifetime: ServiceLifetime.Singleton);
            services.AddDbContextFactory<AppDbContext>((sp, b) => Database.Configure(b, sp.GetRequiredService<Npgsql.NpgsqlDataSource>()));

            services.AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo(options.DataProtectionDir))
                .SetApplicationName("logiflow");

            services.AddScoped<RequestContext>();
            services.AddScoped<SessionResolver>();
            services.AddScoped<ScopeGate>();
            services.AddScoped<AuditWriter>();
            services.AddScoped<Idempotency>();
            services.AddSingleton<SecurityEventWriter>();
            services.AddSingleton<SigningKeys>();
            services.AddSingleton<TokenService>();
            services.AddSingleton<SessionCookies>();
            services.AddSingleton<PasswordService>();
            services.AddSingleton<TotpService>();
            services.AddSingleton<AuthThrottle>();
            Modules.ModuleRegistry.AddModules(services, options);

            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
            services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<TokenService>((o, tokens) =>
                {
                    o.MapInboundClaims = false;
                    o.TokenValidationParameters = tokens.ValidationParameters();
                    // Falha de token não encerra a requisição aqui: o ScopeGate responde 401 normativo.
                    o.Events = new JwtBearerEvents { OnChallenge = ctx => { ctx.HandleResponse(); return Task.CompletedTask; } };
                });
            services.AddAuthorization();

            services.AddControllers(o =>
                {
                    o.Filters.Add<ScopeGate>();
                    o.Filters.Add<UnknownQueryFilter>();
                    o.Conventions.Add(new PageQueryBindingConvention());
                })
                .AddJsonOptions(o => JsonDefaults.Configure(o.JsonSerializerOptions))
                .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = ModelValidation.ToProblem);
            services.AddExceptionHandler<ProblemExceptionHandler>();
            services.AddProblemDetails();
            services.AddOpenApi("v1", o => o.AddDocumentTransformer((doc, _, _) =>
            {
                doc.Info.Title = "LogiFlow API";
                doc.Info.Version = "v1";
                doc.Info.Description = "API REST do LogiFlow. Exemplos com dados fictícios. Erros em application/problem+json (RFC 9457).";
                return Task.CompletedTask;
            }));
            services.AddHealthChecks().AddCheck<ReadinessCheck>("ready", tags: ["ready"]);

            services.Configure<ForwardedHeadersOptions>(o =>
            {
                // Somente proxies da rede interna do Compose (Nginx) são confiáveis para cabeçalhos encaminhados.
                o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                o.KnownIPNetworks.Clear();
                o.KnownProxies.Clear();
                o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("172.16.0.0/12"));
                o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("10.0.0.0/8"));
                o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("192.168.0.0/16"));
            });

            services.AddRateLimiter(o =>
            {
                o.RejectionStatusCode = 429;
                o.OnRejected = async (ctx, ct) =>
                {
                    var retry = ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var ra) ? ra : TimeSpan.FromSeconds(60);
                    await ProblemExceptionHandler.WriteAsync(ctx.HttpContext, Errors.TooMany(retry), ct);
                };
                o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                {
                    var path = http.Request.Path.Value ?? "";
                    var who = http.User.FindFirst("sub")?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "anon";
                    var (limit, key) = path.StartsWith("/api/v1/cliente", StringComparison.Ordinal) ? (120, "c:" + who)
                        : path.StartsWith("/api/v1/admin/arquivos", StringComparison.Ordinal) && HttpMethods.IsPost(http.Request.Method) ? (10, "u:" + who)
                        : path.StartsWith("/api/v1/admin", StringComparison.Ordinal) ? (240, "a:" + who)
                        : (600, "o:" + who);
                    if (http.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<LogiFlowOptions>>().Value.Auth.DisableRateLimits)
                        return RateLimitPartition.GetNoLimiter(key);
                    return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = limit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
                    });
                });
            });
            return services;
        }

        public static WebApplication UseLogiFlow(this WebApplication app)
        {
            app.UseForwardedHeaders();
            app.UseExceptionHandler();
            app.UseMiddleware<CorrelationMiddleware>();
            app.UseMiddleware<SecurityHeadersMiddleware>();
            app.UseAuthentication();
            app.UseRateLimiter();

            if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("LogiFlow:ExposeApiReference"))
            {
                app.MapOpenApi("/openapi/{documentName}.json");
                app.MapScalarApiReference("/referencia-api", o => o.WithTitle("LogiFlow API").WithOpenApiRoutePattern("/openapi/{documentName}.json"));
            }

            app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
            app.MapHealthChecks("/health/ready", new() { Predicate = c => c.Tags.Contains("ready") });
            app.MapControllers();
            return app;
        }
    }
}
