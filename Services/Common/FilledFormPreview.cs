using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace Erms.Services.Common;

/// <summary>A rendered form plus the token that serves its pictures and the same workbook for download.</summary>
public sealed record FilledFormPreview(string Token, string FileName, XlsxPreviewResult Rendered);

/// <summary>What a preview token gives access to - only for the user who opened it.</summary>
public sealed record FilledFormPreviewEntry(
    int ViewerId, byte[] File, string FileName, IReadOnlyDictionary<string, XlsxPreviewMedia> Media);

public interface IFilledFormPreviewService
{
    /// <summary>
    /// Renders an already-filled workbook and caches it under a one-off token.
    /// <paramref name="scope"/> keeps one module's tokens from resolving in another's.
    /// </summary>
    FilledFormPreview Create(string scope, byte[] workbook, string fileName, int viewerId, Func<string, string, string> mediaUrl);

    /// <summary>The cached workbook and pictures, or null when expired or opened by someone else.</summary>
    FilledFormPreviewEntry? Get(string scope, string token, int viewerId);
}

/// <summary>
/// The preview half of "preview before download", for any module that fills an official .xlsx.
/// The workbook is built by the module's own exporter; only the rendering, the token and the
/// twenty-minute cache live here.
/// </summary>
public sealed class FilledFormPreviewService(IMemoryCache cache, ILogger<FilledFormPreviewService> logger)
    : IFilledFormPreviewService
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(20);

    public FilledFormPreview Create(
        string scope, byte[] workbook, string fileName, int viewerId, Func<string, string, string> mediaUrl)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

        XlsxPreviewResult rendered;
        try
        {
            rendered = XlsxPreview.Render(workbook, key => mediaUrl(token, key));
        }
        catch (Exception ex)
        {
            // The download still works; the page says the preview could not be drawn.
            logger.LogWarning(ex, "{Scope} preview rendering failed for viewer {ViewerId}", scope, viewerId);
            rendered = new XlsxPreviewResult([], "", new Dictionary<string, XlsxPreviewMedia>());
        }

        cache.Set(Key(scope, token), new FilledFormPreviewEntry(viewerId, workbook, fileName, rendered.Media),
            new MemoryCacheEntryOptions { SlidingExpiration = Lifetime });

        return new FilledFormPreview(token, fileName, rendered);
    }

    public FilledFormPreviewEntry? Get(string scope, string token, int viewerId) =>
        token.Length == 32 && token.All(char.IsAsciiHexDigitLower)
        && cache.TryGetValue(Key(scope, token), out FilledFormPreviewEntry? entry)
        && entry is not null && entry.ViewerId == viewerId
            ? entry
            : null;

    private static string Key(string scope, string token) => $"{scope}-preview:{token}";
}