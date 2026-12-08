using Erms.Infrastructure;
using Erms.Models.ViewModels;
using Erms.Services.MasterData;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Erms.Controllers;

/// <summary>Module 12: PSGC and DepEd school reference data (view for HR/Admin, imports for Admin).</summary>
[Authorize(Policy = Policies.HrOrAdmin)]
public sealed class ReferenceDataController(
    IReferenceDataService referenceData,
    IOptions<PsgcJsonOptions> psgcJson,
    IWebHostEnvironment env) : Controller
{
    private const long MaxUploadBytes = 30 * 1024 * 1024;

    private string PsgcJsonFolder => psgcJson.Value.ResolveFolder(env.ContentRootPath);

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct) => View(new ReferenceDataViewModel
    {
        Counts = await referenceData.GetCountsAsync(ct),
        CanImport = User.IsInRole(Models.Constants.RoleNames.Admin),
        PsgcJsonFolder = PsgcJsonFolder,
        PsgcJsonMissing = PsgcJsonFiles.Missing(PsgcJsonFolder),
    });

    /// <summary>Loads region/province/city/barangay JSON from the Psgc:JsonFolder folder on the server.</summary>
    [HttpPost]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> ImportPsgcJson(CancellationToken ct)
    {
        var result = await referenceData.ImportPsgcJsonAsync(PsgcJsonFolder, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? result.Message : result.Errors[0].Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Policy = Policies.AdminOnly)]
    [RequestSizeLimit(MaxUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
    public Task<IActionResult> ImportPsgc(IFormFile? file, CancellationToken ct) =>
        ImportAsync(file, referenceData.ImportPsgcAsync, ct);

    [HttpPost]
    [Authorize(Policy = Policies.AdminOnly)]
    [RequestSizeLimit(MaxUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
    public Task<IActionResult> ImportSchools(IFormFile? file, CancellationToken ct) =>
        ImportAsync(file, referenceData.ImportSchoolsAsync, ct);

    private async Task<IActionResult> ImportAsync(
        IFormFile? file,
        Func<Stream, CancellationToken, Task<Services.Common.ServiceResult<ImportSummary>>> import,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            TempData["Error"] = "Choose a CSV file to import.";
            return RedirectToAction(nameof(Index));
        }

        if (!string.Equals(Path.GetExtension(file.FileName), ".csv", StringComparison.OrdinalIgnoreCase))
        {
            TempData["Error"] = "Only .csv files can be imported. In Excel use File > Save As > CSV UTF-8.";
            return RedirectToAction(nameof(Index));
        }

        await using var stream = file.OpenReadStream();
        var result = await import(stream, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? result.Message : result.Errors[0].Message;
        return RedirectToAction(nameof(Index));
    }
}

/// <summary>PSGC cascading dropdown endpoints.</summary>
[ApiController]
[Authorize]
[Route("api/psgc")]
public sealed class PsgcApiController(IReferenceDataService referenceData) : ControllerBase
{
    [HttpGet("regions")]
    public async Task<IActionResult> Regions(CancellationToken ct) => Ok(await referenceData.GetRegionsAsync(ct));

    [HttpGet("provinces")]
    public async Task<IActionResult> Provinces([FromQuery] int regionId, CancellationToken ct) =>
        Ok(await referenceData.GetProvincesAsync(regionId, ct));

    /// <summary>?provinceId=… for a province's cities; ?regionId=… alone for NCR / independent cities.</summary>
    [HttpGet("cities")]
    public async Task<IActionResult> Cities([FromQuery] int regionId, [FromQuery] int? provinceId, CancellationToken ct) =>
        Ok(await referenceData.GetCitiesAsync(regionId, provinceId, ct));

    [HttpGet("barangays")]
    public async Task<IActionResult> Barangays([FromQuery] int cityId, CancellationToken ct) =>
        Ok(await referenceData.GetBarangaysAsync(cityId, ct));
}

/// <summary>DepEd school autocomplete (by School ID prefix or name).</summary>
[ApiController]
[Authorize]
[Route("api/schools")]
public sealed class SchoolsApiController(IReferenceDataService referenceData) : ControllerBase
{
    [HttpGet("search")]
    public async Task<IActionResult> Search([FromQuery] string? q, [FromQuery] int limit = 10, CancellationToken ct = default) =>
        Ok(await referenceData.SearchSchoolsAsync(q, limit, ct));
}