using log4net; // Necesario para LogManager
using log4net.Config; // Necesario para XmlConfigurator
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using System.Reflection; // Necesario para Assembly
using TATA.BACKEND.PROYECTO1.API.Services;
using TATA.BACKEND.PROYECTO1.CORE.Core.Interfaces;
using TATA.BACKEND.PROYECTO1.CORE.Core.Seed;
using TATA.BACKEND.PROYECTO1.CORE.Core.Services;
using TATA.BACKEND.PROYECTO1.CORE.Core.Settings;
using TATA.BACKEND.PROYECTO1.CORE.Core.Workers;
using TATA.BACKEND.PROYECTO1.CORE.Infraestructure.Repository;
using TATA.BACKEND.PROYECTO1.CORE.Infrastructure.Data;
using TATA.BACKEND.PROYECTO1.CORE.Infrastructure.Repository;
using TATA.BACKEND.PROYECTO1.CORE.Infrastructure.Shared;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
var _configuration = builder.Configuration;
var connectionString = _configuration.GetConnectionString("DevConnection");

// =====================================================
// 1) Cargar archivo log4net.config (FORMA CORRECTA .NET 9)
// =====================================================
var logRepository = LogManager.GetRepository(Assembly.GetEntryAssembly());
XmlConfigurator.Configure(logRepository, new FileInfo("log4net.config"));

// =====================================================
// 2) Providers de Logging de .NET 9 (NO usar AddLog4Net)
// =====================================================
builder.Logging.ClearProviders();
builder.Logging.AddConsole(); // Para ver logs en consola
builder.Logging.AddDebug();   // Para ver logs en VS Debug Output

builder.Services.AddDbContext<Proyecto1SlaDbContext>(options =>
    options.UseSqlServer(connectionString));

// SEEEDERA USUARIO PRO
builder.Services.AddScoped<DataSeeder>();

// CORREO Y ALERTAS
builder.Services.Configure<SmtpSettings>(builder.Configuration.GetSection("SmtpSettings"));
builder.Services.Configure<EmailAutomationSettings>(builder.Configuration.GetSection("EmailAutomationSettings"));
builder.Services.AddTransient<IEmailService, EmailService>();
builder.Services.AddTransient<IAlertaRepository, AlertaRepository>();
builder.Services.AddTransient<IAlertaService, AlertaService>();

// EMAIL AUTOMATION (NUEVOS SERVICIOS)
builder.Services.AddTransient<IEmailAutomationService, EmailAutomationService>();
builder.Services.AddTransient<IEmailConfigService, EmailConfigService>();

// SOLICITUD
builder.Services.AddTransient<ISolicitudRepository, SolicitudRepository>();
builder.Services.AddTransient<ISolicitudService, SolicitudService>();

// ConfigSLA
builder.Services.AddTransient<IConfigSLARepository, ConfigSLARepository>();
builder.Services.AddTransient<IConfigSlaService, ConfigSlaService>();

// RolRegistro
builder.Services.AddTransient<IRolRegistroRepository, RolRegistroRepository>();
builder.Services.AddTransient<IRolRegistroService, RolRegistroService>();

// RolPermiso
builder.Services.AddTransient<IRolPermisoRepository, RolPermisoRepository>();
builder.Services.AddTransient<IRolPermisoService, RolPermisoService>();

// LogSistema
builder.Services.AddTransient<ILogSistemaRepository, LogSistemaRepository>();
builder.Services.AddTransient<ILogSistemaService, LogSistemaService>();

// Personal
builder.Services.AddTransient<IPersonalRepository, PersonalRepository>();
builder.Services.AddTransient<IPersonalService, PersonalService>();

// Usuario
builder.Services.AddTransient<IUsuarioRepository, UsuarioRepository>();
builder.Services.AddTransient<IUsuarioService, UsuarioService>();

// Roles Sistema y Permisos
builder.Services.AddTransient<IRolesSistemaRepository, RolesSistemaRepository>();
builder.Services.AddTransient<IPermisoRepository, PermisoRepository>();
builder.Services.AddTransient<IRolesSistemaService, RolesSistemaService>();
builder.Services.AddTransient<IPermisoService, PermisoService>();

// Reporte y ReporteDetalle
builder.Services.AddTransient<IReporteRepository, ReporteRepository>();
builder.Services.AddTransient<IReporteService, ReporteService>();
builder.Services.AddTransient<IReporteDetalleRepository, ReporteDetalleRepository>();
builder.Services.AddTransient<IReporteDetalleService, ReporteDetalleService>();

// Subida volumen
builder.Services.AddTransient<ISubidaVolumenServices, SubidaVolumenServices>();

// =====================================================
// MACHINE LEARNING - Predicción SLA (Del Sprint 3)
// =====================================================
builder.Services.AddTransient<ISlaMLRepository, SlaMLRepository>();

// HttpClient para microservicio ML (entrenamiento y predicción)
builder.Services.AddHttpClient<ISlaMLService, SlaMLService>(client =>
{
    var mlBaseUrl = builder.Configuration["MLService:BaseUrl"] ?? "http://localhost:8500";
    var timeoutMinutes = int.TryParse(builder.Configuration["MLService:TimeoutMinutes"], out var t) ? t : 5;
    client.BaseAddress = new Uri(mlBaseUrl);
    client.Timeout = TimeSpan.FromMinutes(timeoutMinutes);
});

// =====================================================
// BACKGROUND WORKERS (Unificados)
// =====================================================

// 1. Automatización de correos (Resumen diario y notificaciones)
builder.Services.AddHostedService<EmailAutomationWorker>(); 
// Nota: DailySummaryWorker parece redundante si EmailAutomationWorker ya hace el resumen. 
// Si son distintos, mantén ambos. Si EmailAutomationWorker reemplaza a DailySummaryWorker, elimina DailySummaryWorker.
builder.Services.AddHostedService<DailySummaryWorker>(); 

// 2. Sincronización automática de alertas (Fix AlertaV5 - CRÍTICO)
builder.Services.AddHostedService<AlertasSyncWorker>();

// 3. Recálculo diario de SLA a medianoche (Sprint 3)
builder.Services.AddHostedService<SlaDailyWorker>();


// =====================================================
// SESION EN REDIS (ticket + sesion por jti) - RFC seguridad de sesion
// =====================================================
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
{
    var redisSettings = _configuration.GetSection("Redis").Get<RedisSettings>() ?? new RedisSettings();
    var endpoint = string.IsNullOrWhiteSpace(redisSettings.ConnectionString)
        ? "localhost:6379"
        : redisSettings.ConnectionString;

    var options = ConfigurationOptions.Parse(endpoint);
    options.Ssl = redisSettings.Ssl; // true en AWS (ElastiCache con transit_encryption_enabled)
    options.AbortOnConnectFail = false;

    return ConnectionMultiplexer.Connect(options);
});
builder.Services.AddTransient<ISessionService, RedisSessionService>();

// Shared Infrastructure (JWT, etc.)
builder.Services.AddSharedInfrastructure(_configuration);
// logService
builder.Services.AddTransient<ILogService, LogService>();

// ⚠️ CONFIGURACIÓN CORS (DEBE ESTAR ANTES DE AddControllers)
// Origenes permitidos por configuración (Cors:AllowedOrigins / env var Cors__AllowedOrigins__0),
// en vez de localhost fijo: en despliegue es el dominio de CloudFront.
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? new[] { "http://localhost:9000" };

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowQuasarApp",
        policy =>
        {
            policy.WithOrigins(corsOrigins)
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        });
});

// Detrás de Nginx/NLB: confiar en X-Forwarded-* para que el esquema/IP del cliente sean correctos
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddControllers();
builder.Services.AddOpenApi();

// Configurar HttpClient para el servicio de predicción (Proxy legacy si se usa)
builder.Services.AddHttpClient<PrediccionProxyService>(client =>
{
    client.BaseAddress = new Uri("http://localhost:8000");
    client.Timeout = TimeSpan.FromSeconds(30);
});

var app = builder.Build();

// =====================================================
// 3) Migración automática y Seeder inicial
// =====================================================
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    try
    {
        var context = services.GetRequiredService<Proyecto1SlaDbContext>();
        if (context.Database.IsRelational())
        {
            await context.Database.MigrateAsync();
        }
        else
        {
            // Proveedor en memoria (pruebas de integración): no hay migraciones que aplicar
            await context.Database.EnsureCreatedAsync();
        }

        var seeder = services.GetRequiredService<DataSeeder>();
        await seeder.SeedAsync();
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "Error al aplicar migraciones o ejecutar el seeder");
        throw;
    }
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Sin redirección a HTTPS: el contenedor solo recibe HTTP de Nginx/NLB (TLS termina antes, en CloudFront/API Gateway)
app.UseForwardedHeaders();

app.UseCors("AllowQuasarApp");

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", version = app.Configuration["APP_VERSION"] ?? "dev" }));

app.MapControllers();

await app.RunAsync();

// Necesario para que las pruebas de integración usen WebApplicationFactory<Program>
public partial class Program { }
