using System.Text;
using Firmeza.Application.Common.Interfaces;
using Firmeza.Application.Interfaces;
using Firmeza.Application.Services;
using Firmeza.Domain.Entities.Identity;
using Firmeza.Infrastructure.DbContext;
using Firmeza.Infrastructure.Persistence;
using Firmeza.Infrastructure.Repositories;
using Firmeza.Infrastructure.Services;
using Firmeza.web.Middlewares;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

// Cargar variables desde archivo .env local si existe (no sobrescribe variables del sistema/hosting)
DatabaseConnectionHelper.LoadDotEnvIfPresent();

var builder = WebApplication.CreateBuilder(args);

// Soporte nativo para puerto dinámico inyectado por plataformas PaaS (Render / Railway / Fly.io)
var dynamicPort = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(dynamicPort) &&
    string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{dynamicPort}");
}

// Configuración para soporte simultáneo de MVC/Razor Views y API Controllers
builder.Services.AddControllersWithViews();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Firmeza API", Version = "v1" });
    var securityScheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Description = "JWT Authorization header usando el esquema Bearer. Ejemplo: \"Bearer {token}\"",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    };

    c.AddSecurityDefinition("Bearer", securityScheme);
    c.AddSecurityRequirement(doc => new OpenApiSecurityRequirement
    {
        { new OpenApiSecuritySchemeReference("Bearer"), new List<string>() }
    });

    // Evitar colisión de esquemas DTOs (ej. LoginRequestDto)
    c.CustomSchemaIds(type => type.FullName);
});
builder.Services.AddOpenApi();

// Configuración de encabezados reenviados detrás de proxy inverso (Render / Cloudflare / Nginx)
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// Configuración de persistencia con PostgreSQL / Supabase (URI o clave-valor Npgsql con SSL)
var connectionString = DatabaseConnectionHelper.ResolveConnectionString(builder.Configuration);

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(connectionString, npgsql =>
    {
        npgsql.MigrationsAssembly(typeof(ApplicationDbContext).Assembly.FullName);
        npgsql.EnableRetryOnFailure(
            maxRetryCount: 3,
            maxRetryDelay: TimeSpan.FromSeconds(5),
            errorCodesToAdd: null);
    }));

// =========================================================================
// Configuración de ASP.NET Core Identity
// =========================================================================
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Password.RequiredLength = 6;
        options.Password.RequireDigit = true;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireLowercase = false;
        options.User.RequireUniqueEmail = true;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

// Repositorios
builder.Services.AddScoped<IEnterpriseRepository, EnterpriseRepository>();
builder.Services.AddScoped<IClientRepository, ClientRepository>();
builder.Services.AddScoped<IEmployeeRepository, EmployeeRepository>();
builder.Services.AddScoped<IProductRepository, ProductRepository>();
builder.Services.AddScoped<ISaleRepository, SaleRepository>();
builder.Services.AddScoped<ISupplierRepository, SupplierRepository>();
builder.Services.AddScoped<IPurchaseRepository, PurchaseRepository>();

// Servicios de aplicación e infraestructura
builder.Services.AddScoped<IPasswordHasher, PasswordHasher>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IClientService, ClientService>();
builder.Services.AddScoped<IEmployeeService, EmployeeService>();
builder.Services.AddScoped<IEmployeeValidationService, EmployeeValidationService>();
builder.Services.AddScoped<ISaleService, SaleService>();
builder.Services.AddScoped<ISupplierService, SupplierService>();
builder.Services.AddScoped<IPurchaseService, PurchaseService>();
builder.Services.AddSingleton<IProductService, ProductService>();
builder.Services.AddScoped<IProductBulkImportService, ProductBulkImportService>();

// Configuración unificada de autenticación JWT desde variables de entorno
var secretKey = JwtTokenGenerator.ResolveSecretKey(builder.Configuration, builder.Environment.IsDevelopment());
var issuer = JwtTokenGenerator.ResolveIssuer(builder.Configuration);
var audience = JwtTokenGenerator.ResolveAudience(builder.Configuration);

builder.Services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = issuer,
            ValidAudience = audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey))
        };
    });

// Configuración dinámica de CORS (Local + Producción en Render / Vercel / dominios configurados por entorno)
var configuredOrigins = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "https://firmeza.onrender.com",
    "http://localhost:4200",
    "http://localhost:3000",
    "http://localhost:5173"
};

var arrayOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
if (arrayOrigins is not null)
{
    foreach (var origin in arrayOrigins.Where(o => !string.IsNullOrWhiteSpace(o)))
    {
        configuredOrigins.Add(origin.Trim().TrimEnd('/'));
    }
}

var rawEnvOrigins = string.Join(
    ",",
    builder.Configuration["CORS_ALLOWED_ORIGINS"],
    builder.Configuration["Cors:AllowedOrigins"],
    Environment.GetEnvironmentVariable("FRONTEND_URL"));

foreach (var origin in rawEnvOrigins.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
{
    configuredOrigins.Add(origin.TrimEnd('/'));
}

var allowVercelPreviews = builder.Configuration.GetValue("Cors:AllowVercelPreviews", true);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAngular", policy =>
    {
        policy.SetIsOriginAllowed(origin =>
              {
                  if (string.IsNullOrWhiteSpace(origin))
                  {
                      return false;
                  }

                  var normalized = origin.Trim().TrimEnd('/');
                  if (configuredOrigins.Contains(normalized))
                  {
                      return true;
                  }

                  if (allowVercelPreviews &&
                      Uri.TryCreate(normalized, UriKind.Absolute, out var uri) &&
                      uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) &&
                      uri.Host.EndsWith(".vercel.app", StringComparison.OrdinalIgnoreCase))
                  {
                      return true;
                  }

                  return false;
              })
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

var app = builder.Build();

// =========================================================================
// MODO CLI: Ejecución bajo demanda de Migraciones, Seeder y Verificación BD
// Uso: dotnet run --project src/Firmeza.web -- --migrate-and-seed
// =========================================================================
var cliMigrate = args.Contains("--migrate", StringComparer.OrdinalIgnoreCase) ||
                 args.Contains("--migrate-and-seed", StringComparer.OrdinalIgnoreCase);
var cliSeed = args.Contains("--seed", StringComparer.OrdinalIgnoreCase) ||
              args.Contains("--migrate-and-seed", StringComparer.OrdinalIgnoreCase);
var cliVerify = args.Contains("--verify-db", StringComparer.OrdinalIgnoreCase);

if (cliMigrate || cliSeed || cliVerify)
{
    using var cliScope = app.Services.CreateScope();
    var db = cliScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    var cliLogger = cliScope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("FirmezaCli");

    if (cliMigrate)
    {
        cliLogger.LogInformation("Aplicando migraciones pendientes de Entity Framework Core en PostgreSQL...");
        await db.Database.MigrateAsync();
        cliLogger.LogInformation("Migraciones aplicadas correctamente.");
    }

    DatabaseTableCounts counts = cliSeed
        ? await FirmezaDbSeeder.SeedAsync(app.Services)
        : await FirmezaDbSeeder.GetTableCountsAsync(db);

    var appliedMigrations = await db.Database.GetAppliedMigrationsAsync();
    Console.WriteLine("=============================================================");
    Console.WriteLine(" RESUMEN DE BASE DE DATOS POSTGRESQL / SUPABASE — FIRMEZA");
    Console.WriteLine("=============================================================");
    Console.WriteLine($" Migraciones aplicadas : {appliedMigrations.Count()}");
    Console.WriteLine($" AspNetRoles           : {counts.Roles}");
    Console.WriteLine($" AspNetUsers           : {counts.Users}");
    Console.WriteLine($" Enterprises           : {counts.Enterprises}");
    Console.WriteLine($" Employees             : {counts.Employees}");
    Console.WriteLine($" Clients               : {counts.Clients}");
    Console.WriteLine($" Suppliers             : {counts.Suppliers}");
    Console.WriteLine($" Products              : {counts.Products}");
    Console.WriteLine($" Purchases             : {counts.Purchases}");
    Console.WriteLine($" PurchaseDetails       : {counts.PurchaseDetails}");
    Console.WriteLine($" Sales                 : {counts.Sales}");
    Console.WriteLine($" SaleDetails           : {counts.SaleDetails}");
    Console.WriteLine("=============================================================");
    return;
}

// =========================================================================
// INICIALIZACIÓN EN ARRANQUE (Migraciones automáticas + Roles / Seeder)
// =========================================================================
var autoSeed = builder.Configuration.GetValue("Database:AutoSeed", false);

using (var scope = app.Services.CreateScope())
{
    var startupLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

    try
    {
        // Aplicar siempre cualquier migración pendiente antes de crear roles o ejecutar el seeder
        startupLogger.LogInformation("Verificando y aplicando migraciones pendientes de Entity Framework Core...");
        await db.Database.MigrateAsync();

        if (autoSeed)
        {
            startupLogger.LogInformation("Database:AutoSeed activo. Ejecutando seeder idempotente...");
            await FirmezaDbSeeder.SeedAsync(app.Services);
        }
        else
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            string[] roles = ["Enterprise", "Client", "Employee", "Administrator", "Seller", "Cashier"];
            foreach (var role in roles)
            {
                if (!await roleManager.RoleExistsAsync(role))
                {
                    await roleManager.CreateAsync(new IdentityRole(role));
                }
            }
        }
    }
    catch (Exception ex)
    {
        startupLogger.LogError(ex, "Error durante la inicialización de base de datos en el arranque.");
        throw;
    }
}

// =========================================================================
// PIPELINE HTTP
// =========================================================================
app.UseForwardedHeaders();
app.UseMiddleware<ExceptionHandlingMiddleware>();

var enableSwagger = app.Environment.IsDevelopment() ||
                    builder.Configuration.GetValue("Swagger:Enabled", true);
if (enableSwagger)
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Firmeza API v1");
    });
    app.MapOpenApi();
}

if (!app.Environment.IsProduction())
{
    app.UseHttpsRedirection();
}

app.UseStaticFiles();
app.UseRouting();
app.UseCors("AllowAngular");

app.UseAuthentication();
app.UseAuthorization();

app.UseMiddleware<RoleAccessControlMiddleware>();
app.UseMiddleware<BulkImportGuardMiddleware>();

// Endpoint de Healthcheck para Render / monitoreo de producción
var healthHandler = async (ApplicationDbContext db, IConfiguration config, CancellationToken ct) =>
{
    var dbHealthy = await db.Database.CanConnectAsync(ct);
    var payload = new
    {
        status = dbHealthy ? "Healthy" : "Degraded",
        service = "Firmeza API (.NET 10)",
        environment = app.Environment.EnvironmentName,
        database = dbHealthy ? "Connected" : "Unreachable",
        supabaseUrl = config["Supabase:Url"],
        timestamp = DateTime.UtcNow
    };

    return dbHealthy
        ? Results.Ok(payload)
        : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
};

app.MapGet("/health", healthHandler).AllowAnonymous();
app.MapGet("/api/health", healthHandler).AllowAnonymous();

app.MapControllers();
app.MapDefaultControllerRoute();

app.Run();
