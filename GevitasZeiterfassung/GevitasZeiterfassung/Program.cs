using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Pages;
using GevitasZeiterfassung.Services;
using GevitasZeiterfassung.Services.Email;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    // Persönliche Zugangsdaten für den eigenen Rechner. Die Datei steht in .gitignore; Umgebungsvariablen und Argumente gehen vor.
    builder.Configuration
        .AddJsonFile("appsettings.Local.json", optional: true)
        .AddEnvironmentVariables()
        .AddCommandLine(args);
}

builder.Services.Configure<ZeiterfassungOptions>(builder.Configuration.GetSection(ZeiterfassungOptions.Section));
builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection(EmailOptions.Section));

builder.Services.AddDatabase(builder.Configuration);
builder.Services.AddMemoryCache();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Uhr>();
builder.Services.AddSingleton<LoginSperre>();
builder.Services.AddSingleton<FeiertagsService>();
builder.Services.AddSingleton<Arbeitstagkalender>();
builder.Services.AddSingleton<Tagesberechnung>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<MitarbeiterService>();
builder.Services.AddScoped<BuchungsService>();
builder.Services.AddScoped<KontenService>();
builder.Services.AddScoped<KontobuchungService>();
builder.Services.AddScoped<KalenderService>();
builder.Services.AddScoped<UrlaubService>();
builder.Services.AddScoped<AntragsService>();
builder.Services.AddScoped<RegelverletzungService>();
builder.Services.AddScoped<BerichtService>();
builder.Services.AddScoped<BenachrichtigungsService>();

switch (builder.Configuration.GetValue<EmailVersand>("Email:Versand"))
{
    case EmailVersand.Smtp:
        builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
        break;
    case EmailVersand.Azure:
        builder.Services.AddSingleton<IEmailSender, AzureEmailSender>();
        break;
    default:
        builder.Services.AddSingleton<IEmailSender, KeinEmailSender>();
        break;
}

builder.Services.AddSingleton<EmailQueue>();
builder.Services.AddHostedService(services => services.GetRequiredService<EmailQueue>());
builder.Services.AddHostedService<ErinnerungService>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.LoginPath = "/Login";
    options.ExpireTimeSpan = TimeSpan.FromHours(12);
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
    options.Events.OnValidatePrincipal = async context =>
    {
        // CSS, Bilder usw. brauchen keine Datenbankabfrage.
        if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IAuthorizeData>() is null)
        {
            return;
        }

        var users = context.HttpContext.RequestServices.GetRequiredService<UserService>();
        if (!await users.IsStillValidAsync(context.Principal!))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync();
        }
    };
});
// Höhere Rollen schließen die niedrigeren ein, deshalb genügt je Bereich die kleinste nötige Rolle.
var authorization = builder.Services.AddAuthorizationBuilder();
foreach (var rolle in Enum.GetValues<Rolle>())
{
    authorization.AddPolicy(rolle.ToString(), policy => policy.RequireAssertion(context => context.User.Mindestens(rolle)));
}

builder.Services.AddRazorPages(options =>
{
    options.Conventions.ConfigureFilter(new StartpasswortFilter());
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AuthorizeFolder("/Team", nameof(Rolle.Fuehrungskraft));
    options.Conventions.AuthorizeFolder("/Personal", nameof(Rolle.Personal));
    options.Conventions.AuthorizeFolder("/Admin", nameof(Rolle.Administrator));
    options.Conventions.AllowAnonymousToPage("/Login");
    options.Conventions.AllowAnonymousToPage("/Error");
});

var app = builder.Build();

await app.InitializeDatabaseAsync();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
    app.Use((context, next) =>
    {
        context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'; form-action 'self'";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow"; // interne Anwendung, gehört in keine Suchmaschine
        return next();
    });
}

app.UseNotbetrieb();

// Schriften tragen ihre Version im Dateinamen und müssen deshalb nie neu geprüft werden.
app.Use((context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/fonts"))
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Task.CompletedTask;
        });
    }

    return next();
});

app.UseStatusCodePagesWithReExecute("/Error", "?code={0}");
app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();

// Für die Integritätsprüfung von Azure App Service.
app.MapGet("/health", async (ApplicationDbContext db) =>
{
    await db.Database.ExecuteSqlRawAsync("SELECT 1"); // schlägt das fehl, schaltet UseNotbetrieb um
    return "OK";
});

app.Run();

public partial class Program;
