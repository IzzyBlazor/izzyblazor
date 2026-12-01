using System.Data.Common;
using Dapper;
using IzzyBlazor;
using IzzyBlazor.Dapper;
#if (OverHttp)
using {{StoreNamespace}};
#endif
#each (Alias in Aliases)
using {{Alias.Name}} = {{Alias.Type}};
#endeach

namespace {{RootNamespace}}.Data;

/// <summary>
/// The {{ModelPluralLower}} in the {{TableName}} table on the {{Connection}} connection, read and written with Dapper,
/// from izzy add crud. Search, sort and paging run in the database: <see cref="SqlTable{TItem}"/> writes a grid's
/// request as SQL for SQLite, SQL Server and PostgreSQL. Each call opens a connection of its own from the pool.
/// </summary>
public sealed class Dapper{{Model}}Store([FromKeyedServices("{{Connection}}")] DbDataSource source) : I{{Model}}Store
{
{{DapperTables}}

    public async Task<int> CountAsync(string? search = null, Filter? filter = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        var query = Search(Table.On(connection), search);
        query = new DataRequest<{{ModelType}}> { Filter = filter }.ApplyFiltering(query, Fields);
        return await query.CountAsync(cancellationToken);
    }

    public async ValueTask<DataResult<{{ModelType}}>> FindAsync(DataRequest<{{ModelType}}> request, string? search)
    {
        await using var connection = await source.OpenConnectionAsync(request.CancellationToken);
        var query = Search(Table.On(connection), search);
        return await request.ToResultAsync(query, Fields, (q, ct) => q.CountAsync(ct), (q, ct) => q.ToListAsync(ct));
    }

    public async Task ExportAsync(Stream output, string? query, CancellationToken cancellationToken = default)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        // The bar's search and filters, then the grid's own filter, sort and columns, as the list shows them.
        var (search, filter) = {{Model}}Export.Bar(query);
        var rows = new DataRequest<{{ModelType}}> { Filter = filter }.ApplyFiltering(Search(Table.On(connection), search), Fields);
        await DataExport.WriteExcelAsync(output, rows, query, Fields, "{{ModelPlural}}", cancellationToken: cancellationToken);
    }

    public async Task<{{ModelType}}?> GetAsync({{KeyType}} id, CancellationToken cancellationToken = default)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        var rows = await Table.On(connection).Where(x => x.{{Key}} == id).Take(1).ToListAsync(cancellationToken);
        return rows.FirstOrDefault();
    }

    public async Task<bool> AddAsync({{ModelType}} item, CancellationToken cancellationToken = default)
    {
#if (KeyIsText)
        if (string.IsNullOrEmpty(item.{{Key}})) item.{{Key}} = Guid.NewGuid().ToString("N");
#endif
#if (KeyIsGuid)
        if (item.{{Key}} == Guid.Empty) item.{{Key}} = Guid.NewGuid();
#endif
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        try
        {
#if (HasInsertSetup)
{{InsertSetup}}
#endif
#if (KeyFromDatabase)
            // The new {{Key}} back from the database, which SQL Server gives by OUTPUT and the others by RETURNING.
            // SQL Server's OUTPUT goes INTO a table, which it allows on a table with triggers too.
            var sql = SqlDialects.Of(connection) == SqlDialect.SqlServer
                ? {{InsertRaw}}
                  DECLARE @inserted TABLE (k sql_variant);
                  INSERT INTO {{InsertTable}} ({{InsertColumns}})
                  OUTPUT INSERTED.{{InsertKeyColumn}} INTO @inserted
                  VALUES ({{InsertValues}});
                  SELECT k FROM @inserted;
                  {{Raw}}
                : {{InsertRaw}}
                  INSERT INTO {{InsertTable}} ({{InsertColumns}})
                  VALUES ({{InsertValues}})
                  RETURNING {{InsertKeyColumn}}
                  {{Raw}};
            item.{{Key}} = await connection.ExecuteScalarAsync<{{KeyType}}>(new CommandDefinition(sql, item, cancellationToken: cancellationToken));
#else
            await connection.ExecuteAsync(new CommandDefinition(
                {{InsertRaw}}
                INSERT INTO {{InsertTable}} ({{InsertColumns}})
                VALUES ({{InsertValues}})
                {{Raw}}, item, cancellationToken: cancellationToken));
#endif
            return true;
        }
        catch (DbException)
        {
            // Its key is taken (two people adding the same one at once), or the database refused a value.
            return false;
        }
    }

    public async Task UpdateAsync({{ModelType}} item, CancellationToken cancellationToken = default)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            {{Raw}}
            UPDATE {{SqlTable}} SET
{{UpdateSet}}
            WHERE {{KeyColumn}} = @{{Key}}
            {{Raw}}, item, cancellationToken: cancellationToken));
    }

    public async Task<bool> DeleteAsync({{KeyType}} id, CancellationToken cancellationToken = default)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        try
        {
            // None deleted is fine too: someone else deleted it first.
            await connection.ExecuteAsync(new CommandDefinition({{Raw}}DELETE FROM {{SqlTable}} WHERE {{KeyColumn}} = @id{{Raw}}, new { id }, cancellationToken: cancellationToken));
            return true;
        }
        catch (DbException)
        {
            // Other records point to it, and the database won't delete them with it.
            return false;
        }
    }

    // The list's search, which looks for the text in each searched field.
    private static IQueryable<{{ModelType}}> Search(IQueryable<{{ModelType}}> query, string? search)
    {
#if (HasSearch)
        if (!string.IsNullOrWhiteSpace(search))
        {
            // Lowercased on both sides, so case doesn't matter in any of the three databases.
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(x =>
{{DapperSearch}});
        }
#endif
        return query;
    }

{{StoreFields}}
#each (Ref in ModelReferences)

    public async Task<IReadOnlyList<KeyValuePair<{{Ref.KeyType}}, string>>> Find{{Ref.Name}}Async(string search, CancellationToken cancellationToken = default)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        var query = {{Ref.Name}}Table.On(connection);
#if (Ref.Searchable)
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(c => {{Ref.DisplayLower}}.Contains(term));
        }
#endif
        var rows = await query.OrderBy(c => c.{{Ref.DisplayField}}).Take(Choices).ToListAsync(cancellationToken);
        return [.. rows.Select(c => {{Ref.Choice}})];
    }

    public async Task<string?> {{Ref.Name}}NameAsync({{Ref.KeyType}} key, CancellationToken cancellationToken = default)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        var rows = await {{Ref.Name}}Table.On(connection).Where(c => c.{{Ref.TargetKey}} == key).Take(1).ToListAsync(cancellationToken);
        return rows.Select(c => {{Ref.DisplayOf}}).FirstOrDefault();
    }
#endeach
#each (Child in ModelChildren)

    public async Task<DataResult<{{Child.Type}}>> {{Child.Nav}}Async({{KeyType}} id, int take, CancellationToken cancellationToken = default)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        var query = {{Child.Nav}}Table.On(connection).Where(x => x.{{Child.Fk}} == id);
        return new(await query.{{Child.OrderBy}}(x => x.{{Child.Key}}).Take(take).ToListAsync(cancellationToken), await query.CountAsync(cancellationToken));
    }
#endeach
#if (HasModelReferences)

    // The most choices a picker lists at once: typing narrows them.
    private const int Choices = 20;
#endif
}
