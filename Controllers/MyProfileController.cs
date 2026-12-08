using Erms.Infrastructure;
using Erms.Models.ViewModels;
using Erms.Services.Accounts;
using Erms.Services.Common;
using Erms.Services.Cto;
using Erms.Services.Leave;
using Erms.Services.Pds;
using Erms.Services.Staff;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

/// <summary>
/// The signed-in user's own profile: who they are, what they are owed, and the way into each of
/// their records. Open to every role - HR and Admin have accounts too, and need somewhere to set
/// their own recovery e-mail. The record cards are Employee-only, because the /My/* routes are.
/// Every action works on the cookie's user id, so there is no id to tamper with.
/// </summary>
[Authorize]
[Route("My/Profile")]
public sealed class MyProfileController(
    IStaffDirectoryService staff, IPdsService pds, ILeaveService leave, ICtoService cto,
    Erms.Services.Salary.ISalaryService salary, Erms.Services.Accounts.IAccountService accounts,
    IAppClock clock) : Controller
{
    private int UserId => User.GetUserId() ?? throw new InvalidOperationException("Signed-in user has no id.");

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var model = await BuildAsync(null, null, ct);
        return model is null ? NotFound() : View(model);
    }

    /// <summary>The recovery e-mail and emergency contact. Open to every role.</summary>
    [HttpPost("account")]
    public async Task<IActionResult> Account([Bind(Prefix = "Account")] OwnAccountForm form, CancellationToken ct)
    {
        var result = await accounts.UpdateOwnAccountAsync(UserId, form, ct);
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(Index));
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Field, error.Message);
        }

        var model = await BuildAsync(null, form, ct);
        return model is null ? NotFound() : View(nameof(Index), model);
    }

    /// <summary>Items 19-21 and the residential address. Nothing else on the page is writable.</summary>
    [HttpPost("contact")]
    public async Task<IActionResult> Contact([Bind(Prefix = "Contact")] ProfileContactForm form, CancellationToken ct)
    {
        var result = await pds.UpdateContactAsync(UserId, form, ct);
        if (result.Succeeded)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(Index));
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Field, error.Message);
        }

        var model = await BuildAsync(form, null, ct);
        return model is null ? NotFound() : View(nameof(Index), model);
    }

    private async Task<MyProfileViewModel?> BuildAsync(
        ProfileContactForm? posted, OwnAccountForm? postedAccount, CancellationToken ct)
    {
        var profile = await staff.GetOwnProfileAsync(UserId, ct);
        if (profile is null)
        {
            return null;
        }

        // HR and Admin have no /My/* records, so those cards are left off for them.
        var isEmployee = User.IsInRole(Erms.Models.Constants.RoleNames.Employee);
        var pay = await salary.GetSalaryAsync(UserId, clock.Today, ct);
        var steps = await salary.GetHistoryAsync(UserId, ct);

        return new MyProfileViewModel
        {
            Profile = profile,
            Contact = posted ?? ProfileContactForm.From(profile.Pds),
            Leave = await leave.GetBalanceAsync(UserId, ct),
            Cto = await cto.GetBalanceAsync(UserId, ct),
            CanEditContact = isEmployee && profile.Pds is not null,
            IsEmployee = isEmployee,
            Account = postedAccount ?? OwnAccountForm.From(profile),
            Salary = pay,
            NextStepDueOn = steps?.NextDueOn,
            AtMaxStep = steps?.AtMaxStep ?? false,
        };
    }
}