using System.ComponentModel.DataAnnotations;
using Erms.Models.Constants;

namespace Erms.Models.Entities;

/// <summary>Table: Holidays.</summary>
public class Holiday
{
    public int Id { get; set; }
    public DateOnly HolidayDate { get; set; }
    [MaxLength(150)] public string Name { get; set; } = string.Empty;

    /// <summary>Regular Holiday, Special Non-Working or School Suspension.</summary>
    [MaxLength(30)] public string HolidayType { get; set; } = HolidayTypes.Regular;
}

/// <summary>Table: RefRegions (PSGC).</summary>
public class RefRegion
{
    public int Id { get; set; }

    /// <summary>10-digit PSGC code.</summary>
    [MaxLength(10)] public string Code { get; set; } = string.Empty;
    [MaxLength(150)] public string Name { get; set; } = string.Empty;
}

/// <summary>Table: RefProvinces (PSGC).</summary>
public class RefProvince
{
    public int Id { get; set; }
    [MaxLength(10)] public string Code { get; set; } = string.Empty;
    [MaxLength(150)] public string Name { get; set; } = string.Empty;
    public int RegionId { get; set; }
    public RefRegion? Region { get; set; }
}

/// <summary>Table: RefCities (PSGC cities and municipalities).</summary>
public class RefCity
{
    public int Id { get; set; }
    [MaxLength(10)] public string Code { get; set; } = string.Empty;
    [MaxLength(150)] public string Name { get; set; } = string.Empty;

    /// <summary>"City" or "Mun".</summary>
    [MaxLength(10)] public string Level { get; set; } = "Mun";

    public int RegionId { get; set; }
    public RefRegion? Region { get; set; }

    /// <summary>NULL for NCR cities and independent / highly urbanised cities.</summary>
    public int? ProvinceId { get; set; }
    public RefProvince? Province { get; set; }
}

/// <summary>Table: RefBarangays (PSGC).</summary>
public class RefBarangay
{
    public int Id { get; set; }
    [MaxLength(10)] public string Code { get; set; } = string.Empty;
    [MaxLength(150)] public string Name { get; set; } = string.Empty;
    public int CityId { get; set; }
    public RefCity? City { get; set; }
}

/// <summary>Table: Schools. Id is the DepEd School ID (not auto-generated).</summary>
public class School
{
    public int Id { get; set; }
    [MaxLength(255)] public string SchoolName { get; set; } = string.Empty;
    [MaxLength(100)] public string? Region { get; set; }
    [MaxLength(150)] public string? Division { get; set; }
    [MaxLength(150)] public string? Municipality { get; set; }

    /// <summary>Public or Private.</summary>
    [MaxLength(20)] public string? Sector { get; set; }
}

/// <summary>Table: Countries.</summary>
public class Country
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = string.Empty;

    /// <summary>ISO 3166-1 alpha-2.</summary>
    [MaxLength(2)] public string IsoCode { get; set; } = string.Empty;
}

/// <summary>Table: PasswordResetTokens. Only the SHA-256 hash of the emailed token is stored.</summary>
public class PasswordResetToken : IUserOwned
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    /// <summary>Lower-case hex SHA-256 of the raw token.</summary>
    [MaxLength(64)] public string TokenHash { get; set; } = string.Empty;

    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    [MaxLength(45)] public string? RequestIp { get; set; }
}
