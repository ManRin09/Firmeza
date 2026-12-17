using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Firmeza.Infrastructure.DbContext;

/// <summary>
/// Fábrica en tiempo de diseño para comandos de Entity Framework Core CLI (dotnet ef migrations / database update).
/// Lee la conexión exclusivamente desde variables de entorno o archivo .env local sin exponer secretos en código.
/// </summary>
public class ApplicationDbContextFactory : IDesignTimeDbContextFactory<ApplicationDbContext>
{
    public ApplicationDbContext CreateDbContext(string[] args)
    {
        DatabaseConnectionHelper.LoadDotEnvIfPresent();

        var allowOffline = string.Equals(
            Environment.GetEnvironmentVariable("EF_DESIGN_TIME_OFFLINE"),
            "true",
            StringComparison.OrdinalIgnoreCase);

        var connectionString = DatabaseConnectionHelper.ResolveConnectionString(
            configuration: null,
            allowOfflineDesignTimeFallback: allowOffline);

        var optionsBuilder = new DbContextOptionsBuilder<ApplicationDbContext>();
        optionsBuilder.UseNpgsql(connectionString, npgsql =>
        {
            npgsql.MigrationsAssembly(typeof(ApplicationDbContext).Assembly.FullName);
            npgsql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(5), errorCodesToAdd: null);
        });

        return new ApplicationDbContext(optionsBuilder.Options);
    }
}
