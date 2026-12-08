using Erms.Data;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services.MasterData;

public sealed record LearningAreaListItem(int Id, string Name, int AssignedCount);

public interface ILearningAreaService
{
    Task<PagedResult<LearningAreaListItem>> SearchAsync(string? search, int page, int pageSize, CancellationToken ct = default);
    Task<IReadOnlyList<LearningArea>> ListAllAsync(CancellationToken ct = default);
    Task<ServiceResult<LearningArea>> SaveAsync(LearningAreaInputModel input, CancellationToken ct = default);
    Task<ServiceResult> DeleteAsync(int id, CancellationToken ct = default);
}

public sealed class LearningAreaService(ErmsDbContext db, ILogger<LearningAreaService> logger) : ILearningAreaService
{
    public async Task<PagedResult<LearningAreaListItem>> SearchAsync(string? search, int page, int pageSize, CancellationToken ct = default)
    {
        var q = db.LearningAreas.AsNoTracking();
        var term = NameText.Clean(search);
        if (term is not null)
        {
            q = q.Where(l => l.Name.Contains(term));
        }

        var total = await q.CountAsync(ct);
        page = Math.Min(PagedResult<LearningAreaListItem>.ClampPage(page), Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));

        var items = await q
            .OrderBy(l => l.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(l => new LearningAreaListItem(l.Id, l.Name, db.Users.Count(u => u.LearningAreaId == l.Id)))
            .ToListAsync(ct);

        return new PagedResult<LearningAreaListItem> { Items = items, Page = page, PageSize = pageSize, TotalCount = total };
    }

    public async Task<IReadOnlyList<LearningArea>> ListAllAsync(CancellationToken ct = default) =>
        await db.LearningAreas.AsNoTracking().OrderBy(l => l.Name).ToListAsync(ct);

    public async Task<ServiceResult<LearningArea>> SaveAsync(LearningAreaInputModel input, CancellationToken ct = default)
    {
        var name = NameText.ToUpperNameOrEmpty(input.Name);
        if (name.Length == 0)
        {
            return ServiceResult<LearningArea>.Fail("Learning area name is required.", nameof(input.Name));
        }

        if (name.Length > 150)
        {
            return ServiceResult<LearningArea>.Fail("Name must be 150 characters or fewer.", nameof(input.Name));
        }

        var id = input.Id ?? 0;
        if (await db.LearningAreas.AnyAsync(l => l.Name == name && l.Id != id, ct))
        {
            return ServiceResult<LearningArea>.Fail($"Learning area \"{name}\" already exists.", nameof(input.Name));
        }

        LearningArea? area;
        if (id == 0)
        {
            area = new LearningArea { Name = name };
            db.LearningAreas.Add(area);
        }
        else
        {
            area = await db.LearningAreas.FirstOrDefaultAsync(l => l.Id == id, ct);
            if (area is null)
            {
                return ServiceResult<LearningArea>.Fail("Learning area not found. It may have been deleted.");
            }

            area.Name = name;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "Saving learning area {Name} failed", name);
            return ServiceResult<LearningArea>.Fail($"Learning area \"{name}\" already exists.", nameof(input.Name));
        }

        return ServiceResult<LearningArea>.Ok(area, id == 0 ? $"Learning area \"{name}\" added." : $"Learning area \"{name}\" updated.");
    }

    public async Task<ServiceResult> DeleteAsync(int id, CancellationToken ct = default)
    {
        var area = await db.LearningAreas.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (area is null)
        {
            return ServiceResult.Fail("Learning area not found. It may already have been deleted.");
        }

        var assigned = await db.Users.CountAsync(u => u.LearningAreaId == id, ct);
        if (assigned > 0)
        {
            return ServiceResult.Fail($"\"{area.Name}\" is assigned to {assigned} employee(s). Reassign them first.");
        }

        db.LearningAreas.Remove(area);
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok($"Learning area \"{area.Name}\" deleted.");
    }
}
