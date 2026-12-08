using System.Security.Cryptography;
using Erms.Services.Common;
using Microsoft.Extensions.Caching.Memory;

namespace Erms.Services.Pds;

/// <summary>A rendered preview plus the token that serves its pictures and the exact same workbook for download.</summary>
public sealed record PdsPreview(string Token, string FileName, XlsxPreviewResult Rendered);

/// <summary>What a preview token gives access to (only for the user who opened it).</summary>
public sealed record PdsPreviewEntry(int ViewerId, byte[] File, string FileName, IReadOnlyDictionary<string, XlsxPreviewMedia> Media);

public interface IPdsPreviewService
{
    /// <summary>
    /// Builds the filled CS Form 212 for <paramref name="employeeId"/> and renders its printed pages.
    /// <paramref name="mediaUrl"/> builds picture URLs from (token, key).
    /// </summary>
    Task<ServiceResult<PdsPreview>> CreateAsync(int employeeId, int viewerId, Func<string, string, string> mediaUrl, CancellationToken ct = default);

    /// <summary>The cached workbook and pictures of a preview, or null when expired or opened by someone else.</summary>
    PdsPreviewEntry? Get(string token, int viewerId);
}

public sealed class PdsPreviewService(IPdsExcelExporter exporter, IMemoryCache cache, ILogger<PdsPreviewService> logger) : IPdsPreviewService
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(20);

    public async Task<ServiceResult<PdsPreview>> CreateAsync(int employeeId, int viewerId, Func<string, string, string> mediaUrl, CancellationToken ct = default)
    {
        var export = await exporter.ExportAsync(employeeId, ct);
        if (!export.Succeeded || export.Value is null)
        {
            return ServiceResult<PdsPreview>.Fail(export.Errors.FirstOrDefault()?.Message ?? export.Message ?? "The PDS could not be prepared.");
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        XlsxPreviewResult rendered;
        try
        {
            rendered = XlsxPreview.Render(export.Value.Content, key => mediaUrl(token, key));
        }
        catch (Exception ex)
        {
            // The download still works; the page says the preview could not be drawn.
            logger.LogWarning(ex, "PDS preview rendering failed for user {UserId}", employeeId);
            rendered = new XlsxPreviewResult([], "", new Dictionary<string, XlsxPreviewMedia>());
        }

        cache.Set(Key(token), new PdsPreviewEntry(viewerId, export.Value.Content, export.Value.FileName, rendered.Media),
            new MemoryCacheEntryOptions { SlidingExpiration = Lifetime });

        return ServiceResult<PdsPreview>.Ok(new PdsPreview(token, export.Value.FileName, rendered));
    }

    public PdsPreviewEntry? Get(string token, int viewerId) =>
        token.Length == 32 && token.All(char.IsAsciiHexDigitLower)
        && cache.TryGetValue(Key(token), out PdsPreviewEntry? entry) && entry is not null && entry.ViewerId == viewerId
            ? entry
            : null;

    private static string Key(string token) => $"pds-preview:{token}";
}