using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LogiFlow.Api.Infrastructure.Data;

/// <summary>Usado só pelo dotnet-ef (geração de migrations em container); não conecta ao banco.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var b = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=design;Database=design", n => n.MigrationsHistoryTable("__EFMigrationsHistory", "public"))
            .UseSnakeCaseNamingConvention();
        return new AppDbContext(b.Options, TimeProvider.System);
    }
}
