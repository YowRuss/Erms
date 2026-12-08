using Erms.Infrastructure;
using Erms.Models.Constants;
using Microsoft.AspNetCore.Mvc;

namespace Erms.Controllers;

public sealed class HomeController : Controller
{
    /// <summary>"/" sends employees to the Employee Dashboard and HR/Admin to the HR Dashboard.</summary>
    public IActionResult Index() =>
        User.GetRoleId() == RoleIds.Employee
            ? RedirectToAction("Employee", "Dashboard")
            : RedirectToAction("Hr", "Dashboard");
}
