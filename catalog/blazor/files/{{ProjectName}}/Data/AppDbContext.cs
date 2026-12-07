using Microsoft.EntityFrameworkCore;

namespace {{RootNamespace}}.Data;

// The app's database, registered in Program.cs. Give it a DbSet for each model it keeps, such as
// public DbSet<Product> Products => Set<Product>(); then make its tables with dotnet ef migrations add
// <Name> and dotnet izzy database update. izzy add crud --store Ef keeps a model's records here.
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
}
