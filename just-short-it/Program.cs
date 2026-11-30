using JustShortIt.Model;
using JustShortIt.Model.Dto;
using JustShortIt.Service;
using JustShortIt.Service.HealthChecks;
using Coravel;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Serilog;
using Serilog.Events;
using System.Security.Cryptography;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Configuration.AddEnvironmentVariables("JSI_");
    builder.Host.UseSerilog();
    builder.Services.AddRazorPages();

    // CORS — no cross-origin access is needed for this app.
    // In development allow localhost; in production deny all cross-origin requests.
    builder.Services.AddCors(options =>
    {
        options.AddDefaultPolicy(policy =>
        {
            if (builder.Environment.IsDevelopment())
            {
                policy.WithOrigins("http://localhost:5128", "https://localhost:7128")
                    .AllowCredentials()
                    .AllowAnyMethod()
                    .AllowAnyHeader();
            }
            // Production: no allowed origins → CORS headers are never emitted → browsers block cross-origin requests
        });
    });

    // Get Configurations
    var sqlite = builder.Configuration.GetSection("Sqlite").Get<SqliteOptions>() ?? new SqliteOptions();
    var securePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;

    var databasePath = string.IsNullOrWhiteSpace(sqlite.Path) ? "data/justshortit.db" : sqlite.Path;
    if (!Path.IsPathRooted(databasePath))
    {
        databasePath = Path.GetFullPath(databasePath, AppContext.BaseDirectory);
    }

    Uri? baseUrl = null;
    ConfiguredAccount? account;

    if (builder.Environment.IsDevelopment())
    {
        const string devPasswordSalt = "dev-fixed-salt-2026";
        const string devPasswordHash = "$2a$11$5fzMpRasFPOj0dLaBoI7OO2IbtqfYh507tDSlaiJnJHDbs8zo0SrW";
        account = new ConfiguredAccount("test", devPasswordHash, devPasswordSalt);
        Log.Warning("YOU ARE RUNNING A DEVELOPMENT BUILD WITH TEST CREDENTIALS, DO NOT RUN THIS IN PRODUCTION.");
    }
    else
    {
        if (!HttpUrl.TryParse(builder.Configuration["BaseUrl"], out baseUrl) ||
            baseUrl.Scheme != Uri.UriSchemeHttps ||
            baseUrl.AbsolutePath != "/" ||
            baseUrl.UserInfo.Length > 0 || baseUrl.Query.Length > 0 || baseUrl.Fragment.Length > 0)
        {
            Log.Fatal("Configure JSI_BaseUrl as an absolute HTTPS URL at the host root, without credentials, a query, or a fragment.");
            throw new ApplicationException("Invalid public base URL.");
        }

        account = builder.Configuration.GetSection("Account").Get<ConfiguredAccount>();
    }

    if (account is null ||
        string.IsNullOrEmpty(account.Username) ||
        string.IsNullOrEmpty(account.PasswordHash) ||
        string.IsNullOrEmpty(account.PasswordSalt))
    {
        Log.Fatal("Configure JSI_Account__Username, JSI_Account__PasswordHash and JSI_Account__PasswordSalt.");
        throw new ApplicationException(
            "Credentials not set, please provide JSI_Account__Username, JSI_Account__PasswordHash and JSI_Account__PasswordSalt.");
    }

    try
    {
        BCrypt.Net.BCrypt.InterrogateHash(account.PasswordHash);
    }
    catch (Exception)
    {
        Log.Fatal("JSI_Account__PasswordHash must contain a valid BCrypt hash. Generate one with Tools/CreateHash.");
        throw new ApplicationException(
            "JSI_Account__PasswordHash is not a valid BCrypt hash. Generate one using the Tools/CreateHash utility.");
    }

    // Set up SQLite persistence
    Directory.CreateDirectory(Path.GetDirectoryName(databasePath) ?? AppContext.BaseDirectory);
    builder.Services.AddDbContext<JustShortItDbContext>(options => options.UseSqlite($"Data Source={databasePath}"));
    builder.Services.AddSingleton<IReservedIdProvider, ReservedIdProvider>();
    builder.Services.AddSingleton(new ShortLinkBuilder(baseUrl));
    builder.Services.AddScoped<SqliteUrlStore>();
    builder.Services.AddScoped<SqliteMaintenanceRepository>();
    builder.Services.AddSingleton<RedirectClickQueue>();
    builder.Services.AddHostedService<RedirectClickWriter>();
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<LoginRateLimiter>();
    builder.Services.AddScheduler();
    builder.Services.AddTransient<ExpiredRedirectCleanupInvocable>();
    builder.Services.AddTransient<SqliteMaintenanceInvocable>();
    builder.Services.AddTransient<ClickRetentionInvocable>();

    // Add Authentication
    var sessionVersion = builder.Configuration["Account:SessionVersion"] ?? string.Empty;
    builder.Services.AddSingleton(_ => new AuthenticationService(account, sessionVersion));
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
    {
        AuthenticationService.ConfigureCookie(options);
        options.Cookie.SecurePolicy = securePolicy;
    });

    builder.Services.AddHealthChecks()
        .AddCheck<SqliteHealthCheck>("sqlite");

    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor |
                                   ForwardedHeaders.XForwardedProto |
                                   ForwardedHeaders.XForwardedHost;
        options.ForwardLimit = 1;

        // Trust one reverse-proxy hop (NGINX) in containerized setups where proxy
        // source addresses are not static/known ahead of time.
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });

    var app = builder.Build();
    app.MapPrivateHealthProbes();

    Log.Information("Application startup complete. Environment: {EnvironmentName}", app.Environment.EnvironmentName);

    app.Lifetime.ApplicationStarted.Register(() =>
    {
        var addresses = app.Urls.Any() ? string.Join(", ", app.Urls) : "(none)";
        Log.Information("HTTP server is listening on: {Addresses}", addresses);
    });

    using (var scope = app.Services.CreateScope())
    {
        var dbContext = scope.ServiceProvider.GetRequiredService<JustShortItDbContext>();
        await DatabaseInitializer.InitializeAsync(dbContext);
    }

    app.Services.UseScheduler(scheduler =>
    {
        scheduler.Schedule<ExpiredRedirectCleanupInvocable>().Hourly();
        scheduler.Schedule<SqliteMaintenanceInvocable>().Weekly();
        scheduler.Schedule<ClickRetentionInvocable>()
            .DailyAt(0, 15)
            .RunOnceAtStart()
            .PreventOverlapping(nameof(ClickRetentionInvocable));
        Log.Information("Scheduled hourly redirect cleanup, daily click retention and weekly SQLite vacuum.");
    });

    // Configure Cookies (used in Authentication)
    app.UseCookiePolicy(new CookiePolicyOptions
    {
        MinimumSameSitePolicy = SameSiteMode.Strict,
        Secure = securePolicy
    });

    // Security headers
    app.Use(async (context, next) =>
    {
        var headers = context.Response.Headers;
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        context.Items["CspNonce"] = nonce;

        // Prevent clickjacking (legacy; CSP frame-ancestors covers modern browsers)
        headers.XFrameOptions = "DENY";
        // Prevent MIME-type sniffing
        headers.XContentTypeOptions = "nosniff";
        // Restrict referrer information
        headers["Referrer-Policy"] = "no-referrer";
        // Disable features the app never uses
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
        // Cross-origin isolation
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";

        // Content Security Policy
        // Scripts are served from 'self'; page-level inline scripts must present the per-request nonce.
        var csp = string.Join("; ",
            "default-src 'self'",
            $"script-src 'self' 'nonce-{nonce}'",
            "form-action 'self'",
            "frame-ancestors 'none'",
            "object-src 'none'",
            "base-uri 'self'");

        if (!app.Environment.IsDevelopment())
        {
            // Require HTTPS for all sub-resources in production
            csp += "; upgrade-insecure-requests";
            // HSTS — nginx terminates TLS, but this header is forwarded to the browser
            headers.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
        }

        headers.ContentSecurityPolicy = csp;

        await next();
    });

    app.UseCors();

    // Configure the HTTP request pipeline.
    if (!app.Environment.IsDevelopment())
    {
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            ExceptionHandlingPath = "/Error",
            SuppressDiagnosticsCallback = context =>
            {
                Log.Error("Request {RequestId} failed ({ExceptionType}).",
                    context.HttpContext.TraceIdentifier, context.Exception.GetType().Name);
                return true;
            }
        });
    }

    app.UseForwardedHeaders();
    app.UseStaticFiles();
    app.UseRouting();
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapRazorPages();

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal("Application terminated during startup or execution ({ExceptionType}).", ex.GetType().Name);
    Environment.ExitCode = 1;
}
finally
{
    Log.CloseAndFlush();
}

