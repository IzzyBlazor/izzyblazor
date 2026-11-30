using IzzyBlazor;
#if (OverHttp)
using {{StoreNamespace}};
#endif
using Microsoft.EntityFrameworkCore;
#each (Alias in Aliases)
using {{Alias.Name}} = {{Alias.Type}};
#endeach

namespace {{RootNamespace}}.Data;

/// <summary>
/// The {{ModelPluralLower}} in {{Context}}.{{Set}}, from izzy add crud. Search, sort and paging run in the
/// database, so a page of {{ModelPluralLower}} is one query and a count. Each call has a context of its own, so an
/// interactive page, whose services live as long as its circuit, never holds one open or reads stale rows.
/// </summary>
#if (HasFactory)
public sealed class Ef{{Model}}Store(IDbContextFactory<{{Context}}> factory) : I{{Model}}Store
#else
public sealed class Ef{{Model}}Store(IServiceScopeFactory scopes) : I{{Model}}Store
#endif
{
#if (HasModelStatus)
    public async Task<int> CountAsync(string? search = null, {{StatusType}}? status = null{{RefParams}}, CancellationToken cancellationToken = default)
#else
    public async Task<int> CountAsync(string? search = null{{RefParams}}, CancellationToken cancellationToken = default)
#endif
    {
#if (HasFactory)
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
#else
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<{{Context}}>();
#endif
#if (HasModelStatus)
        return await Filter(db.{{Set}}, search, status{{RefArgs}}).CountAsync(cancellationToken);
#else
        return await Filter(db.{{Set}}, search{{RefArgs}}).CountAsync(cancellationToken);
#endif
    }

#if (HasModelStatus)
    public async ValueTask<DataResult<{{ModelType}}>> FindAsync(DataRequest<{{ModelType}}> request, string? search, {{StatusType}}? status{{RefParams}})
#else
    public async ValueTask<DataResult<{{ModelType}}>> FindAsync(DataRequest<{{ModelType}}> request, string? search{{RefParams}})
#endif
    {
#if (HasFactory)
        await using var db = await factory.CreateDbContextAsync(request.CancellationToken);
#else
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<{{Context}}>();
#endif
#if (HasModelStatus)
        var query = Filter(db.{{Set}}.AsNoTracking(), search, status{{RefArgs}});
#else
        var query = Filter(db.{{Set}}.AsNoTracking(), search{{RefArgs}});
#endif
#each (Ref in ModelReferences)
        // The {{Ref.LabelLower}}, for its text in the list.
        query = query.Include(x => x.{{Ref.Nav}});
#endeach
#if (OverHttp)
        // A request that came through the API has no grid with it: its keys are read as the model's fields.
        return await request.ToResultAsync(query, DataFields.Of<{{ModelType}}>(), (q, ct) => q.CountAsync(ct), (q, ct) => q.ToListAsync(ct));
#else
        return await request.ToResultAsync(query, (q, ct) => q.CountAsync(ct), (q, ct) => q.ToListAsync(ct));
#endif
    }

    public async Task ExportAsync(Stream output, string? query, CancellationToken cancellationToken = default)
    {
#if (HasFactory)
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
#else
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<{{Context}}>();
#endif
        await DataExport.WriteExcelAsync(output, db.{{Set}}.AsNoTracking(), query, DataFields.Of<{{ModelType}}>(), "{{ModelPlural}}", cancellationToken: cancellationToken);
    }

    public async Task<{{ModelType}}?> GetAsync({{KeyType}} id, CancellationToken cancellationToken = default)
    {
#if (HasFactory)
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
#else
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<{{Context}}>();
#endif
#if (HasModelReferences)
        // With what it links to, for their text on its page.
        return await db.{{Set}}
#each (Ref in ModelReferences)
            .Include(x => x.{{Ref.Nav}})
#endeach
            .FirstOrDefaultAsync(x => x.{{Key}} == id, cancellationToken);
#else
        return await db.{{Set}}.FindAsync([id], cancellationToken);
#endif
    }

    public async Task<bool> AddAsync({{ModelType}} item, CancellationToken cancellationToken = default)
    {
#if (HasFactory)
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
#else
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<{{Context}}>();
#endif
#if (KeyIsText)
        if (string.IsNullOrEmpty(item.{{Key}})) item.{{Key}} = Guid.NewGuid().ToString("N");
#endif
#if (KeyIsGuid)
        if (item.{{Key}} == Guid.Empty) item.{{Key}} = Guid.NewGuid();
#endif
        db.{{Set}}.Add(item);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // Its key is taken (two people adding the same one at once), or the database refused a value.
            return false;
        }
    }

    public async Task UpdateAsync({{ModelType}} item, CancellationToken cancellationToken = default)
    {
#if (HasFactory)
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
#else
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<{{Context}}>();
#endif
#each (Ref in ModelReferences)
        // Saved by its {{Ref.Fk}} alone: the {{Ref.TargetSingular}} read with it isn't saved too, or put back in place of a new choice.
        item.{{Ref.Nav}} = null!;
#endeach
        db.{{Set}}.Update(item);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync({{KeyType}} id, CancellationToken cancellationToken = default)
    {
#if (HasFactory)
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
#else
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<{{Context}}>();
#endif
        if (await db.{{Set}}.FindAsync([id], cancellationToken) is not { } item) return true;
        db.{{Set}}.Remove(item);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone else deleted it first.
            return true;
        }
        catch (DbUpdateException)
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
            // LIKE, so case doesn't matter in SQLite or SQL Server; a % or _ typed is matched as written.
            var pattern = "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(x =>
#each (Field in SearchFields)
#if (Field.Last)
                EF.Functions.Like(x.{{Field.Name}}, pattern, "\\"));
#else
                EF.Functions.Like(x.{{Field.Name}}, pattern, "\\") ||
#endif
#endeach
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
#if (HasFactory)
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
#else
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<{{Context}}>();
#endif
        var query = db.{{Ref.Set}}.AsNoTracking();
#if (Ref.Searchable)
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(c => EF.Functions.Like(c.{{Ref.DisplayField}}, pattern, "\\"));
        }
#endif
        return await query.OrderBy(c => c.{{Ref.DisplayField}}).Take(Choices).Select(c => {{Ref.Choice}}).ToListAsync(cancellationToken);
    }

    public async Task<string?> {{Ref.Name}}NameAsync({{Ref.KeyType}} key, CancellationToken cancellationToken = default)
    {
#if (HasFactory)
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
#else
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<{{Context}}>();
#endif
        return await db.{{Ref.Set}}.AsNoTracking().Where(c => c.{{Ref.TargetKey}} == key).Select(c => {{Ref.DisplayOf}}).FirstOrDefaultAsync(cancellationToken);
    }
#endeach
#each (Child in ModelChildren)

    public async Task<DataResult<{{Child.Type}}>> {{Child.Nav}}Async({{KeyType}} id, int take, CancellationToken cancellationToken = default)
    {
#if (HasFactory)
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
#else
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<{{Context}}>();
#endif
        var query = db.{{Child.Set}}.AsNoTracking().Where(x => x.{{Child.Fk}} == id);
        return new(await query.{{Child.OrderBy}}(x => x.{{Child.Key}}).Take(take).ToListAsync(cancellationToken), await query.CountAsync(cancellationToken));
    }
#endeach
#if (HasModelReferences)

    // The most choices a picker lists at once: typing narrows them.
    private const int Choices = 20;
#endif
}
