using Liveforge.Application.Abstractions.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Liveforge.Infrastructure.Persistence;

/// <summary>Commits the DbContext and translates provider errors into persistence-agnostic exceptions.</summary>
internal sealed class EfUnitOfWork(LiveforgeDbContext dbContext) : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ConcurrencyConflictException("The row was modified after it was read.", exception);
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres)
        {
            throw new UniqueConstraintViolationException(
                $"Unique constraint '{postgres.ConstraintName}' violated.", postgres.ConstraintName, exception);
        }
    }

    public void DiscardChanges() => dbContext.ChangeTracker.Clear();
}
