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

#if (HasModelStatus)
    public async Task<int> CountAsync(string? search = null, {{StatusType}}? status = null{{RefParams}}, CancellationToken cancellationToken = default)
#else
    public async Task<int> CountAsync(string? search = null{{RefParams}}, CancellationToken cancellationToken = default)
#endif
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
#if (HasModelStatus)
        return await Filter(Table.On(connection), search, status{{RefArgs}}).CountAsync(cancellationToken);
#else
        return await Filter(Table.On(connection), search{{RefArgs}}).CountAsync(cancellationToken);
#endif
    }

#if (HasModelStatus)
    public async ValueTask<DataResult<{{ModelType}}>> FindAsync(DataRequest<{{ModelType}}> request, string? search, {{StatusType}}? status{{RefParams}})
#else
    public async ValueTask<DataResult<{{ModelType}}>> FindAsync(DataRequest<{{ModelType}}> request, string? search{{RefParams}})
#endif
    {
        await using var connection = await source.OpenConnectionAsync(request.CancellationToken);
#if (HasModelStatus)
        var query = Filter(Table.On(connection), search, status{{RefArgs}});
#else
        var query = Filter(Table.On(connection), search{{RefArgs}});
#endif
#if (OverHttp)
        // A request that came through the API has no grid with it: its keys are read as the model's fields.
        return await request.ToResultAsync(query, DataFields.Of<{{ModelType}}>(), (q, ct) => q.CountAsync(ct), (q, ct) => q.ToListAsync(ct));
#else
        return await request.ToResultAsync(query, (q, ct) => q.CountAsync(ct), (q, ct) => q.ToListAsync(ct));
#endif
    }

    public async Task ExportAsync(Stream output, string? query, CancellationToken cancellationToken = default)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await DataExport.WriteExcelAsync(output, Table.On(connection), query, DataFields.Of<{{ModelType}}>(), "{{ModelPlural}}", cancellationToken: cancellationToken);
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

#if (HasModelStatus)
    private static IQueryable<{{ModelType}}> Filter(IQueryable<{{ModelType}}> query, string? search, {{StatusType}}? status{{RefFilterParams}})
#else
    private static IQueryable<{{ModelType}}> Filter(IQueryable<{{ModelType}}> query, string? search{{RefFilterParams}})
#endif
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
#if (HasModelStatus)
        if (status is { } wanted) query = query.Where(x => x.{{StatusField}} == wanted);
#endif
#each (Ref in ModelReferences)
        if ({{Ref.FkCamel}} is { } {{Ref.Camel}}Key) query = query.Where(x => x.{{Ref.Fk}} == {{Ref.Camel}}Key);
#endeach
        return query;
    }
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
