namespace Liveforge.Application.Abstractions.Persistence;

/// <summary>Thrown by <see cref="IUnitOfWork"/> when an insert or update violates a unique constraint.</summary>
public sealed class UniqueConstraintViolationException : Exception
{
    public UniqueConstraintViolationException() { }

    public UniqueConstraintViolationException(string message, string? constraintName, Exception innerException)
        : base(message, innerException) => ConstraintName = constraintName;

    /// <summary>Name of the violated constraint or unique index, when the database reports it.</summary>
    public string? ConstraintName { get; }

    public UniqueConstraintViolationException(string message) : base(message) { }

    public UniqueConstraintViolationException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>Thrown by <see cref="IUnitOfWork"/> when a row was modified by someone else after it was read.</summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException() { }

    public ConcurrencyConflictException(string message) : base(message) { }

    public ConcurrencyConflictException(string message, Exception innerException) : base(message, innerException) { }
}
