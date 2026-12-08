using Erms.Data;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services.MasterData;

public sealed record PositionListItem(int Id, string PositionName, string Category, int SalaryGrade, int AssignedCount);

public interface IPositionService
{
    Task<PagedResult<PositionListItem>> SearchAsync(PositionQuery query, int pageSize, CancellationToken ct = default);
    Task<IReadOnlyList<Position>> ListAllAsync(CancellationToken ct = default);
    Task<ServiceResult<Position>> CreateAsync(PositionInputModel input, CancellationToken ct = default);

    /// <summary>Updates a position. A category change re-syncs EmployeeType of every assigned user in the same transaction.</summary>
    Task<ServiceResult<Position>> UpdateAsync(int id, PositionInputModel input, CancellationToken ct = default);

    Task<ServiceResult> DeleteAsync(int id, CancellationToken ct = default);
}

public sealed class PositionService(ErmsDbContext db, ILogger<PositionService> logger) : IPositionService
{
    public async Task<PagedResult<PositionListItem>> SearchAsync(PositionQuery query, int pageSize, CancellationToken ct = default)
    {
        var q = db.Positions.AsNoTracking();

        var search = NameText.Clean(query.Search);
        if (search is not null)
        {
            q = q.Where(p => p.PositionName.Contains(search));
        }

        if (PositionCategories.IsValid(query.Category))
        {
            q = q.Where(p => p.Category == query.Category);
        }

        var total = await q.CountAsync(ct);
        var page = Math.Min(PagedResult<PositionListItem>.ClampPage(query.Page), Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));

        var items = await q
            .OrderBy(p => p.PositionName)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new PositionListItem(
                p.Id, p.PositionName, p.Category, p.SalaryGrade,
                db.Users.Count(u => u.PositionId == p.Id)))
            .ToListAsync(ct);

        return new PagedResult<PositionListItem> { Items = items, Page = page, PageSize = pageSize, TotalCount = total };
    }

    public async Task<IReadOnlyList<Position>> ListAllAsync(CancellationToken ct = default) =>
        await db.Positions.AsNoTracking().OrderBy(p => p.PositionName).ToListAsync(ct);

    public async Task<ServiceResult<Position>> CreateAsync(PositionInputModel input, CancellationToken ct = default)
    {
        var validation = Validate(input, out var name);
        if (validation is not null)
        {
            return validation;
        }

        if (await db.Positions.AnyAsync(p => p.PositionName == name, ct))
        {
            return ServiceResult<Position>.Fail($"Position \"{name}\" already exists.", nameof(input.PositionName));
        }

        var position = new Position { PositionName = name, Category = input.Category, SalaryGrade = input.SalaryGrade };
        db.Positions.Add(position);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "Insert of position {Name} failed", name);
            return ServiceResult<Position>.Fail($"Position \"{name}\" already exists.", nameof(input.PositionName));
        }

        return ServiceResult<Position>.Ok(position, $"Position \"{name}\" added.");
    }

    public async Task<ServiceResult<Position>> UpdateAsync(int id, PositionInputModel input, CancellationToken ct = default)
    {
        var validation = Validate(input, out var name);
        if (validation is not null)
        {
            return validation;
        }

        var position = await db.Positions.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (position is null)
        {
            return ServiceResult<Position>.Fail("Position not found. It may have been deleted.");
        }

        if (await db.Positions.AnyAsync(p => p.PositionName == name && p.Id != id, ct))
        {
            return ServiceResult<Position>.Fail($"Position \"{name}\" already exists.", nameof(input.PositionName));
        }

        var categoryChanged = position.Category != input.Category;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        position.PositionName = name;
        position.Category = input.Category;
        position.SalaryGrade = input.SalaryGrade;

        var resynced = 0;
        if (categoryChanged)
        {
            var employeeType = EmployeeTypes.FromCategory(input.Category);
            var holders = await db.Users
                .Where(u => u.PositionId == id && u.EmployeeType != employeeType)
                .ToListAsync(ct);

            foreach (var user in holders)
            {
                user.EmployeeType = employeeType;
            }

            resynced = holders.Count;
        }

        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "Update of position {Id} failed", id);
            return ServiceResult<Position>.Fail($"Position \"{name}\" already exists.", nameof(input.PositionName));
        }

        if (resynced > 0)
        {
            logger.LogInformation("Position {Id} category changed to {Category}; {Count} employees re-synced", id, input.Category, resynced);
        }

        var message = resynced > 0
            ? $"Position \"{name}\" updated. {resynced} employee(s) re-classified as {input.Category}."
            : $"Position \"{name}\" updated.";
        return ServiceResult<Position>.Ok(position, message);
    }

    public async Task<ServiceResult> DeleteAsync(int id, CancellationToken ct = default)
    {
        var position = await db.Positions.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (position is null)
        {
            return ServiceResult.Fail("Position not found. It may already have been deleted.");
        }

        var holders = await db.Users.CountAsync(u => u.PositionId == id, ct);
        if (holders > 0)
        {
            return ServiceResult.Fail(
                $"\"{position.PositionName}\" is held by {holders} employee(s). Reassign them before deleting this position.");
        }

        db.Positions.Remove(position);
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok($"Position \"{position.PositionName}\" deleted.");
    }

    private static ServiceResult<Position>? Validate(PositionInputModel input, out string name)
    {
        name = NameText.ToUpperNameOrEmpty(input.PositionName);
        var errors = new List<FieldError>();

        if (name.Length == 0)
        {
            errors.Add(new FieldError(nameof(input.PositionName), "Position name is required."));
        }
        else if (name.Length > 150)
        {
            errors.Add(new FieldError(nameof(input.PositionName), "Position name must be 150 characters or fewer."));
        }

        if (!PositionCategories.IsValid(input.Category))
        {
            errors.Add(new FieldError(nameof(input.Category), "Category must be Teaching or Non-Teaching."));
        }

        if (input.SalaryGrade is < 1 or > 33)
        {
            errors.Add(new FieldError(nameof(input.SalaryGrade), "Salary grade must be between 1 and 33."));
        }

        return errors.Count > 0 ? ServiceResult<Position>.Fail(errors) : null;
    }
}
