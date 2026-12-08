using Erms.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Erms.Services.MasterData;

/// <summary>Settings section "Psgc": the folder holding the philippine-address-selector JSON files.</summary>
public sealed class PsgcJsonOptions
{
    public const string Section = "Psgc";

    /// <summary>Folder with region.json, province.json, city.json and barangay.json: relative to the project folder, or a full path.</summary>
    public string JsonFolder { get; set; } = "Data/ph-json";

    /// <summary>Load the JSON files by itself when the PSGC tables are still empty (first start).</summary>
    public bool AutoImport { get; set; } = true;

    public string ResolveFolder(string contentRoot) => Path.GetFullPath(Path.Combine(contentRoot, JsonFolder));
}

public static class PsgcJsonFiles
{
    public static readonly string[] Names = ["region.json", "province.json", "city.json", "barangay.json"];

    public static IReadOnlyList<string> Missing(string folder) =>
        Names.Where(name => !File.Exists(Path.Combine(folder, name))).ToList();
}

/// <summary>
/// First start: fills the empty RefRegions / RefProvinces / RefCities / RefBarangays tables from the JSON folder.
/// Runs in the background so the site is usable at once; does nothing once the tables have data.
/// </summary>
public sealed class PsgcJsonSeeder(
    IServiceScopeFactory scopes,
    IOptions<PsgcJsonOptions> options,
    IWebHostEnvironment env,
    ILogger<PsgcJsonSeeder> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        var settings = options.Value;
        var folder = settings.ResolveFolder(env.ContentRootPath);
        if (!settings.AutoImport || PsgcJsonFiles.Missing(folder).Count > 0)
        {
            return;
        }

        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ErmsDbContext>();
            if (await db.RefRegions.AnyAsync(stoppingToken))
            {
                return;
            }

            logger.LogInformation("PSGC tables are empty: loading places from {Folder} (first run only, about a minute)", folder);
            var result = await scope.ServiceProvider.GetRequiredService<IReferenceDataService>().ImportPsgcJsonAsync(folder, stoppingToken);
            if (!result.Succeeded)
            {
                logger.LogWarning("PSGC JSON import failed: {Error}", result.Errors[0].Message);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "PSGC JSON import skipped. Run Update-Database first, then restart or use Places & Schools > Load JSON folder.");
        }
    }
}