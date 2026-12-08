using System.Text.Json;
using System.Text.RegularExpressions;
using Erms.Data;
using Erms.Models.Entities;
using Erms.Services.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Erms.Services.MasterData;

public sealed record LookupItem(int Id, string Code, string Name);

public sealed record ProvinceLookup(IReadOnlyList<LookupItem> Items, bool HasIndependentCities);

public sealed record SchoolLookupItem(int Id, string Name, string? Municipality, string? Division);

public sealed record ReferenceDataCounts(int Regions, int Provinces, int Cities, int Barangays, int Schools, int Countries);

public sealed record ImportSummary(int Added, int Updated, int Skipped)
{
    public override string ToString() => $"{Added:N0} added, {Updated:N0} updated, {Skipped:N0} skipped";
}

public interface IReferenceDataService
{
    Task<IReadOnlyList<LookupItem>> GetRegionsAsync(CancellationToken ct = default);
    Task<ProvinceLookup> GetProvincesAsync(int regionId, CancellationToken ct = default);

    /// <summary>Cities/municipalities of a province, or (provinceId null) the region's cities that have no province: NCR, HUCs, ICCs.</summary>
    Task<IReadOnlyList<LookupItem>> GetCitiesAsync(int regionId, int? provinceId, CancellationToken ct = default);

    Task<IReadOnlyList<LookupItem>> GetBarangaysAsync(int cityId, CancellationToken ct = default);
    Task<IReadOnlyList<SchoolLookupItem>> SearchSchoolsAsync(string? term, int limit, CancellationToken ct = default);
    Task<ReferenceDataCounts> GetCountsAsync(CancellationToken ct = default);

    /// <summary>
    /// Imports a PSA PSGC CSV (10-digit codes) with columns for code, name and geographic level
    /// (Reg, Prov, City, Mun, SubMun, Bgy). Hierarchy is derived from the code: RR PPP MM BBB.
    /// </summary>
    Task<ServiceResult<ImportSummary>> ImportPsgcAsync(Stream csv, CancellationToken ct = default);

    /// <summary>
    /// Imports region.json, province.json, city.json and barangay.json from a folder
    /// (the ph-json folder of github.com/wilfredpine/philippine-address-selector, 9-digit PSGC codes).
    /// </summary>
    Task<ServiceResult<ImportSummary>> ImportPsgcJsonAsync(string folder, CancellationToken ct = default);

    /// <summary>Imports DepEd schools: School ID, School Name, Region, Division, Municipality, Sector.</summary>
    Task<ServiceResult<ImportSummary>> ImportSchoolsAsync(Stream csv, CancellationToken ct = default);
}

public sealed class ReferenceDataService(
    ErmsDbContext db,
    IMemoryCache cache,
    ITableVersionStore versions,
    ILogger<ReferenceDataService> logger) : IReferenceDataService
{
    private const int BatchSize = 2000;
    private static readonly TimeSpan LookupTtl = TimeSpan.FromHours(6);

    // ------------------------------------------------------------------ lookups (cached, versioned)

    public Task<IReadOnlyList<LookupItem>> GetRegionsAsync(CancellationToken ct = default) =>
        CachedAsync("regions", [nameof(ErmsDbContext.RefRegions)], async () =>
            (IReadOnlyList<LookupItem>)await db.RefRegions.AsNoTracking()
                .OrderBy(r => r.Code)
                .Select(r => new LookupItem(r.Id, r.Code, r.Name))
                .ToListAsync(ct));

    public Task<ProvinceLookup> GetProvincesAsync(int regionId, CancellationToken ct = default) =>
        CachedAsync($"provinces:{regionId}", [nameof(ErmsDbContext.RefProvinces), nameof(ErmsDbContext.RefCities)], async () =>
        {
            var items = await db.RefProvinces.AsNoTracking()
                .Where(p => p.RegionId == regionId)
                .OrderBy(p => p.Name)
                .Select(p => new LookupItem(p.Id, p.Code, p.Name))
                .ToListAsync(ct);
            var independent = await db.RefCities.AnyAsync(c => c.RegionId == regionId && c.ProvinceId == null, ct);
            return new ProvinceLookup(items, independent);
        });

    public Task<IReadOnlyList<LookupItem>> GetCitiesAsync(int regionId, int? provinceId, CancellationToken ct = default) =>
        CachedAsync($"cities:{regionId}:{provinceId}", [nameof(ErmsDbContext.RefCities)], async () =>
        {
            var q = db.RefCities.AsNoTracking();
            q = provinceId is { } pid
                ? q.Where(c => c.ProvinceId == pid)
                : q.Where(c => c.RegionId == regionId && c.ProvinceId == null);
            return (IReadOnlyList<LookupItem>)await q.OrderBy(c => c.Name)
                .Select(c => new LookupItem(c.Id, c.Code, c.Name))
                .ToListAsync(ct);
        });

    public Task<IReadOnlyList<LookupItem>> GetBarangaysAsync(int cityId, CancellationToken ct = default) =>
        CachedAsync($"barangays:{cityId}", [nameof(ErmsDbContext.RefBarangays)], async () =>
            (IReadOnlyList<LookupItem>)await db.RefBarangays.AsNoTracking()
                .Where(b => b.CityId == cityId)
                .OrderBy(b => b.Name)
                .Select(b => new LookupItem(b.Id, b.Code, b.Name))
                .ToListAsync(ct));

    public async Task<IReadOnlyList<SchoolLookupItem>> SearchSchoolsAsync(string? term, int limit, CancellationToken ct = default)
    {
        var clean = NameText.Clean(term);
        if (clean is null || clean.Length < 2)
        {
            return [];
        }

        limit = Math.Clamp(limit, 1, 25);
        var q = db.Schools.AsNoTracking();

        if (clean.All(char.IsDigit))
        {
            // DepEd School IDs are 6 digits: match by numeric range so the primary key index is used.
            var digits = clean.Length > 6 ? clean[..6] : clean;
            var scale = (int)Math.Pow(10, 6 - digits.Length);
            var low = int.Parse(digits) * scale;
            var high = low + scale - 1;
            q = q.Where(s => s.Id >= low && s.Id <= high);
        }
        else
        {
            q = q.Where(s => s.SchoolName.Contains(clean));
        }

        return await q.OrderBy(s => s.SchoolName)
            .Take(limit)
            .Select(s => new SchoolLookupItem(s.Id, s.SchoolName, s.Municipality, s.Division))
            .ToListAsync(ct);
    }

    public async Task<ReferenceDataCounts> GetCountsAsync(CancellationToken ct = default) => new(
        await db.RefRegions.CountAsync(ct),
        await db.RefProvinces.CountAsync(ct),
        await db.RefCities.CountAsync(ct),
        await db.RefBarangays.CountAsync(ct),
        await db.Schools.CountAsync(ct),
        await db.Countries.CountAsync(ct));

    // ------------------------------------------------------------------ PSGC import

    public async Task<ServiceResult<ImportSummary>> ImportPsgcAsync(Stream csv, CancellationToken ct = default)
    {
        var table = await CsvReader.ReadAsync(csv, ct);
        var codeCol = table.FindColumn("10-digit PSGC", "PSGC", "PSGC Code", "Code");
        var nameCol = table.FindColumn("Name", "Location Name");
        var levelCol = table.FindColumn("Geographic Level", "Level", "Geo Level");

        if (codeCol < 0 || nameCol < 0 || levelCol < 0)
        {
            return ServiceResult<ImportSummary>.Fail(
                "The CSV needs a header row with PSGC code, Name and Geographic Level columns.");
        }

        var rows = new List<PsgcRow>(table.Rows.Count);
        var skipped = 0;
        foreach (var raw in table.Rows)
        {
            var code = NormalizePsgcCode(CsvTable.Get(raw, codeCol));
            var name = NameText.Clean(CsvTable.Get(raw, nameCol));
            var level = CsvTable.Get(raw, levelCol);
            if (code is null || name is null || level.Length == 0)
            {
                skipped++;
                continue;
            }

            rows.Add(new PsgcRow(code, name.Length > 150 ? name[..150] : name, level));
        }

        if (rows.Count == 0)
        {
            return ServiceResult<ImportSummary>.Fail("No PSGC rows were found in the file.");
        }

        return await SavePsgcAsync(rows, skipped, "PSGC import", ct);
    }

    public async Task<ServiceResult<ImportSummary>> ImportPsgcJsonAsync(string folder, CancellationToken ct = default)
    {
        var missing = PsgcJsonFiles.Missing(folder);
        if (missing.Count > 0)
        {
            return ServiceResult<ImportSummary>.Fail(
                $"{string.Join(", ", missing)} not found in {folder}. Copy the ph-json folder of philippine-address-selector there.");
        }

        List<PsgcRow> rows;
        int skipped;
        try
        {
            (rows, skipped) = await ReadPsgcJsonAsync(folder, ct);
        }
        catch (JsonException ex)
        {
            return ServiceResult<ImportSummary>.Fail($"A JSON file could not be read: {ex.Message}");
        }

        if (rows.Count == 0)
        {
            return ServiceResult<ImportSummary>.Fail("No places were found in the JSON files.");
        }

        return await SavePsgcAsync(rows, skipped, "PSGC JSON import", ct);
    }

    /// <summary>Upserts regions, provinces, cities/municipalities and barangays by 10-digit code. Nothing is deleted.</summary>
    private async Task<ServiceResult<ImportSummary>> SavePsgcAsync(List<PsgcRow> rows, int skipped, string title, CancellationToken ct)
    {
        var added = 0;
        var updated = 0;
        var tracking = db.ChangeTracker.AutoDetectChangesEnabled;
        db.ChangeTracker.AutoDetectChangesEnabled = false;

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // Regions
            var regions = await db.RefRegions.ToDictionaryAsync(r => r.Code, ct);
            foreach (var row in rows.Where(r => r.Is("Reg")))
            {
                if (regions.TryGetValue(row.Code, out var existing))
                {
                    if (existing.Name != row.Name) { existing.Name = row.Name; db.Entry(existing).State = EntityState.Modified; updated++; }
                }
                else
                {
                    var region = new RefRegion { Code = row.Code, Name = row.Name };
                    db.RefRegions.Add(region);
                    regions[row.Code] = region;
                    added++;
                }
            }

            await db.SaveChangesAsync(ct);

            // Provinces (NCR districts are not provinces and are ignored)
            var provinces = await db.RefProvinces.ToDictionaryAsync(p => p.Code, ct);
            foreach (var row in rows.Where(r => r.Is("Prov")))
            {
                if (!regions.TryGetValue(row.RegionCode, out var region)) { skipped++; continue; }

                if (provinces.TryGetValue(row.Code, out var existing))
                {
                    if (existing.Name != row.Name || existing.RegionId != region.Id)
                    {
                        existing.Name = row.Name;
                        existing.RegionId = region.Id;
                        db.Entry(existing).State = EntityState.Modified;
                        updated++;
                    }
                }
                else
                {
                    var province = new RefProvince { Code = row.Code, Name = row.Name, RegionId = region.Id };
                    db.RefProvinces.Add(province);
                    provinces[row.Code] = province;
                    added++;
                }
            }

            await db.SaveChangesAsync(ct);

            // Cities and municipalities
            var cities = await db.RefCities.ToDictionaryAsync(c => c.Code, ct);
            // "SGU" = BARMM Special Geographic Area units, which hold barangays like municipalities.
            foreach (var row in rows.Where(r => r.Is("City") || r.Is("Mun") || r.Is("SGU")))
            {
                if (!regions.TryGetValue(row.RegionCode, out var region)) { skipped++; continue; }

                int? provinceId = provinces.TryGetValue(row.ProvinceCode, out var province) ? province.Id : null;
                var level = row.Is("City") ? "City" : "Mun";

                if (cities.TryGetValue(row.Code, out var existing))
                {
                    if (existing.Name != row.Name || existing.RegionId != region.Id || existing.ProvinceId != provinceId || existing.Level != level)
                    {
                        existing.Name = row.Name;
                        existing.RegionId = region.Id;
                        existing.ProvinceId = provinceId;
                        existing.Level = level;
                        db.Entry(existing).State = EntityState.Modified;
                        updated++;
                    }
                }
                else
                {
                    var city = new RefCity { Code = row.Code, Name = row.Name, Level = level, RegionId = region.Id, ProvinceId = provinceId };
                    db.RefCities.Add(city);
                    cities[row.Code] = city;
                    added++;
                }
            }

            await db.SaveChangesAsync(ct);
            var cityIds = cities.ToDictionary(c => c.Key, c => c.Value.Id);
            db.ChangeTracker.Clear();

            // Barangays, in batches (about 42,000 rows nationwide)
            var barangays = await db.RefBarangays.AsNoTracking()
                .Select(b => new { b.Id, b.Code, b.Name, b.CityId })
                .ToDictionaryAsync(b => b.Code, ct);
            var pendingInBatch = 0;

            foreach (var row in rows.Where(r => r.Is("Bgy")))
            {
                // Manila's barangays sit under sub-municipalities; fall back to the city-level code.
                if (!cityIds.TryGetValue(row.CityCode, out var cityId) && !cityIds.TryGetValue(row.ProvinceCode, out cityId))
                {
                    skipped++;
                    continue;
                }

                if (barangays.TryGetValue(row.Code, out var existing))
                {
                    if (existing.Name == row.Name && existing.CityId == cityId)
                    {
                        continue;
                    }

                    db.RefBarangays.Update(new RefBarangay { Id = existing.Id, Code = row.Code, Name = row.Name, CityId = cityId });
                    updated++;
                }
                else
                {
                    db.RefBarangays.Add(new RefBarangay { Code = row.Code, Name = row.Name, CityId = cityId });
                    added++;
                }

                if (++pendingInBatch >= BatchSize)
                {
                    await db.SaveChangesAsync(ct);
                    db.ChangeTracker.Clear();
                    pendingInBatch = 0;
                }
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        finally
        {
            db.ChangeTracker.AutoDetectChangesEnabled = tracking;
            db.ChangeTracker.Clear();
        }

        var summary = new ImportSummary(added, updated, skipped);
        logger.LogInformation("{Title} finished: {Summary}", title, summary);
        return ServiceResult<ImportSummary>.Ok(summary, $"{title} finished: {summary}.");
    }

    /// <summary>Pads codes whose leading zero was dropped by Excel (Regions I-IX start with 0).</summary>
    internal static string? NormalizePsgcCode(string value)
    {
        var digits = value.Trim();
        if (digits.Length == 0 || !digits.All(char.IsDigit) || digits.Length > 10)
        {
            return null;
        }

        return digits.PadLeft(10, '0');
    }

    private sealed record PsgcRow(string Code, string Name, string Level)
    {
        public string RegionCode => Code[..2] + "00000000";
        public string ProvinceCode => Code[..5] + "00000";
        public string CityCode => Code[..7] + "000";
        public bool Is(string level) => string.Equals(Level, level, StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------ PSGC from JSON (philippine-address-selector)

    // The JSON uses the old 9-digit PSGC: RR PP MM BBB. A 0 after the region gives the 10-digit RR PPP MM BBB
    // the tables use, so the rows go through the same upsert as the PSA CSV.
    // NCR has no provinces (its four districts are skipped); Manila's districts (Tondo, Sampaloc…) become one
    // "City of Manila" holding all its barangays; "provinces" that are really cities (City of Isabela,
    // Cotabato City) are skipped too, so those cities show under "Highly urbanized / independent cities".
    private const string NcrRegion = "13";
    private const string ManilaCode = "1339";

    private static async Task<(List<PsgcRow> Rows, int Skipped)> ReadPsgcJsonAsync(string folder, CancellationToken ct)
    {
        var regions = await ReadJsonAsync(folder, "region.json", "region_code", "region_name", ct);
        var provinces = await ReadJsonAsync(folder, "province.json", "province_code", "province_name", ct);
        var cities = await ReadJsonAsync(folder, "city.json", "city_code", "city_name", ct);
        var barangays = await ReadJsonAsync(folder, "barangay.json", "brgy_code", "brgy_name", ct);

        var rows = new List<PsgcRow>(regions.Count + provinces.Count + cities.Count + barangays.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var skipped = 0;

        void Add(string? code9, int digits, string? name, string level)
        {
            var code = To10DigitCode(code9, digits);
            if (code is null || name is null || !seen.Add(code))
            {
                skipped++;
                return;
            }

            rows.Add(new PsgcRow(code, name.Length > 150 ? name[..150] : name, level));
        }

        foreach (var (code, name) in regions)
        {
            Add(code, 2, TidyPlaceName(name)?.Replace("Peninzula", "Peninsula"), "Reg");
        }

        foreach (var (code, name) in provinces)
        {
            var tidy = TidyPlaceName(name);
            if (code is { Length: 4 } && (code.StartsWith(NcrRegion, StringComparison.Ordinal) || IsCityName(tidy)))
            {
                continue; // NCR district or independent city, not a province
            }

            Add(code, 4, tidy, "Prov");
        }

        var manila = false;
        foreach (var (code, name) in cities)
        {
            if (code is { Length: 6 } && code.StartsWith(ManilaCode, StringComparison.Ordinal))
            {
                manila = true; // a district of Manila: its barangays go to the City of Manila below
                continue;
            }

            var tidy = TidyPlaceName(name);
            Add(code, 6, tidy, tidy?.Contains("City", StringComparison.OrdinalIgnoreCase) == true ? "City" : "Mun");
        }

        if (manila)
        {
            // Same code a Manila barangay's province part gives, so the barangay fallback finds it.
            Add(ManilaCode + "00", 6, "City of Manila", "City");
        }

        foreach (var (code, name) in barangays)
        {
            Add(code, 9, NameText.Clean(name) is { } clean ? RomanNumeral.Replace(clean, m => m.Value.ToUpperInvariant()) : null, "Bgy");
        }

        return (rows, skipped);
    }

    /// <summary>"0128" (4 digits) becomes "0102800000"; null when the code is not all digits of that length.</summary>
    internal static string? To10DigitCode(string? code, int digits) =>
        code is not null && code.Length == digits && code.All(char.IsAsciiDigit)
            ? (code[..2] + "0" + code[2..]).PadRight(10, '0')
            : null;

    /// <summary>The JSON is title-cased: "City Of Batac", "Davao Del Norte", "Tondo I / Ii". Restores PSA casing.</summary>
    internal static string? TidyPlaceName(string? value)
    {
        var name = NameText.Clean(value);
        if (name is null)
        {
            return null;
        }

        name = MidNameParticle.Replace(name, m => m.Value.ToLowerInvariant());
        return RomanNumeral.Replace(name, m => m.Value.ToUpperInvariant());
    }

    private static bool IsCityName(string? name) =>
        name is not null && (name.StartsWith("City of ", StringComparison.OrdinalIgnoreCase) || name.EndsWith(" City", StringComparison.OrdinalIgnoreCase));

    private static readonly Regex MidNameParticle = new(@"(?<=\S )(?:Of|De|Del)(?= )", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex RomanNumeral = new(@"\b[IVX][ivx]+\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Reads [{ "code": "...", "name": "..." }, …] keeping only the two named properties.</summary>
    private static async Task<List<(string? Code, string? Name)>> ReadJsonAsync(
        string folder, string file, string codeKey, string nameKey, CancellationToken ct)
    {
        await using var stream = File.OpenRead(Path.Combine(folder, file));
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (json.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException($"{file} should be a JSON array.");
        }

        var items = new List<(string?, string?)>(json.RootElement.GetArrayLength());
        foreach (var item in json.RootElement.EnumerateArray())
        {
            items.Add((Str(item, codeKey), Str(item, nameKey)));
        }

        return items;

        static string? Str(JsonElement item, string key) =>
            item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var v)
                ? v.ValueKind switch
                {
                    JsonValueKind.String => v.GetString(),
                    JsonValueKind.Number => v.GetRawText(),
                    _ => null,
                }
                : null;
    }

    // ------------------------------------------------------------------ School import

    public async Task<ServiceResult<ImportSummary>> ImportSchoolsAsync(Stream csv, CancellationToken ct = default)
    {
        var table = await CsvReader.ReadAsync(csv, ct);
        var idCol = table.FindColumn("School ID", "BEIS School ID", "SchoolId", "ID");
        var nameCol = table.FindColumn("School Name", "Name");
        var regionCol = table.FindColumn("Region");
        var divisionCol = table.FindColumn("Division");
        var municipalityCol = table.FindColumn("Municipality", "Municipality/City", "City/Municipality", "City");
        var sectorCol = table.FindColumn("Sector");

        if (idCol < 0 || nameCol < 0)
        {
            return ServiceResult<ImportSummary>.Fail("The CSV needs at least \"School ID\" and \"School Name\" columns.");
        }

        var existing = await db.Schools.AsNoTracking()
            .Select(s => new { s.Id, s.SchoolName, s.Region, s.Division, s.Municipality, s.Sector })
            .ToDictionaryAsync(s => s.Id, ct);

        int added = 0, updated = 0, skipped = 0, pending = 0;
        var seen = new HashSet<int>();
        var tracking = db.ChangeTracker.AutoDetectChangesEnabled;
        db.ChangeTracker.AutoDetectChangesEnabled = false;

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            foreach (var raw in table.Rows)
            {
                var name = NameText.Clean(CsvTable.Get(raw, nameCol));
                if (!int.TryParse(CsvTable.Get(raw, idCol), out var id) || id <= 0 || name is null || !seen.Add(id))
                {
                    skipped++;
                    continue;
                }

                var school = new School
                {
                    Id = id,
                    SchoolName = Truncate(name, 255)!,
                    Region = Truncate(NameText.Clean(CsvTable.Get(raw, regionCol)), 100),
                    Division = Truncate(NameText.Clean(CsvTable.Get(raw, divisionCol)), 150),
                    Municipality = Truncate(NameText.Clean(CsvTable.Get(raw, municipalityCol)), 150),
                    Sector = Truncate(NameText.Clean(CsvTable.Get(raw, sectorCol)), 20),
                };

                if (existing.TryGetValue(id, out var current))
                {
                    if (current.SchoolName == school.SchoolName && current.Region == school.Region && current.Division == school.Division
                        && current.Municipality == school.Municipality && current.Sector == school.Sector)
                    {
                        continue;
                    }

                    db.Schools.Update(school);
                    updated++;
                }
                else
                {
                    db.Schools.Add(school);
                    added++;
                }

                if (++pending >= BatchSize)
                {
                    await db.SaveChangesAsync(ct);
                    db.ChangeTracker.Clear();
                    pending = 0;
                }
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        finally
        {
            db.ChangeTracker.AutoDetectChangesEnabled = tracking;
            db.ChangeTracker.Clear();
        }

        var summary = new ImportSummary(added, updated, skipped);
        logger.LogInformation("School import finished: {Summary}", summary);
        return ServiceResult<ImportSummary>.Ok(summary, $"School import finished: {summary}.");
    }

    // ------------------------------------------------------------------ helpers

    private async Task<T> CachedAsync<T>(string key, string[] tables, Func<Task<T>> factory)
    {
        var cacheKey = $"ref:{key}:{versions.GetStamp(tables)}";
        if (cache.TryGetValue(cacheKey, out T? value) && value is not null)
        {
            return value;
        }

        value = await factory();
        cache.Set(cacheKey, value, LookupTtl);
        return value;
    }

    private static string? Truncate(string? value, int max) =>
        value is null ? null : value.Length <= max ? value : value[..max];
}