namespace Liveforge.Application.Abstractions.Persistence;

/// <summary>Commits every change tracked during the current use case in a single transaction.</summary>
public interface IUnitOfWork
{
    /// <exception cref="UniqueConstraintViolationException">A unique constraint (e.g. email) was violated.</exception>
    /// <exception cref="ConcurrencyConflictException">A row changed since it was read (optimistic concurrency).</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
