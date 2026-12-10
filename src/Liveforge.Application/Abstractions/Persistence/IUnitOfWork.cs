namespace Liveforge.Application.Abstractions.Persistence;

/// <summary>Commits every change tracked during the current use case in a single transaction.</summary>
public interface IUnitOfWork
{
    /// <exception cref="UniqueConstraintViolationException">A unique constraint (e.g. email) was violated.</exception>
    /// <exception cref="ConcurrencyConflictException">A row changed since it was read (optimistic concurrency).</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Forgets every loaded and pending change, so a use case can retry from fresh reads after a conflict.
    /// </summary>
    void DiscardChanges();
}
