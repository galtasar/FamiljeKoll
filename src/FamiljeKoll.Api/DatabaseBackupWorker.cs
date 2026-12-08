using FamiljeKoll.Service.Interfaces;

namespace FamiljeKoll.Api;

// Daily SQLite backup. Checks hourly while the app is awake; the backup is made when the latest is about a day old.
public class DatabaseBackupWorker(IServiceScopeFactory scopes, ILogger<DatabaseBackupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                if (await scope.ServiceProvider.GetRequiredService<IDatabaseService>().BackupIfDueAsync() is { } file)
                    logger.LogInformation("Database backup written to {File}", file);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Database backup failed; retrying in an hour.");
            }
            await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
        }
    }
}
