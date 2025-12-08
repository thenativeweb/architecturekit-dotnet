namespace Pulse.Examples.RestMediatrPostgres.Infrastructure;

public class DbInitializationService(
    IServiceProvider serviceProvider,
    ILogger<DbInitializationService> logger
) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Starting test containers");

        using var scope = serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PostgreSqlDbContext>();

        await db.Database.EnsureCreatedAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken _) => Task.CompletedTask;
}
