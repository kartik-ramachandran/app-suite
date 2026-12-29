using Microsoft.EntityFrameworkCore;
using People.Api.Data;
using People.Api.Middleware;

namespace People.Api.Services;

/// <summary>
/// Keeps People's AtriumUpcoming rows current without any edit: on start and
/// then hourly, so a birthday that has passed moves to next year and a new
/// meeting in Meeting Manager moves a catch-up date.
/// </summary>
public sealed class UpcomingRefresher : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<UpcomingRefresher> _logger;

    public UpcomingRefresher(IServiceScopeFactory scopes, ILogger<UpcomingRefresher> logger) { _scopes = scopes; _logger = logger; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { _logger.LogWarning(ex, "People: upcoming refresh failed"); }
            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var owner = await db.Users.AsNoTracking().Where(u => u.Email == LocalMode.OwnerEmail).Select(u => u.Id).FirstOrDefaultAsync(ct);
        if (owner != null) await scope.ServiceProvider.GetRequiredService<PeopleService>().SyncUpcomingAsync(owner, ct);
    }
}
