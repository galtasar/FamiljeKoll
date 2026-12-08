using System.Text.Json.Serialization;
using FamiljeKoll.Api;
using FamiljeKoll.Repository;
using FamiljeKoll.Repository.Repositories;
using FamiljeKoll.Service.Implementations;
using FamiljeKoll.Service.Interfaces;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // Azure App Service terminates TLS in front of the app.
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.AddFamilyAuth();

// SQLite file. Azure: Data Source=/home/data/familjekoll.db (persistent storage). Locally the AppHost sets it;
// running the Api project alone falls back to a file in local app data. Read when the DbContext is created.
builder.Services.AddDbContext<FamiljeKollDbContext>((sp, options) =>
{
    var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        if (!builder.Environment.IsDevelopment())
            throw new InvalidOperationException("ConnectionStrings:DefaultConnection saknas (t.ex. Data Source=/home/data/familjekoll.db).");
        connectionString = "Data Source=" + Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FamiljeKoll", "familjekoll.db");
    }
    options.UseSqlite(connectionString);
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IMemberRepository, MemberRepository>();
builder.Services.AddScoped<ICategoryRepository, CategoryRepository>();
builder.Services.AddScoped<IActivityRepository, ActivityRepository>();
builder.Services.AddScoped<IDatabaseRepository, DatabaseRepository>();
builder.Services.AddScoped<IDatabaseService>(sp => new DatabaseService(
    sp.GetRequiredService<IDatabaseRepository>(), sp.GetRequiredService<TimeProvider>(), builder.Configuration["Database:BackupDirectory"]));
builder.Services.AddScoped<IMemberService, MemberService>();
builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<IActivityService, ActivityService>();
builder.Services.AddHostedService<SeriesExtensionWorker>();
builder.Services.AddHostedService<DatabaseBackupWorker>();

builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();

// Migrations run at startup in every environment; the database file is copied first (see DatabaseService).
using (var scope = app.Services.CreateScope())
{
    var applied = await scope.ServiceProvider.GetRequiredService<IDatabaseService>().MigrateAsync();
    if (applied.Count > 0) app.Logger.LogInformation("Applied migrations: {Migrations}", string.Join(", ", applied));
    if (app.Environment.IsDevelopment())
        await DevDataSeeder.SeedAsync(scope.ServiceProvider.GetRequiredService<FamiljeKollDbContext>());
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapAuthEndpoints();
app.MapControllers();
app.Map("/api/{**rest}", () => Results.NotFound()).AllowAnonymous();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program { }
