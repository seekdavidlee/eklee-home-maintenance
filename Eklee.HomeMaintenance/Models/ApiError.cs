namespace Eklee.HomeMaintenance.Models;

public enum ErrorCode
{
    BAD_REQUEST,
    VALIDATION_ERROR,
    NOT_FOUND,
    CONFLICT,
    UNAUTHORIZED,
    FORBIDDEN,
    INTERNAL_ERROR,
    SERVICE_UNAVAILABLE
}

public sealed record ErrorEnvelope(ApiError Error);
public sealed record ApiError(string Code, string Message, object? Details = null);

public sealed class ApiException(int statusCode, ErrorCode code, string message, object? details = null)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public ErrorCode Code { get; } = code;
    public object? Details { get; } = details;
}