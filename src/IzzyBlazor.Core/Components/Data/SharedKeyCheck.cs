using Microsoft.Extensions.Logging;

namespace IzzyBlazor;

/// <summary>
/// Warns in the log when two data views on a page keep their sort, page or edit under the same keys in
/// the address, so using one changes the other. One for each static page or circuit; the server package
/// registers it, with a logger in Development only.
/// </summary>
internal sealed class SharedKeyCheck(ILogger? logger)
{
    private readonly Dictionary<object, (string Name, IReadOnlyList<string> Keys, object? Rows)> _views = [];
    private readonly HashSet<string> _said = [];

    public bool On => logger is not null;

    /// <summary>A view on the page and the keys it uses. Views of the same rows share their keys on purpose: a table, and a list in its place on phones.</summary>
    public void Add(object view, string name, IReadOnlyList<string> keys, object? rows, string path)
    {
        lock (_views)
        {
            _views[view] = (name, keys, rows);
            foreach (var (other, (otherName, otherKeys, otherRows)) in _views)
            {
                if (ReferenceEquals(other, view) || Equals(rows, otherRows)) continue;
                var shared = keys.Intersect(otherKeys).Select(k => $"?{k}=").ToList();
                if (shared.Count == 0 || !_said.Add($"{path} {otherName} {name}")) continue;
                logger?.LogWarning(
                    "{First} and {Second} on {Path} both use {Keys} in the address, so using one changes the other. Give one of them a QueryPrefix, such as QueryPrefix=\"second-\".",
                    otherName, name, path, string.Join(", ", shared));
            }
        }
    }

    public void Remove(object view)
    {
        lock (_views) _views.Remove(view);
    }
}
