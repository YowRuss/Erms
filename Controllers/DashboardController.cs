using Erms.Infrastructure;
using Erms.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>Role landing pages: EMP-T/EMP-NT → Employee, HR/Admin → Hr.</summary>
public sealed class DashboardController(IDashboardService dashboards) : Controller
{
    [Authorize(Policy = Policies.Employee)]
    public async Task<IActionResult> Employee(CancellationToken ct)
    {
        var model = await dashboards.GetEmployeeDashboardAsync(User.GetUserId()!.Value, ct);
        return model is null ? NotFound() : View(model);
    }

    [Authorize(Policy = Policies.HrOrAdmin)]
    public async Task<IActionResult> Hr(CancellationToken ct) =>
        View(await dashboards.GetHrDashboardAsync(ct));
}
