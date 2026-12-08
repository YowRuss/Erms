using System.Security.Cryptography;
using Erms.Services.Common;
using Microsoft.Extensions.Caching.Memory;

namespace Erms.Services.Staff;

/// <summary>A rendered Service Record plus the token that serves its pictures and the same workbook for download.</summary>
public sealed record ServiceRecordPreview(string Token, string FileName, XlsxPreviewResult Rendered);

/// <summary>What a preview token gives access to (only for the user who opened it).</summary>
public sealed record ServiceRecordPreviewEntry(int ViewerId, byte[] File, string FileName, IReadOnlyDictionary<string, XlsxPreviewMedia> Media);

public interface IServiceRecordPreviewService
{
    /// <summary>
    /// Builds the filled Service Record for <paramref name="employeeId"/> and renders its printed pages.
    /// <paramref name="mediaUrl"/> builds picture URLs from (token, key).
    /// </summary>
    Task<ServiceResult<ServiceRecordPreview>> CreateAsync(int employeeId, int viewerId, Func<string, string, string> mediaUrl, CancellationToken ct = default);

    /// <summary>The same, for the sample used while editing the template wording.</summary>
    Task<ServiceResult<ServiceRecordPreview>> CreateSampleAsync(int viewerId, Func<string, string, string> mediaUrl, CancellationToken ct = default);

    /// <summary>The cached workbook and pictures of a preview, or null when expired or opened by someone else.</summary>
    ServiceRecordPreviewEntry? Get(string token, int viewerId);
}

public sealed class ServiceRecordPreviewService(
    IServiceRecordExporter exporter,
    IMemoryCache cache,
    ILogger<ServiceRecordPreviewService> logger) : IServiceRecordPreviewService
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(20);

    public Task<ServiceResult<ServiceRecordPreview>> CreateAsync(int employeeId, int viewerId, Func<string, string, string> mediaUrl, CancellationToken ct = default) =>
        RenderAsync(() => exporter.ExportAsync(employeeId, ct), employeeId, viewerId, mediaUrl);

    public Task<ServiceResult<ServiceRecordPreview>> CreateSampleAsync(int viewerId, Func<string, string, string> mediaUrl, CancellationToken ct = default) =>
        RenderAsync(() => exporter.ExportSampleAsync(ct), null, viewerId, mediaUrl);

    private async Task<ServiceResult<ServiceRecordPreview>> RenderAsync(
        Func<Task<ServiceResult<ServiceRecordFile>>> export, int? employeeId, int viewerId, Func<string, string, string> mediaUrl)
    {
        var result = await export();
        if (!result.Succeeded || result.Value is null)
        {
            return ServiceResult<ServiceRecordPreview>.Fail(
                result.Errors.FirstOrDefault()?.Message ?? result.Message ?? "The Service Record could not be prepared.");
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        XlsxPreviewResult rendered;
        try
        {
            rendered = XlsxPreview.Render(result.Value.Content, key => mediaUrl(token, key));
        }
        catch (Exception ex)
        {
            // The download still works; the page says the preview could not be drawn.
            logger.LogWarning(ex, "Service Record preview rendering failed for user {UserId}", employeeId);
            rendered = new XlsxPreviewResult([], "", new Dictionary<string, XlsxPreviewMedia>());
        }

        cache.Set(Key(token), new ServiceRecordPreviewEntry(viewerId, result.Value.Content, result.Value.FileName, rendered.Media),
            new MemoryCacheEntryOptions { SlidingExpiration = Lifetime });

        return ServiceResult<ServiceRecordPreview>.Ok(new ServiceRecordPreview(token, result.Value.FileName, rendered));
    }

    public ServiceRecordPreviewEntry? Get(string token, int viewerId) =>
        token.Length == 32 && token.All(char.IsAsciiHexDigitLower)
        && cache.TryGetValue(Key(token), out ServiceRecordPreviewEntry? entry) && entry is not null && entry.ViewerId == viewerId
            ? entry
            : null;

    private static string Key(string token) => $"service-record-preview:{token}";
}