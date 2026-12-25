# IzzyBlazor.Dapper

Dapper for IzzyBlazor's grids. A `SqlTable<T>` names a query's columns, and `table.On(connection)` is an `IQueryable<T>` whose filters, search, sort and paging run as parameterized SQL, so a grid's request works the way it does over EF Core:

```csharp
await using var connection = await source.OpenConnectionAsync(request.CancellationToken);
return await request.ToResultAsync(Orders.On(connection), (q, ct) => q.CountAsync(ct), (q, ct) => q.ToListAsync(ct));
```

It supports SQLite, SQL Server and PostgreSQL, and reads which one from the connection. `AddSqlDataSource` registers a connection's `DbDataSource` by name and the type handlers SQLite needs for `Guid`, `DateTimeOffset` and `decimal`. A PostgreSQL connection runs in UTC unless its string sets `Timezone`, so a `DateTime` from a form is saved as UTC.

`izzy add crud <Model> --store dapper` creates a store that uses it. Docs: https://izzyblazor.com
