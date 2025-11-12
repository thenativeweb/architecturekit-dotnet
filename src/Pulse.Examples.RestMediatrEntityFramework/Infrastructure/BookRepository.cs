using Microsoft.EntityFrameworkCore;
using Pulse.Examples.RestMediatrEntityFramework.Application.Projections;
using Pulse.Projecting;

namespace Pulse.Examples.RestMediatrEntityFramework.Infrastructure;

public class BookRepository(
  ExampleDbContext dbContext
) : ICollectionProjectionDataStore<Book, Guid>
{
  public async Task<Book> GetById(
    Guid id,
    CancellationToken cancellationToken = default
  )
  {
    var projectionChange = await dbContext.Books
      .AsNoTracking()
      .SingleAsync(b => b.State.Id == id, cancellationToken);

    return projectionChange.State;
  }

  public async Task<ProjectionChange<Book>?> GetByIdIfExisting(
    Guid id,
    CancellationToken cancellationToken = default
  )
  {
    return await dbContext.Books
      .AsNoTracking()
      .SingleOrDefaultAsync(b => b.State.Id == id, cancellationToken);
  }

  public async Task Upsert(
    ProjectionChange<Book> change,
    CancellationToken cancellationToken = default
  )
  {
    dbContext.Books.Update(change);

    await dbContext.SaveChangesAsync(cancellationToken);
  }
}
