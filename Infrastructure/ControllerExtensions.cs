using System.Security.Claims;
using Erms.Models.Constants;
using Erms.Services.Common;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Erms.Infrastructure;

public static class ControllerExtensions
{
    /// <summary>Copies service errors into ModelState. Field "" becomes a form-level (summary) error.</summary>
    public static void AddServiceErrors(this ModelStateDictionary modelState, ServiceResult result, string prefix = "")
    {
        foreach (var error in result.Errors)
        {
            var key = string.IsNullOrEmpty(error.Field) ? string.Empty : prefix + error.Field;
            modelState.AddModelError(key, error.Message);
        }
    }

    public static int? GetUserId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public static int GetRoleId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(ErmsClaims.RoleId), out var id) ? id : RoleIds.Employee;

    public static bool IsHrOrAdmin(this ClaimsPrincipal user) =>
        user.IsInRole(RoleNames.Hr) || user.IsInRole(RoleNames.Admin);

    /// <summary>Client IP used as the login-throttle key (IPv4-mapped IPv6 normalised).</summary>
    public static string GetClientIp(this HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress;
        if (ip is null)
        {
            return "unknown";
        }

        return (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
    }
}
