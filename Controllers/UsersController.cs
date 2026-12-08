using System.Text.Json;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.ViewModels;
using Erms.Services.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>Module 2 (part): user accounts list and account creation for HR/Admin.</summary>
[Authorize(Policy = Policies.HrOrAdmin)]
public sealed class UsersController(IAccountService accounts) : Controller
{
    private const int PageSize = 15;
    private const string NewAccountKey = "NewAccount";

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] UserQuery query, CancellationToken ct)
    {
        NewAccountNotice? notice = null;
        if (TempData[NewAccountKey] is string json)
        {
            notice = JsonSerializer.Deserialize<NewAccountNotice>(json);
        }

        return View(new UserIndexViewModel
        {
            Query = query,
            Results = await accounts.SearchAsync(query, PageSize, ct),
            TabCounts = await accounts.GetTabCountsAsync(ct),
            NewAccount = notice,
            CanCreateStaff = User.GetRoleId() == RoleIds.Admin,
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create(int? role, CancellationToken ct)
    {
        var actorRole = User.GetRoleId();
        var form = new CreateAccountInputModel();
        if (role is int r && accounts.CreatableRoles(actorRole).Any(o => o.RoleId == r))
        {
            form.RoleId = r;
        }

        return View(new CreateAccountViewModel { Form = form, Options = await accounts.GetFormOptionsAsync(actorRole, ct) });
    }

    [HttpPost]
    public async Task<IActionResult> Create([Bind(Prefix = "Form")] CreateAccountInputModel form, CancellationToken ct)
    {
        var actorRole = User.GetRoleId();
        if (ModelState.IsValid)
        {
            var result = await accounts.CreateAsync(form, actorRole, ct);
            if (result.Succeeded)
            {
                var created = result.Value!;
                // Shown once on the next page, then discarded (TempData is read-once and encrypted).
                TempData[NewAccountKey] = JsonSerializer.Serialize(
                    new NewAccountNotice(created.FullName, created.Username, created.RoleLabel, created.TemporaryPassword));
                return RedirectToAction(nameof(Index));
            }

            ModelState.AddServiceErrors(result, "Form.");
        }

        form.TemporaryPassword = null; // never echo a typed password back into the page
        return View(new CreateAccountViewModel { Form = form, Options = await accounts.GetFormOptionsAsync(actorRole, ct) });
    }
}
