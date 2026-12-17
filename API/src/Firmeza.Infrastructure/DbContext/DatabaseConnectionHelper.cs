using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Firmeza.Infrastructure.DbContext;

/// <summary>
/// Utilidad centralizada para cargar variables desde archivos .env locales y normalizar
/// cadenas de conexión PostgreSQL / Supabase (tanto en formato URI postgresql:// como clave-valor Npgsql),
/// garantizando TLS/SSL requerido por Supabase.
/// </summary>
public static class DatabaseConnectionHelper
{
    private static readonly string[] PasswordPlaceholders =
    [
        "[YOUR-DATABASE-PASSWORD]",
        "[YOUR-PASSWORD]",
        "<YOUR-PASSWORD>",
        "PEGA_AQUI",
        "PEGA_AQUÍ",
        "CHANGE_ME"
    ];

    /// <summary>
    /// Carga variables de un archivo .env en el entorno del proceso actual (si existe en el directorio
    /// actual o ancestros), sin sobrescribir variables ya definidas en el sistema operativo o contenedor.
    /// </summary>
    public static void LoadDotEnvIfPresent(string? startDirectory = null)
    {
        var dir = new DirectoryInfo(startDirectory ?? Directory.GetCurrentDirectory());
        var visited = 0;

        while (dir is not null && visited < 6)
        {
            var candidate = Path.Combine(dir.FullName, ".env");
            if (File.Exists(candidate))
            {
                ParseAndLoadEnvFile(candidate);
                break;
            }

            var apiCandidate = Path.Combine(dir.FullName, "API", ".env");
            if (File.Exists(apiCandidate))
            {
                ParseAndLoadEnvFile(apiCandidate);
                break;
            }

            dir = dir.Parent;
            visited++;
        }
    }

    private static void ParseAndLoadEnvFile(string filePath)
    {
        foreach (var rawLine in File.ReadAllLines(filePath))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("export ", StringComparison.OrdinalIgnoreCase))
            {
                line = line[7..].Trim();
            }

            var separatorIndex = line.IndexOf('=');
            if (separatorIndex <= 0)
            {
                continue;
            }

            var key = line[..separatorIndex].Trim();
            var value = line[(separatorIndex + 1)..].Trim();

            if (value.Length >= 2 &&
                ((value.StartsWith('"') && value.EndsWith('"')) ||
                 (value.StartsWith('\'') && value.EndsWith('\''))))
            {
                value = value[1..^1];
            }

            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    /// <summary>
    /// Resuelve y valida la cadena de conexión PostgreSQL desde IConfiguration o variables de entorno,
    /// convirtiendo URIs postgresql:// a formato Npgsql con SSL configurado para Supabase.
    /// </summary>
    public static string ResolveConnectionString(IConfiguration? configuration = null, bool allowOfflineDesignTimeFallback = false)
    {
        LoadDotEnvIfPresent();

        var raw = FirstNonEmpty(
            Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection"),
            configuration?.GetConnectionString("DefaultConnection"),
            Environment.GetEnvironmentVariable("DATABASE_URL"),
            configuration?["DATABASE_URL"],
            Environment.GetEnvironmentVariable("SUPABASE_DB_URL"),
            configuration?["SUPABASE_DB_URL"]);

        if (string.IsNullOrWhiteSpace(raw))
        {
            if (allowOfflineDesignTimeFallback)
            {
                return "Host=localhost;Port=5432;Database=postgres;Username=postgres";
            }

            throw new InvalidOperationException(
                "No se encontró la cadena de conexión a PostgreSQL. Configure la variable de entorno " +
                "'ConnectionStrings__DefaultConnection' (o 'DATABASE_URL') en su archivo .env local o en el panel de hosting.");
        }

        foreach (var placeholder in PasswordPlaceholders)
        {
            if (raw.Contains(placeholder, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"La cadena de conexión contiene el marcador '{placeholder}' sin reemplazar. " +
                    "Sustitúyalo por la contraseña real de PostgreSQL en Supabase dentro de su variable de entorno.");
            }
        }

        return NormalizeToNpgsql(raw.Trim());
    }

    /// <summary>
    /// Convierte cadenas URI (postgres:// o postgresql://) o cadenas clave-valor Npgsql en una cadena
    /// canónica validada, forzando SSL Mode=Require cuando el host pertenece a Supabase.
    /// </summary>
    public static string NormalizeToNpgsql(string connectionString)
    {
        NpgsqlConnectionStringBuilder builder;

        if (connectionString.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
            connectionString.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(connectionString, UriKind.Absolute, out var uri))
            {
                throw new InvalidOperationException(
                    "El formato de la URI PostgreSQL no es válido. Verifique caracteres especiales en la contraseña (use URL-encoding si contiene '@', ':', '/' o '#').");
            }

            var userInfo = uri.UserInfo.Split(':', 2);
            var username = userInfo.Length > 0 ? Uri.UnescapeDataString(userInfo[0]) : string.Empty;
            var password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : string.Empty;
            var database = uri.AbsolutePath.Trim('/');
            if (string.IsNullOrWhiteSpace(database))
            {
                database = "postgres";
            }

            builder = new NpgsqlConnectionStringBuilder
            {
                Host = uri.Host,
                Port = uri.Port > 0 ? uri.Port : 5432,
                Database = Uri.UnescapeDataString(database),
                Username = username,
                Password = password
            };

            if (!string.IsNullOrWhiteSpace(uri.Query))
            {
                var queryParams = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
                foreach (var param in queryParams)
                {
                    var kv = param.Split('=', 2);
                    if (kv.Length == 2 &&
                        kv[0].Equals("sslmode", StringComparison.OrdinalIgnoreCase) &&
                        Enum.TryParse<SslMode>(kv[1], ignoreCase: true, out var parsedSsl))
                    {
                        builder.SslMode = parsedSsl;
                    }
                }
            }
        }
        else
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString);
        }

        var isSupabaseHost = !string.IsNullOrWhiteSpace(builder.Host) &&
                             (builder.Host.Contains("supabase.co", StringComparison.OrdinalIgnoreCase) ||
                              builder.Host.Contains("supabase.com", StringComparison.OrdinalIgnoreCase));

        if (isSupabaseHost)
        {
            if (builder.SslMode is SslMode.Disable or SslMode.Allow or SslMode.Prefer)
            {
                builder.SslMode = SslMode.Require;
            }
        }

        if (builder.Timeout == 15)
        {
            builder.Timeout = 30;
        }

        if (builder.CommandTimeout == 30)
        {
            builder.CommandTimeout = 60;
        }

        return builder.ConnectionString;
    }

    private static string? FirstNonEmpty(params string?[] candidates) =>
        candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
}
