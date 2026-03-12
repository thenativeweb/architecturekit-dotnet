using Microsoft.EntityFrameworkCore;
using Pulse.Examples.RestMediatrPostgres.Domain.ReadModel.Projections;
using Pulse.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;

namespace Pulse.Examples.RestMediatrPostgres.Infrastructure;

public class PostgreSqlDbContext : DbContext
{
    public DbSet<Book> Books { get; set; } = null!;

    public PostgreSqlDbContext(DbContextOptions<PostgreSqlDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        new BookTypeConfiguration().Configure(builder.Entity<Book>());
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Subject>().HaveConversion<SubjectConverter>();
    }
}
