using Erms.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Erms.Services.Salary;

/// <summary>
/// The nightly step increment scan.
///
/// Eligibility itself is never stored: it is a query over the step history and the interval setting,
/// so the pending list is always right the moment HR opens it, even if this never runs. What the scan
/// adds is noticing - it stamps the time and the count on the settings row so the page can say
/// "checked an hour ago, 4 due" rather than leaving a quiet list indistinguishable from a broken one.
///
/// It grants nothing. CSC-DBM JC No. 1 s. 2012 requires satisfactory service to be verified first,
/// which is a judgement only HR can make, so the scan reports and a person decides.
/// </summary>
public sealed class StepIncrementScanner(
    IServiceScopeFactory scopes, IAppClock clock, ILogger<StepIncrementScanner> log) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    /// <summary>Local time of day to scan: after hours, before HR arrives.</summary>
    private static readonly TimeOnly RunAt = new(1, 30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(UntilNextRun(), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                await ScanAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // A failed scan must not take the host down; the list still works without it.
                log.LogError(ex, "Step increment scan failed.");
            }
        }
    }

    /// <summary>Also called by the Run now button, so HR never has to wait for the small hours.</summary>
    public async Task<int> ScanAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var salary = scope.ServiceProvider.GetRequiredService<ISalaryService>();

        var due = await salary.ListEligibleAsync(clock.Today, ct);

        // GetSettingAsync creates the row if it is missing, so this cannot write to nothing.
        await salary.GetSettingAsync(ct);
        var db = scope.ServiceProvider.GetRequiredService<Data.ErmsDbContext>();
        var row = await db.SalarySettings.FirstOrDefaultAsync(ct);
        if (row is not null)
        {
            row.LastScanAt = clock.UtcNow;
            row.LastScanEligible = due.Count;
            await db.SaveChangesAsync(ct);
        }

        log.LogInformation("Step increment scan: {Count} employee(s) due on {Date:yyyy-MM-dd}.", due.Count, clock.Today);
        return due.Count;
    }

    private TimeSpan UntilNextRun()
    {
        var now = clock.LocalNow;
        var next = now.Date.Add(RunAt.ToTimeSpan());
        if (next <= now)
        {
            next = next.AddDays(1);
        }

        var wait = next - now;
        return wait > Interval ? Interval : wait;
    }
}