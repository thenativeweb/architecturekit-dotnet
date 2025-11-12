using Microsoft.EntityFrameworkCore;
using Pulse.Examples.RestMediatrEntityFramework.Application.Projections;
using Pulse.Projecting;

namespace Pulse.Examples.RestMediatrEntityFramework.Infrastructure;

public class ExampleDbContext : DbContext
{
  public DbSet<ProjectionChange<Book>> Books { get; set; }

  public ExampleDbContext(DbContextOptions<ExampleDbContext> options)
    : base(options)
  {
  }
}
