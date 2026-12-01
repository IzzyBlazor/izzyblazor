using IzzyBlazor;
#if (OverHttp)
using {{StoreNamespace}};
#endif
#each (Alias in Aliases)
using {{Alias.Name}} = {{Alias.Type}};
#endeach

namespace {{RootNamespace}}.Data;

/// <summary>
/// {{ModelPlural}} kept in memory, from izzy add crud: one list for the whole app, empty when it starts and gone
/// when it stops. For trying the pages out; for real use, add a DbSet&lt;{{Model}}&gt; to your DbContext and
/// run izzy add crud {{Model}} --store ef --overwrite.
/// </summary>
public sealed class Memory{{Model}}Store : I{{Model}}Store
{
    private readonly List<{{ModelType}}> _items = [];
    private readonly Lock _lock = new();

    public Task<int> CountAsync(string? search = null, Filter? filter = null, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var found = Search(search).AsQueryable();
            found = new DataRequest<{{ModelType}}> { Filter = filter }.ApplyFiltering(found, Fields);
            return Task.FromResult(found.Count());
        }
    }

    public ValueTask<DataResult<{{ModelType}}>> FindAsync(DataRequest<{{ModelType}}> request, string? search)
    {
        lock (_lock) return ValueTask.FromResult(request.ToResult(Search(search).ToList().AsQueryable(), Fields));
    }

    public Task ExportAsync(Stream output, string? query, CancellationToken cancellationToken = default)
    {
        // The bar's search and filters, then the grid's own filter, sort and columns, as the list shows them.
        var (search, filter) = {{Model}}Export.Bar(query);
        List<{{ModelType}}> rows;
        lock (_lock) rows = [.. Search(search)];
        return DataExport.WriteExcelAsync(output, new DataRequest<{{ModelType}}> { Filter = filter }.ApplyFiltering(rows.AsQueryable(), Fields), query, Fields, "{{ModelPlural}}", cancellationToken: cancellationToken);
    }

    public Task<{{ModelType}}?> GetAsync({{KeyType}} id, CancellationToken cancellationToken = default)
    {
        lock (_lock) return Task.FromResult(_items.FirstOrDefault(x => x.{{Key}} == id));
    }

    public Task<bool> AddAsync({{ModelType}} item, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
#if (KeyIsGuid)
            if (item.{{Key}} == Guid.Empty) item.{{Key}} = Guid.NewGuid();
#elif (KeyInput)
            if (_items.Any(x => x.{{Key}} == item.{{Key}})) return Task.FromResult(false);
#elif (KeyIsText)
            if (string.IsNullOrEmpty(item.{{Key}})) item.{{Key}} = Guid.NewGuid().ToString("N");
#else
            item.{{Key}} = _items.Count == 0 ? 1 : _items.Max(x => x.{{Key}}) + 1;
#endif
            _items.Add(item);
        }
        return Task.FromResult(true);
    }

    // The pages change the {{ModelSingularLower}} GetAsync gave them, which is the one in the list.
    public Task UpdateAsync({{ModelType}} item, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<bool> DeleteAsync({{KeyType}} id, CancellationToken cancellationToken = default)
    {
        lock (_lock) _items.RemoveAll(x => x.{{Key}} == id);
        return Task.FromResult(true);
    }

    // The list's search, which looks for the text in each searched field.
    private IEnumerable<{{ModelType}}> Search(string? search)
    {
        IEnumerable<{{ModelType}}> found = _items;
#if (HasSearch)
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            found = found.Where(x =>
#each (Field in SearchFields)
#if (Field.Last)
                (x.{{Field.Name}}?.Contains(text, StringComparison.CurrentCultureIgnoreCase) ?? false));
#else
                (x.{{Field.Name}}?.Contains(text, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
#endif
#endeach
        }
#endif
        return found;
    }

{{StoreFields}}
}
