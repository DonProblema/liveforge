namespace Liveforge.Domain.Common;

/// <summary>Category of an <see cref="Error"/>. The API layer maps it to an HTTP status code.</summary>
public enum ErrorType
{
    Validation,
    NotFound,
    Conflict,
    Unauthorized,
    /// <summary>The caller is known, but this environment does not offer the operation.</summary>
    Forbidden,
    /// <summary>Well-formed, but the server refuses to accept it (e.g. an implausible score).</summary>
    Unprocessable,
    /// <summary>A dependency is down for now; the same request may succeed later.</summary>
    Unavailable,
}

/// <summary>
/// An expected business failure (invalid input, duplicate email, bad credentials...).
/// Exceptions are reserved for unexpected failures; expected ones are returned as values.
/// </summary>
/// <param name="Code">Stable, machine-readable code that clients can switch on (e.g. <c>players.email_taken</c>).</param>
/// <param name="Description">Human-readable explanation, safe to show to the player.</param>
/// <param name="Type">Category used to choose the HTTP status.</param>
public sealed record Error(string Code, string Description, ErrorType Type)
{
    public static Error Validation(string code, string description) => new(code, description, ErrorType.Validation);

    public static Error NotFound(string code, string description) => new(code, description, ErrorType.NotFound);

    public static Error Conflict(string code, string description) => new(code, description, ErrorType.Conflict);

    public static Error Unauthorized(string code, string description) => new(code, description, ErrorType.Unauthorized);

    public static Error Forbidden(string code, string description) => new(code, description, ErrorType.Forbidden);

    public static Error Unprocessable(string code, string description) => new(code, description, ErrorType.Unprocessable);

    public static Error Unavailable(string code, string description) => new(code, description, ErrorType.Unavailable);
}
