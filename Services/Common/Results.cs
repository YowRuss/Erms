namespace Erms.Services.Common;

public sealed record FieldError(string Field, string Message);

/// <summary>Outcome of a service call. Field = "" means a form-level error.</summary>
public class ServiceResult
{
    public List<FieldError> Errors { get; } = [];
    public string? Message { get; init; }
    public bool Succeeded => Errors.Count == 0;

    public static ServiceResult Ok(string? message = null) => new() { Message = message };

    public static ServiceResult Fail(string message, string field = "")
    {
        var result = new ServiceResult();
        result.Errors.Add(new FieldError(field, message));
        return result;
    }

    public static ServiceResult Fail(IEnumerable<FieldError> errors)
    {
        var result = new ServiceResult();
        result.Errors.AddRange(errors);
        return result;
    }
}

public sealed class ServiceResult<T> : ServiceResult
{
    public T? Value { get; init; }

    public static ServiceResult<T> Ok(T value, string? message = null) => new() { Value = value, Message = message };

    public static new ServiceResult<T> Fail(string message, string field = "")
    {
        var result = new ServiceResult<T>();
        result.Errors.Add(new FieldError(field, message));
        return result;
    }

    public static new ServiceResult<T> Fail(IEnumerable<FieldError> errors)
    {
        var result = new ServiceResult<T>();
        result.Errors.AddRange(errors);
        return result;
    }
}

public sealed class PagedResult<T>
{
    public required IReadOnlyList<T> Items { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public required int TotalCount { get; init; }

    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
    public int FirstItemNumber => TotalCount == 0 ? 0 : ((Page - 1) * PageSize) + 1;
    public int LastItemNumber => Math.Min(Page * PageSize, TotalCount);

    public static int ClampPage(int page) => page < 1 ? 1 : page;
}
