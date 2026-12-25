using Liveforge.Domain.Common;

namespace Liveforge.Api.Common;

internal static class ErrorResults
{
    /// <summary>
    /// Maps an expected business error to an RFC 9457 problem response. The stable <c>code</c> extension lets
    /// game clients react to specific errors without parsing human-readable text.
    /// </summary>
    public static IResult ToProblem(this Error error)
    {
        var (status, title) = error.Type switch
        {
            ErrorType.Validation => (StatusCodes.Status400BadRequest, "Invalid request"),
            ErrorType.NotFound => (StatusCodes.Status404NotFound, "Not found"),
            ErrorType.Conflict => (StatusCodes.Status409Conflict, "Conflict"),
            ErrorType.Unauthorized => (StatusCodes.Status401Unauthorized, "Unauthorized"),
            ErrorType.Forbidden => (StatusCodes.Status403Forbidden, "Forbidden"),
            ErrorType.Unprocessable => (StatusCodes.Status422UnprocessableEntity, "Rejected"),
            ErrorType.Unavailable => (StatusCodes.Status503ServiceUnavailable, "Temporarily unavailable"),
            _ => (StatusCodes.Status500InternalServerError, "Server error"),
        };

        return TypedResults.Problem(
            statusCode: status,
            title: title,
            detail: error.Description,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }
}
