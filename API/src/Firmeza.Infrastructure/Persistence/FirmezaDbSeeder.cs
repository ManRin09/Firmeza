using Firmeza.Application.Interfaces;
using Firmeza.Domain.Entities;
using Firmeza.Domain.Entities.Identity;
using Firmeza.Infrastructure.DbContext;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Firmeza.Infrastructure.Persistence;

public record DatabaseTableCounts(
    int Roles,
    int Users,
    int Enterprises,
    int Employees,
    int Clients,
    int Suppliers,
    int Products,
    int Purchases,
    int PurchaseDetails,
    int Sales,
    int SaleDetails);

/// <summary>
/// Seeder idempotente de producción y pruebas para la ferretería Firmeza.
/// Puede ejecutarse múltiples veces sin duplicar registros ni violar restricciones únicas.
/// </summary>
public static class FirmezaDbSeeder
{
    private static readonly string[] SystemRoles =
    [
        "Enterprise",
        "Administrator",
        "Client",
        "Employee",
        "Seller",
        "Cashier"
    ];

    public static async Task<DatabaseTableCounts> SeedAsync(
        IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;

        var context = provider.GetRequiredService<ApplicationDbContext>();
        var roleManager = provider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var passwordHasher = provider.GetRequiredService<IPasswordHasher>();
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("FirmezaDbSeeder");

        logger.LogInformation("Iniciando verificación y carga idempotente de datos iniciales para Ferretería Firmeza...");

        // 1. Roles del sistema
        foreach (var roleName in SystemRoles)
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                var roleResult = await roleManager.CreateAsync(new IdentityRole(roleName));
                if (!roleResult.Succeeded)
                {
                    var err = string.Join(", ", roleResult.Errors.Select(e => e.Description));
                    throw new InvalidOperationException($"No fue posible crear el rol '{roleName}': {err}");
                }
            }
        }

        // 2. Usuario Administrador / Cuenta Empresa Principal
        const string adminEmail = "admin@firmeza.com";
        const string adminPassword = "Firmeza2026*";
        const string enterpriseTaxId = "901.458.720-3";
        const string enterpriseName = "Ferretería Industrial Firmeza S.A.S.";

        var adminUser = await userManager.FindByEmailAsync(adminEmail);
        if (adminUser is null)
        {
            adminUser = new ApplicationUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                EmailConfirmed = true,
                FullName = enterpriseName,
                CreatedAt = DateTime.UtcNow
            };

            var createAdminResult = await userManager.CreateAsync(adminUser, adminPassword);
            if (!createAdminResult.Succeeded)
            {
                var err = string.Join(", ", createAdminResult.Errors.Select(e => e.Description));
                throw new InvalidOperationException($"Error creando usuario administrador semilla: {err}");
            }
        }

        if (!await userManager.IsInRoleAsync(adminUser, "Enterprise"))
        {
            await userManager.AddToRoleAsync(adminUser, "Enterprise");
        }

        if (!await userManager.IsInRoleAsync(adminUser, "Administrator"))
        {
            await userManager.AddToRoleAsync(adminUser, "Administrator");
        }

        var enterprise = await context.Enterprises
            .FirstOrDefaultAsync(
                e => e.TaxId == enterpriseTaxId || e.CorporateEmail == adminEmail,
                cancellationToken);

        if (enterprise is null)
        {
            enterprise = new Enterprise
            {
                BusinessName = enterpriseName,
                TaxId = enterpriseTaxId,
                ContactName = "Ricardo Montoya Salazar",
                CorporateEmail = adminEmail,
                CorporatePhone = "+57 601 745 8900",
                PasswordHash = adminUser.PasswordHash ?? passwordHasher.Hash(adminPassword),
                CreatedAt = DateTime.UtcNow,
                IsActive = true,
                UserId = adminUser.Id
            };

            await context.Enterprises.AddAsync(enterprise, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }
        else if (string.IsNullOrWhiteSpace(enterprise.UserId))
        {
            enterprise.UserId = adminUser.Id;
            await context.SaveChangesAsync(cancellationToken);
        }

        // 3. Empleados operativos (inicio de sesión por cédula)
        var seedEmployees = new (string Doc, string FullName, string Phone, string Role)[]
        {
            ("1020458910", "Juan Sebastián Morales", "+57 311 420 5510", "Administrator"),
            ("1032784512", "Valentina Ríos Castaño", "+57 314 680 9921", "Seller"),
            ("1018563209", "Diego Alejandro Torres", "+57 320 515 7743", "Cashier")
        };

        foreach (var emp in seedEmployees)
        {
            var exists = await context.Employees
                .AnyAsync(e => e.DocumentNumber == emp.Doc, cancellationToken);

            if (!exists)
            {
                await context.Employees.AddAsync(new Employee
                {
                    DocumentNumber = emp.Doc,
                    FullName = emp.FullName,
                    Phone = emp.Phone,
                    Role = emp.Role,
                    PasswordHash = passwordHasher.Hash(adminPassword),
                    IsActive = true,
                    EnterpriseId = enterprise.Id,
                    CreatedAt = DateTime.UtcNow
                }, cancellationToken);
            }
        }

        await context.SaveChangesAsync(cancellationToken);

        // 4. Clientes (cuentas Identity + entidad Client)
        var seedClients = new (string Email, string FirstName, string LastName, string Doc, string Phone)[]
        {
            ("carlos.mendoza@constructoraandes.co", "Carlos", "Mendoza", "79845120", "+57 310 458 1122"),
            ("laura.gomez@obrasciviles.co", "Laura", "Gómez", "52918340", "+57 315 892 3344"),
            ("andres.ramirez@gmail.com", "Andrés", "Ramírez", "1015432890", "+57 300 612 7788")
        };

        const string clientPassword = "Cliente2026*";
        var clientEntities = new List<Client>();

        foreach (var cli in seedClients)
        {
            var clientUser = await userManager.FindByEmailAsync(cli.Email);
            if (clientUser is null)
            {
                clientUser = new ApplicationUser
                {
                    UserName = cli.Email,
                    Email = cli.Email,
                    EmailConfirmed = true,
                    FullName = $"{cli.FirstName} {cli.LastName}",
                    CreatedAt = DateTime.UtcNow
                };

                var res = await userManager.CreateAsync(clientUser, clientPassword);
                if (!res.Succeeded)
                {
                    var err = string.Join(", ", res.Errors.Select(e => e.Description));
                    throw new InvalidOperationException($"Error creando cliente semilla '{cli.Email}': {err}");
                }
            }

            if (!await userManager.IsInRoleAsync(clientUser, "Client"))
            {
                await userManager.AddToRoleAsync(clientUser, "Client");
            }

            var clientEntity = await context.Clients
                .FirstOrDefaultAsync(c => c.Email == cli.Email, cancellationToken);

            if (clientEntity is null)
            {
                clientEntity = new Client
                {
                    DocumentNumber = cli.Doc,
                    FirstName = cli.FirstName,
                    LastName = cli.LastName,
                    Email = cli.Email,
                    Phone = cli.Phone,
                    PasswordHash = clientUser.PasswordHash ?? passwordHasher.Hash(clientPassword),
                    CreatedAt = DateTime.UtcNow,
                    IsActive = true,
                    EnterpriseId = enterprise.Id,
                    UserId = clientUser.Id
                };

                await context.Clients.AddAsync(clientEntity, cancellationToken);
                await context.SaveChangesAsync(cancellationToken);
            }

            clientEntities.Add(clientEntity);
        }

        // 5. Proveedores de insumos ferreteros
        var seedSuppliers = new (string TaxId, string Name, string Contact, string Email, string Phone, string Address)[]
        {
            ("890.900.148-2", "Cementos Argos Industrial S.A.", "Jorge Hernán Vélez", "pedidos@argos-industrial.co", "+57 604 319 8400", "Zona Industrial Mamonal Km 4, Cartagena"),
            ("860.002.534-7", "Aceros Diaco & Perfiles Estructurales", "Marta Lucía Pineda", "ventas.corporativas@diaco-aceros.co", "+57 601 485 2200", "Parque Industrial Cazucá Bodega 14, Soacha"),
            ("900.312.845-1", "Stanley Black & Decker Colombia", "Felipe Arango Mejía", "canal.ferretero@sbdinc.co", "+57 601 658 9000", "Zona Franca Fontibón Módulo 8, Bogotá"),
            ("800.194.620-5", "Pavco Wavin Tuberías y Conexiones", "Claudia Patricia Rojas", "distribuidores@pavcowavin.co", "+57 601 782 5100", "Autopista Sur # 71-75, Bogotá")
        };

        var supplierByTaxId = new Dictionary<string, Supplier>();
        foreach (var sup in seedSuppliers)
        {
            var existingSupplier = await context.Suppliers
                .FirstOrDefaultAsync(
                    s => s.EnterpriseId == enterprise.Id && s.TaxId == sup.TaxId,
                    cancellationToken);

            if (existingSupplier is null)
            {
                existingSupplier = new Supplier
                {
                    TaxId = sup.TaxId,
                    Name = sup.Name,
                    ContactName = sup.Contact,
                    Email = sup.Email,
                    Phone = sup.Phone,
                    Address = sup.Address,
                    IsActive = true,
                    EnterpriseId = enterprise.Id,
                    CreatedAt = DateTime.UtcNow
                };

                await context.Suppliers.AddAsync(existingSupplier, cancellationToken);
                await context.SaveChangesAsync(cancellationToken);
            }

            supplierByTaxId[sup.TaxId] = existingSupplier;
        }

        // 6. Catálogo e Inventario de Productos de Ferretería (8 categorías)
        Guid? registeredByGuid = Guid.TryParse(adminUser.Id, out var parsedAdminGuid)
            ? parsedAdminGuid
            : null;

        var seedProducts = new (
            string Sku,
            string Barcode,
            string Name,
            string Description,
            string Category,
            string CategoryDetail,
            string Unit,
            string Location,
            decimal Cost,
            decimal Price,
            int Stock,
            int MinStock)[]
        {
            ("FER-CEM-001", "7702011001015", "Cemento Gris Uso General Argos 50 kg", "Cemento Portland tipo UG para concreto estructural, morteros de pega y pañete.", "Construcción y Cementos", "Portland Tipo UG NTC 121", "Bolsa", "Nave A-P01-R1", 22500m, 29900m, 180, 30),
            ("FER-VAR-002", "7702011002029", "Varilla Corrugada Acero Grado 60 1/2\" x 6m", "Barra corrugada de acero figurado sismorresistente NTC 2289 para refuerzo de concreto.", "Aceros y Perfiles", "Acero Sismorresistente W60", "Unidad", "Patio Estructural B-01", 24800m, 33500m, 140, 25),
            ("FER-TAL-003", "8859116154201", "Taladro Percutor Inalámbrico DeWalt 20V MAX Brushless", "Taladro percutor 1/2\" motor sin escobillas, incluye 2 baterías XR 2.0Ah, cargador y maletín.", "Herramientas Eléctricas", "Línea Industrial 20V XR", "Unidad", "Bodega Segura H-02", 520000m, 689000m, 16, 5),
            ("FER-PUL-004", "3165140958219", "Pulidora Angular Bosch GWS 9-125 900W 4-1/2\"", "Miniesmeriladora profesional de 900W, 11.000 RPM con guarda de protección анти-rotación.", "Herramientas Eléctricas", "Línea Heavy Duty 900W", "Unidad", "Bodega Segura H-03", 245000m, 329000m, 12, 4),
            ("FER-MAR-005", "0076174515060", "Martillo Carpintero Uña Curva Stanley 16 oz Fibra", "Cabeza forjada en acero alto carbono y mango de fibra de vidrio antivibración.", "Herramientas Manuales", "Acero Forjado 16 oz", "Unidad", "Nave B-P02-R3", 26000m, 38900m, 45, 10),
            ("FER-JGO-006", "0076174860122", "Juego de Llaves Mixtas Cromo Vanadio Stanley 12 Piezas", "Set milimétrico de 8mm a 19mm acabado satinado anticorrosivo ANSI B107.6.", "Herramientas Manuales", "Cromo Vanadio Métrico", "Juego", "Nave B-P02-R4", 89000m, 129900m, 22, 6),
            ("FER-TOR-007", "7707245901124", "Caja Tornillo Drywall 6x1\" Punta Aguda Fosfatado (1000 u)", "Tornillo autoperforante negro fosfatado para fijación de placas de yeso a perfilería liviana.", "Fijaciones y Tornillería", "Fosfatado Punta Aguda", "Caja", "Nave B-P04-R1", 19500m, 28500m, 90, 15),
            ("FER-PER-008", "7707245902480", "Perno Hexagonal Grado 8 Galvanizado 1/2\" x 3\" (Caja x50)", "Tornillería estructural de alta resistencia SAE J429 Grado 8 con recubrimiento zincado.", "Fijaciones y Tornillería", "SAE Grado 8 Estructural", "Caja", "Nave B-P04-R2", 64000m, 89500m, 4, 8),
            ("FER-PVC-009", "7702158004120", "Tubo PVC Presión Pavco RDE 21 1/2\" x 6m", "Tubería hidráulica para conducción de agua potable a presión a temperatura ambiente (200 PSI).", "Plomería y PVC", "Hidráulico RDE 21 NTC 382", "Unidad", "Patio Tuberías C-01", 14200m, 21500m, 110, 20),
            ("FER-PVC-010", "7702158009842", "Soldadura Líquida PVC Pavco 1/4 Galón", "Cemento solvente de viscosidad media para uniones hidráulicas de PVC hasta 6 pulgadas.", "Plomería y PVC", "Solvente Hidráulico ASTM D2564", "Unidad", "Nave C-P01-R2", 58000m, 79900m, 28, 6),
            ("FER-PIN-011", "7702073115026", "Vinilo Tipo 1 Pintuco Blanco Puro Lavable Cuñete 5 Gal", "Pintura acrílica base agua de máxima lavabilidad y alto cubrimiento para interiores y exteriores.", "Pinturas y Acabados", "Acrílico Tipo 1 NTC 1335", "Cuñete", "Nave D-P01-R1", 215000m, 289000m, 18, 5),
            ("FER-EPP-012", "0051131274112", "Casco de Seguridad Industrial Dieléctrico 3M H-700 Ratchet", "Casco Clase E certificado ANSI/ISEA Z89.1 hasta 20.000V con suspensión de 4 puntos.", "Seguridad Industrial", "Dieléctrico Clase E ANSI Z89.1", "Unidad", "Nave D-P03-R2", 34000m, 49900m, 35, 10)
        };

        var productBySku = new Dictionary<string, Product>();
        foreach (var item in seedProducts)
        {
            var existingProduct = await context.Products
                .FirstOrDefaultAsync(
                    p => p.EnterpriseId == enterprise.Id && p.Sku == item.Sku,
                    cancellationToken);

            if (existingProduct is null)
            {
                existingProduct = new Product
                {
                    Id = Guid.NewGuid(),
                    Sku = item.Sku,
                    Barcode = item.Barcode,
                    Name = item.Name,
                    Description = item.Description,
                    Category = item.Category,
                    CategoryDetail = item.CategoryDetail,
                    UnitOfMeasure = item.Unit,
                    Location = item.Location,
                    CostPrice = item.Cost,
                    Price = item.Price,
                    Stock = item.Stock,
                    StockReserved = 0,
                    MinStock = item.MinStock,
                    IsActive = true,
                    RegisteredById = registeredByGuid,
                    EnterpriseId = enterprise.Id,
                    LastMovement = enterpriseName,
                    CreatedAt = DateTime.UtcNow
                };

                await context.Products.AddAsync(existingProduct, cancellationToken);
                await context.SaveChangesAsync(cancellationToken);
            }

            productBySku[item.Sku] = existingProduct;
        }

        // 7. Órdenes de Compra / Abastecimiento (idempotente por PurchaseNumber)
        if (!await context.Purchases.AnyAsync(
                p => p.EnterpriseId == enterprise.Id && p.PurchaseNumber == "OC-2026-0001",
                cancellationToken))
        {
            var argos = supplierByTaxId["890.900.148-2"];
            var cemento = productBySku["FER-CEM-001"];

            var purchase1 = new Purchase
            {
                PurchaseNumber = "OC-2026-0001",
                SupplierId = argos.Id,
                TotalAmount = 100 * 22500m,
                Status = "Received",
                PaymentMethod = "Transferencia Bancaria",
                Notes = "Abastecimiento mensual de cemento gris estructural 50 kg.",
                ReceivedBy = "Juan Sebastián Morales",
                EnterpriseId = enterprise.Id,
                CreatedAt = DateTime.UtcNow.AddDays(-5),
                Details =
                [
                    new PurchaseDetail
                    {
                        ProductId = cemento.Id,
                        Quantity = 100,
                        UnitCost = 22500m
                    }
                ]
            };

            await context.Purchases.AddAsync(purchase1, cancellationToken);
        }

        if (!await context.Purchases.AnyAsync(
                p => p.EnterpriseId == enterprise.Id && p.PurchaseNumber == "OC-2026-0002",
                cancellationToken))
        {
            var stanley = supplierByTaxId["900.312.845-1"];
            var taladro = productBySku["FER-TAL-003"];
            var martillo = productBySku["FER-MAR-005"];

            var purchase2 = new Purchase
            {
                PurchaseNumber = "OC-2026-0002",
                SupplierId = stanley.Id,
                TotalAmount = (10 * 520000m) + (25 * 26000m),
                Status = "Received",
                PaymentMethod = "Crédito 30 días",
                Notes = "Reposición de herramienta eléctrica e industrial de mostrador.",
                ReceivedBy = "Juan Sebastián Morales",
                EnterpriseId = enterprise.Id,
                CreatedAt = DateTime.UtcNow.AddDays(-3),
                Details =
                [
                    new PurchaseDetail
                    {
                        ProductId = taladro.Id,
                        Quantity = 10,
                        UnitCost = 520000m
                    },
                    new PurchaseDetail
                    {
                        ProductId = martillo.Id,
                        Quantity = 25,
                        UnitCost = 26000m
                    }
                ]
            };

            await context.Purchases.AddAsync(purchase2, cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);

        // 8. Ventas y Movimientos Comerciales (idempotente: solo carga si aún no hay ventas registradas)
        if (!await context.Sales.AnyAsync(cancellationToken))
        {
            var carlos = clientEntities[0];
            var laura = clientEntities[1];

            var cem = productBySku["FER-CEM-001"];
            var varilla = productBySku["FER-VAR-002"];
            var taladro = productBySku["FER-TAL-003"];
            var tornillo = productBySku["FER-TOR-007"];
            var tuboPvc = productBySku["FER-PVC-009"];
            var vinilo = productBySku["FER-PIN-011"];

            var sale1 = new Sale
            {
                ClientId = carlos.Id,
                Quantity = 35,
                TotalAmount = (20 * cem.Price) + (15 * varilla.Price),
                PaymentMethod = "Transferencia",
                IsPaid = true,
                ScheduledBy = "Valentina Ríos Castaño",
                CreatedAt = DateTime.UtcNow.AddDays(-2),
                Details =
                [
                    new SaleDetail { ProductId = cem.Id, Quantity = 20, UnitPrice = cem.Price },
                    new SaleDetail { ProductId = varilla.Id, Quantity = 15, UnitPrice = varilla.Price }
                ]
            };

            // Venta de mostrador a Consumidor Final (ClientId = null)
            var sale2 = new Sale
            {
                ClientId = null,
                Quantity = 3,
                TotalAmount = (1 * taladro.Price) + (2 * tornillo.Price),
                PaymentMethod = "Efectivo",
                IsPaid = true,
                ScheduledBy = "Diego Alejandro Torres",
                CreatedAt = DateTime.UtcNow.AddDays(-1),
                Details =
                [
                    new SaleDetail { ProductId = taladro.Id, Quantity = 1, UnitPrice = taladro.Price },
                    new SaleDetail { ProductId = tornillo.Id, Quantity = 2, UnitPrice = tornillo.Price }
                ]
            };

            // Pedido corporativo agendado pendiente de pago
            var sale3 = new Sale
            {
                ClientId = laura.Id,
                Quantity = 14,
                TotalAmount = (12 * tuboPvc.Price) + (2 * vinilo.Price),
                PaymentMethod = "Crédito Corporativo",
                IsPaid = false,
                ScheduledBy = "Valentina Ríos Castaño",
                CreatedAt = DateTime.UtcNow.AddHours(-6),
                Details =
                [
                    new SaleDetail { ProductId = tuboPvc.Id, Quantity = 12, UnitPrice = tuboPvc.Price },
                    new SaleDetail { ProductId = vinilo.Id, Quantity = 2, UnitPrice = vinilo.Price }
                ]
            };

            await context.Sales.AddRangeAsync([sale1, sale2, sale3], cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }

        var counts = await GetTableCountsAsync(context, cancellationToken);
        logger.LogInformation(
            "Seeder completado exitosamente. Conteos actuales -> Roles: {Roles}, Users: {Users}, Enterprises: {Enterprises}, Employees: {Employees}, Clients: {Clients}, Suppliers: {Suppliers}, Products: {Products}, Purchases: {Purchases}, PurchaseDetails: {PurchaseDetails}, Sales: {Sales}, SaleDetails: {SaleDetails}",
            counts.Roles,
            counts.Users,
            counts.Enterprises,
            counts.Employees,
            counts.Clients,
            counts.Suppliers,
            counts.Products,
            counts.Purchases,
            counts.PurchaseDetails,
            counts.Sales,
            counts.SaleDetails);

        return counts;
    }

    public static async Task<DatabaseTableCounts> GetTableCountsAsync(
        ApplicationDbContext context,
        CancellationToken cancellationToken = default)
    {
        return new DatabaseTableCounts(
            Roles: await context.Roles.CountAsync(cancellationToken),
            Users: await context.Users.CountAsync(cancellationToken),
            Enterprises: await context.Enterprises.CountAsync(cancellationToken),
            Employees: await context.Employees.CountAsync(cancellationToken),
            Clients: await context.Clients.CountAsync(cancellationToken),
            Suppliers: await context.Suppliers.CountAsync(cancellationToken),
            Products: await context.Products.CountAsync(cancellationToken),
            Purchases: await context.Purchases.CountAsync(cancellationToken),
            PurchaseDetails: await context.PurchaseDetails.CountAsync(cancellationToken),
            Sales: await context.Sales.CountAsync(cancellationToken),
            SaleDetails: await context.SaleDetails.CountAsync(cancellationToken));
    }
}
