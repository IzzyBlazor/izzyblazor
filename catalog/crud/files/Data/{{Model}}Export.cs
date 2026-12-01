#if (OverHttp)
using {{StoreNamespace}};

#endif
using IzzyBlazor;

namespace {{RootNamespace}}.Data;

/// <summary>
/// The {{ModelPluralLower}} as an Excel file, for the grid's Export, from izzy add crud: the rows the grid shows,
/// with its search, sort and columns, which it adds to the address.
/// </summary>
public static class {{Model}}Export
{
    public static IEndpointConventionBuilder Map(IEndpointRouteBuilder app)
    {
        var endpoint = app.MapGet("/{{ApiRoute}}/export.xlsx", (HttpContext context, I{{Model}}Store store) => Results.Stream(
            stream => store.ExportAsync(stream, context.Request.QueryString.Value, context.RequestAborted),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "{{FileName}}.xlsx"));
#if (HasViewPolicy)
        endpoint.RequireAuthorization("{{ViewPolicy}}");
#elif (Authorize)
        endpoint.RequireAuthorization();
#endif
        return endpoint;
    }

    /// <summary>
    /// The list's own search and filters in Export's address, when the page has them in a bar: q= and where=
    /// (a filter as <see cref="Filter.ToString"/> writes it; one that doesn't parse matches nothing).
    /// </summary>
    public static (string? Search, Filter? Filter) Bar(string? query)
    {
        var values = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(query);
        var search = values.TryGetValue("q", out var q) && q.ToString() is { Length: > 0 } text ? text : null;
        Filter? filter = values.TryGetValue("where", out var where) && where.ToString() is { Length: > 0 } written
            ? Filter.TryParse(written, out var parsed) ? parsed : Filter.Any()
            : null;
        return (search, filter);
    }
}
