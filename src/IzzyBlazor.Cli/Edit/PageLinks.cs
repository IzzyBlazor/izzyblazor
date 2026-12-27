using System.Text;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IzzyBlazor.Cli;

/// <summary>
/// The links to the app's pages written as text (izzy routes &lt;address&gt;, izzy set &lt;file&gt; --route): every string in its
/// .razor and .cs files that is an address, with the page it opens. A string is read whole, with what's put into it
/// (<c>$"deals/{id}"</c>) standing for one part of the address. A link is sure when it's where an address goes (Href,
/// NavigateTo) or can only be one (<c>deals/{id}</c>, <c>/deals</c>); an address put together in code, compared or handed
/// to a method izzy doesn't know is listed as one it isn't sure of, and never changed.
/// </summary>
static class PageLinks
{
    /// <summary>One of a page's addresses, as its @page line has it, with no slash at the ends.</summary>
    /// <param name="Path">The page's file.</param>
    /// <param name="Route">The address: <c>deals/{Id:int}</c>, empty for the home page.</param>
    public sealed record Address(string Path, string Route);

    /// <summary>A place that opens a page, or may.</summary>
    /// <param name="Path">The file it's in.</param>
    /// <param name="Offset">Where the string's text starts, inside its quotes.</param>
    /// <param name="Text">The string as written.</param>
    /// <param name="To">The page's address it opens.</param>
    /// <param name="Reason">Why izzy isn't sure of it; null when it is.</param>
    public sealed record Link(string Path, int Offset, string Text, Address To, string? Reason)
    {
        /// <summary>Where the address starts and ends in the file: past a first slash, before a query.</summary>
        internal (int Start, int End) Span { get; init; }

        /// <summary>What the text has for each part of the page's address, as written.</summary>
        internal IReadOnlyList<string> Parts { get; init; } = [];
    }

    /// <summary>What a string is in: how sure izzy is that it's an address.</summary>
    enum Place
    {
        /// <summary>Where only an address goes: an Href, NavigateTo.</summary>
        Address,
        /// <summary>A variable or property called Href, Url and the like: its empty text is no address yet, where an empty Href is the home page.</summary>
        Named,
        /// <summary>A value that has an address's shape: a menu item's, $"deals/{id}" returned.</summary>
        Value,
        /// <summary>A value that may be for something else.</summary>
        Loose,
        /// <summary>One whose name says it can lead to a page (Page = "deals"), or an API's address (BaseUrl).</summary>
        Maybe,
        Call, Compared,
        /// <summary>A string inside another, or added to one.</summary>
        Built,
        /// <summary>Never a page's.</summary>
        Endpoint,
    }

    // A string's text: each character with where it is in the file. What's put into it is one Hole, which spans its source.
    // Shown is the whole expression of one joined with +. Word: one word alone may be an address here.
    sealed record Written(int Start, string Text, List<(char Char, int At, int End)> Characters, Place Place, string? Name, bool Word = false, string? Shown = null);

    const char Hole = '\uFFFC';

    static string Trimmed(string route) => route.Trim().Trim('/');

    static string[] Split(string route) => route.Length == 0 ? [] : route.Split('/');

    static bool IsParameter(string part) => part.StartsWith('{');

    /// <summary>Every address of the app's pages.</summary>
    public static List<Address> Addresses(IEnumerable<AppRoutes.Page> pages) =>
        [.. pages.SelectMany(p => p.Routes.Select(r => new Address(p.Path, Trimmed(r))))];

    /// <summary>The links to every page, by file and place.</summary>
    public static List<Link> Read(ProjectInfo project, IReadOnlyList<Address> addresses)
    {
        var links = new List<Link>();
        // Only the files that can have one: a string that opens a page has its address's first word, or is empty or a slash (home).
        foreach (var path in ReleaseChanges.Files(project.Directory!))
        {
            var razor = path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase);
            if (!razor && !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(path, @"(^|/)Migrations/")) continue;
            if (project.ReadFile(path) is not { Length: > 0 } text) continue;
            foreach (var written in (razor ? Razor(text) : Code(text, 0, text.Length, 0, CSharpSyntaxTree.ParseText(text).GetRoot(), null)).OrderBy(w => w.Start))
                links.AddRange(Find(path, written, text, addresses));
        }
        return links;
    }

    // ---------------------------------------------------------------- Which page a string opens

    // The site's own address put before a page's: appUrl, Navigation.BaseUri, app.TrimEnd('/').
    static readonly Regex SiteAddress = new(@"(?:Url|Uri|Host|Origin|Domain)\b|\bapp\b", RegexOptions.IgnoreCase);
    static readonly Regex OwnAddress = new(@"\b_?app\b|(?:App|Site|Public)_?Ur[il]\b|\bBaseUri\b", RegexOptions.IgnoreCase);
    // A file in wwwroot, not a page whose address takes any word.
    static readonly Regex FileName = new(@"\.(?:png|jpe?g|gif|webp|avif|svg|ico|css|js|mjs|json|xml|txt|csv|pdf|zip|docx?|xlsx?|mp[34]|webm|woff2?|webmanifest)$", RegexOptions.IgnoreCase);

    static IEnumerable<Link> Find(string path, Written written, string source, IReadOnlyList<Address> addresses)
    {
        if (written.Place == Place.Endpoint) return [];
        var text = written.Text;
        var end = text.IndexOfAny(['?', '#']) is var query and >= 0 ? query : text.Length;
        var start = text.StartsWith("~/", StringComparison.Ordinal) ? 2 : text.StartsWith('/') ? 1 : 0;
        // $"{appUrl}/deals/{id}", as an email has it: the page's address after the site's.
        var first = text.StartsWith(Hole) ? source[written.Characters[0].At..written.Characters[0].End] : null;
        if (first is not null && SiteAddress.IsMatch(first)) start = text.Length > 1 && text[1] == '/' ? 2 : 1;
        if (text.StartsWith("//", StringComparison.Ordinal) || start > end) return [];
        var rooted = start > 0;
        var closed = end > start && text[end - 1] == '/';
        if (closed) end--;
        var address = text[start..end];
        // Another site's, mail, a file's path in Windows' form, or words.
        if (address.Contains(':') || address.Any(c => char.IsWhiteSpace(c) || c is '\\' or '<' or '"')) return [];
        // Home: an empty address where one goes. A query or fragment alone is the page it's on.
        if (address.Length == 0 && !(written.Place == Place.Address && text.Length == 0 || rooted && first is null && (written.Place is (Place.Address or Place.Named) || written.Word && written.Place == Place.Value))) return [];

        int At(int index) => index < written.Characters.Count ? written.Characters[index].At : written.Characters.Count > 0 ? written.Characters[^1].End : written.Start;
        string Source(int from, int to) => from == to ? "" : source[written.Characters[from].At..written.Characters[to - 1].End];
        Link Made(Address to, string? reason, IReadOnlyList<string> parts) =>
            new(path, written.Start, written.Shown ?? (text.Length == 0 ? "" : Source(0, text.Length)), to, reason) { Span = (At(start), end > start ? written.Characters[end - 1].End : At(start)), Parts = parts };

        var parts = Split(address);
        var spans = new List<string>();
        for (int i = 0, at = start; i < parts.Length; at += parts[i].Length + 1, i++) spans.Add(Source(at, at + parts[i].Length));

        var matches = addresses.Select(a => (Address: a, Rank: Rank(Split(a.Route), parts))).Where(m => m.Rank is not null).OrderByDescending(m => m.Rank, StringComparer.Ordinal).ToList();
        if (matches.Count > 0)
        {
            var best = matches[0].Address;
            var isPlace = written.Place is Place.Address or Place.Named;
            // A page whose address starts with a parameter ({Slug}) fits any words, so only a place for an address says it's a link.
            if (!isPlace && Split(best.Route) is [var word, ..] && IsParameter(word)) return [];
            if (Split(best.Route) is [.., var last] && IsParameter(last) && FileName.IsMatch(address)) return [];
            // Title="Orders/5": words, where an address has the page's own letters.
            if (!isPlace && Split(best.Route).Zip(parts).Any(p => !IsParameter(p.First) && p.First != p.Second)) return [];
            var several = parts.Length >= 2 || rooted;
            // Two pages this could open (deals/{Id:int} and deals/{Name}, by a value izzy can't read).
            if (matches.Count > 1 && matches[1].Rank == matches[0].Rank && address.Contains(Hole))
                return [Made(best, $"opens /{best.Route} or /{matches[1].Address.Route}, by a value izzy can't read", spans)];
            // What makes a place that would be sure not so.
            string? but = null;
            for (var i = start + 1; i < end && written.Shown is not null; i++)
                if (written.Characters[i].At != written.Characters[i - 1].End) but = "put together in code";
            if (Enumerable.Range(start, end - start).Any(i => text[i] == Hole && Regex.IsMatch(source[written.Characters[i].At..written.Characters[i].End], @"""[^""]*/")))
                but = "has more of the address put in by code";
            if (first is not null && rooted && !OwnAddress.IsMatch(first)) but = $"starts with {first}, which may be another site's address";
            var why = written.Name is { } given ? $"the value of {given}, which may not be for a link" : "a value that may not be for a link";
            Link? link = written.Place switch
            {
                Place.Address or Place.Named => Made(best, but, spans),
                Place.Value when several => Made(best, but, spans),
                Place.Maybe => Made(best, why, spans),
                Place.Value or Place.Loose when several || written.Word => Made(best, but ?? why, spans),
                Place.Call when several || written.Word => Made(best, $"passed to {written.Name}, which may not be for a link", spans),
                Place.Compared when several || written.Word => Made(best, written.Name == "StartsWith" ? "compared with the start of an address" : "compared with an address", spans),
                Place.Built when several || closed => Made(best, "part of an address put together in code", spans),
                _ => null,
            };
            return link is null ? [] : [link];
        }
        // $"deals{query}": an address with something izzy can't read right after it.
        if (parts.Length > 0 && address.EndsWith(Hole) && parts[^1].Length > 1 && (written.Place is Place.Address or Place.Named or Place.Maybe || rooted || written.Word))
        {
            var before = address.TrimEnd(Hole);
            if (addresses.Where(a => Rank(Split(a.Route), Split(before)) is not null).OrderByDescending(a => Rank(Split(a.Route), Split(before)), StringComparer.Ordinal).FirstOrDefault() is { } to)
                return [Made(to, "something put after the address in code", spans)];
        }
        // $"{list}/import/{id}": every page whose address ends so.
        if (first is not null && start == 0 && parts.Length > 1 && parts[0].Length == 1 && !Open(parts[1]) && written.Place is Place.Address or Place.Named or Place.Value)
        {
            var tail = parts[1..];
            return addresses.Where(a => Split(a.Route) is var route && route.Length >= tail.Length && !IsParameter(route[^tail.Length]) && Rank(route[^tail.Length..], tail) is not null)
                .Select(a => Made(a, $"starts with {first}, which izzy can't read", spans));
        }
        return [];
    }

    // How well an address fits a page's, or null: a letter for each part, a word over a typed parameter over a plain one
    // over one that takes the rest, so the best sorts last, as the router picks.
    static string? Rank(string[] route, string[] parts)
    {
        var rank = new StringBuilder();
        for (var i = 0; i < route.Length; i++)
        {
            var part = route[i];
            if (part.StartsWith("{*", StringComparison.Ordinal)) return rank.Append('1').ToString();
            if (i >= parts.Length)
            {
                if (IsParameter(part) && part.EndsWith("?}", StringComparison.Ordinal)) { rank.Append('0'); continue; }
                return null;
            }
            if (IsParameter(part))
            {
                var constraints = part.Trim('{', '}').TrimEnd('?').Split(':').Skip(1).ToList();
                // $"export{x}" isn't a number, whatever x is.
                var known = Open(parts[i]) ? parts[i].Replace(Hole.ToString(), "").Trim('{', '}') is { Length: > 0 } rest && parts[i].Contains(Hole) && !rest.Contains('{') ? rest : null : parts[i];
                if (known is not null && !constraints.All(c => Fits(c, known) || Open(parts[i]) && c is not ("int" or "long"))) return null;
                rank.Append(constraints.Count > 0 ? '3' : '2');
            }
            else if (part.Equals(parts[i], StringComparison.OrdinalIgnoreCase)) rank.Append('4');
            else return null;
        }
        return parts.Length > route.Length ? null : rank.ToString();
    }

    // A part with a value put into it: by $"…", or a place for one (deals/{id}, deals/{0}).
    static bool Open(string part) => part.Contains(Hole) || Regex.IsMatch(part, @"^\{\w+\}$");

    static bool Fits(string constraint, string value) => constraint.ToLowerInvariant() switch
    {
        "int" or "long" => long.TryParse(value, out _),
        "guid" => Guid.TryParse(value, out _),
        "bool" => bool.TryParse(value, out _),
        "decimal" or "double" or "float" => double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out _),
        "datetime" => DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out _),
        "nonfile" => !value.Contains('.'),
        _ => true,
    };

    // ---------------------------------------------------------------- Moving a page

    /// <summary>
    /// The address as it reads at <paramref name="to"/>, for a link to a page at <paramref name="from"/>: the parts of the new
    /// address, with what the link has for each parameter. Null when the link leaves out a part the new one needs.
    /// </summary>
    public static string? Moved(Link link, string from, string to)
    {
        var given = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var old = Split(from);
        for (var i = 0; i < old.Length; i++)
            if (IsParameter(old[i]) && i < link.Parts.Count)
                given[NameOf(old[i])] = old[i].StartsWith("{*", StringComparison.Ordinal) ? string.Join('/', link.Parts.Skip(i)) : link.Parts[i];
        var parts = new List<string>();
        var ended = false;
        foreach (var part in Split(to))
        {
            var written = IsParameter(part) ? given.GetValueOrDefault(NameOf(part)) : part;
            if (written is null) { ended = true; continue; }
            // deals/{id}{query}: what follows the value goes at the end, so it can only stay there.
            if (ended || written.Contains("}{", StringComparison.Ordinal) && part != Split(to)[^1]) return null;
            parts.Add(written);
        }
        return string.Join('/', parts);
    }

    /// <summary>A parameter's name: Id of <c>{Id:int?}</c>.</summary>
    public static string NameOf(string part) => Regex.Match(part, @"\w+").Value;

    /// <summary>
    /// Where a page under <paramref name="from"/> goes when that address moves to <paramref name="to"/>
    /// (<c>deals/{Id:int}</c> with deals), or null when it isn't under it.
    /// </summary>
    public static string? Under(string route, string from, string to)
    {
        var (own, old) = (Split(route), Split(from));
        // Every page is under the home page's address, and none moves with it.
        if (old.Length == 0 || own.Length <= old.Length) return null;
        var given = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < old.Length; i++)
        {
            if (IsParameter(old[i]) != IsParameter(own[i])) return null;
            if (IsParameter(old[i])) given[NameOf(old[i])] = own[i];
            else if (!old[i].Equals(own[i], StringComparison.OrdinalIgnoreCase)) return null;
        }
        return string.Join('/', Split(to).Select(p => IsParameter(p) ? given.GetValueOrDefault(NameOf(p), p) : p).Concat(own.Skip(old.Length)));
    }

    // ---------------------------------------------------------------- The strings of a .razor file

    static readonly Regex AddressAttribute = new(@"(?:Href|Url|Uri)$|^(?:href|action|formaction)$");
    // Words, names and files: never a page's address.
    static readonly Regex WordsAttribute = new(@"^@|(?:Title|Text|Label|Description|Placeholder|Value|Name|Hint|Class|Style|Key|Icon|Src|Id|Alt)$|^(?:src|srcset|poster|data|type|for|rel|style|download)", RegexOptions.IgnoreCase);
    static readonly Regex Directive = new(@"^[ \t]*@(?:page|using|namespace|inherits|implements|inject|layout|typeparam|attribute|rendermode|addTagHelper)\b.*$", RegexOptions.Multiline);

    static readonly Regex Keyword = new(@"^(?:if|for|foreach|while|switch|using|lock|try|do)\b");
    static readonly Regex Statement = new(@"^(?:(?:if|else|for|foreach|while|switch|case|return|var|await|using|lock|try|do|string|const)\b|[\w.?!<>]+\s*\(|[\w.]+\s*\+?=[^=])");

    static int EndOf(string text, int line) => line < text.Length && text.IndexOf('\n', line) is var end and >= 0 ? end : text.Length;

    static IEnumerable<Written> Razor(string text)
    {
        var found = new List<Written>();
        var read = new List<(int Start, int End)>(RazorPage.Comments(text));
        foreach (var (start, open, close) in RazorPage.CodeBlocks(text))
        {
            found.AddRange(CodeIn(text, open + 1, close, "class _ {", null));
            read.Add((start, close + 1));
        }
        foreach (var tag in RazorPage.Tags(text))
        {
            read.Add((tag.Start, tag.End));
            // The site's own root and its files.
            if (tag.Name is "base" or "link") continue;
            foreach (var a in tag.Attributes.Where(a => a.HasValue)) found.AddRange(Attribute(text, a));
        }
        // C# between the tags, with what has been read blanked out: each @value, then the statements of an @{ } or an @if.
        var rest = text.ToCharArray();
        void Blank(int start, int end)
        {
            for (var i = start; i < Math.Min(end, rest.Length); i++) if (rest[i] is not ('\n' or '\r')) rest[i] = ' ';
        }
        foreach (var (start, end) in read) Blank(start, end);
        foreach (Match directive in Directive.Matches(new string(rest))) Blank(directive.Index, directive.Index + directive.Length);
        var code = new string(rest);
        for (var i = code.IndexOf('@'); i >= 0 && i < code.Length; i = code.IndexOf('@', i + 1))
        {
            if (Keyword.IsMatch(code.AsSpan(i + 1, Math.Min(12, code.Length - i - 1))) || RazorPage.ExpressionEnd(code, i) is var end && end <= i) continue;
            found.AddRange(CodeIn(code, i + 1, end, "class _ { object _ = ", null));
            Blank(i, end);
            i = end - 1;
        }
        for (var i = code.IndexOf("@{", StringComparison.Ordinal); i >= 0; i = code.IndexOf("@{", i + 2, StringComparison.Ordinal))
        {
            if (RazorPage.MatchBracket(code, i + 1) is not (> 0 and var close)) continue;
            found.AddRange(CodeIn(new string(rest), i + 2, close, "class _ { void _() {", null));
            Blank(i, close + 1);
        }
        code = new string(rest);
        for (var line = 0; line < code.Length;)
        {
            var end = EndOf(code, line);
            var from = line;
            while (from < end && (char.IsWhiteSpace(code[from]) || code[from] is '@' or '{' or '}')) from++;
            // A line of C#, not of words on the page; with the lines a call in it goes on to.
            if (from < end && Statement.IsMatch(code[from..end]))
            {
                for (var more = 0; more < 40 && end < code.Length && code.AsSpan(from, end - from).Count('(') > code.AsSpan(from, end - from).Count(')'); more++) end = EndOf(code, end + 1);
                if (code[from..end].TrimEnd() is { Length: > 0 } statement && statement[^1] is ';' or '{' or '}' or ')' or ':')
                    found.AddRange(CodeIn(code, from, end, statement.StartsWith("case ", StringComparison.Ordinal) ? "class _ { void _() { switch (_) {" : "class _ { void _() {", null));
                else end = EndOf(code, line);
            }
            line = end + 1;
        }
        return found.GroupBy(w => w.Start).Select(g => g.First());
    }

    // An attribute's: text with an @value in it, or C#, whose strings are at the attribute when they are its value.
    static IEnumerable<Written> Attribute(string text, RazorAttribute attribute)
    {
        var (start, end) = (attribute.ValueStart, attribute.ValueStart + attribute.ValueLength);
        var isAddress = AddressAttribute.IsMatch(attribute.Name);
        if (start < end && text[start] == '@' && RazorPage.ExpressionEnd(text, start) == end)
            return CodeIn(text, start + 1, end, "class _ { object _ = ", attribute.Name);
        // An event's or a directive's value is C#, and so is one with quotes inside its own.
        if (attribute.Name.StartsWith('@') || attribute.Quote == '\'' && text.AsSpan(start, end - start).Contains('"'))
            return CodeIn(text, start, end, "class _ { object _ = ", attribute.Name);
        var characters = new List<(char, int, int)>();
        var inside = new List<Written>();
        for (var i = start; i < end; i++)
        {
            if (text[i] == '@' && RazorPage.ExpressionEnd(text, i) is var close && close > i)
            {
                characters.Add((Hole, i, close));
                inside.AddRange(CodeIn(text, i + 1, close, "class _ { object _ = ", null).Select(w => w with { Place = Place.Built }));
                i = close - 1;
            }
            else characters.Add((text[i], i, i + 1));
        }
        // An action that is empty posts to the page it's on.
        if (characters.Count == 0 && attribute.Name != "Href" && attribute.Name != "href") return inside;
        inside.Add(new Written(start, string.Concat(characters.Select(c => c.Item1)), characters, isAddress ? Place.Address : WordsAttribute.IsMatch(attribute.Name) ? Place.Endpoint : Place.Loose, attribute.Name));
        return inside;
    }

    static IEnumerable<Written> CodeIn(string text, int start, int end, string before, string? attribute)
    {
        if (start >= end || text.IndexOf('"', start, end - start) < 0) return [];
        var after = before.Contains("object _", StringComparison.Ordinal) ? "; }" : before.Contains("void", StringComparison.Ordinal) ? "\n} }" : "\n}";
        return Code(text, start, end, before.Length, CSharpSyntaxTree.ParseText(before + text[start..end] + after).GetRoot(), attribute);
    }

    // ---------------------------------------------------------------- The strings of C#

    // The code is text from start to end, parsed with a wrapper of the given length before it.
    static IEnumerable<Written> Code(string text, int start, int end, int wrapper, SyntaxNode root, string? attribute)
    {
        int At(int position) => position - wrapper + start;
        foreach (var node in root.DescendantNodes())
        {
            var characters = new List<(char, int, int)>();
            string? shown = null;
            int first;
            if (node is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } add && !Joins(add.Parent))
            {
                // "deals/" + id: read as one, each part that isn't a string standing for what it puts in.
                var operands = Operands(add).ToList();
                if (operands[0] is not (LiteralExpressionSyntax or InterpolatedStringExpressionSyntax)) continue;
                foreach (var operand in operands)
                    if (Characters(operand) is { } own) characters.AddRange(own);
                    else characters.Add((Hole, At(operand.SpanStart), At(operand.Span.End)));
                (first, var last) = (At(add.SpanStart), At(add.Span.End));
                if (characters.Count == 0 || first < start || last > end) continue;
                shown = text[first..last];
            }
            else if (node is LiteralExpressionSyntax or InterpolatedStringExpressionSyntax)
            {
                // The strings of a sum are read with it.
                if (Joins(node.Parent) && Operands((ExpressionSyntax)Outermost(node)).First() is LiteralExpressionSyntax or InterpolatedStringExpressionSyntax) continue;
                if (Characters((ExpressionSyntax)node) is not { } own) continue;
                characters = own;
                first = node is InterpolatedStringExpressionSyntax i ? At(i.StringStartToken.Span.End) : At(node.SpanStart) + ((LiteralExpressionSyntax)node).Token.Text.IndexOf('"') + 1;
            }
            else continue;
            var (place, name, word) = PlaceOf((ExpressionSyntax)node, attribute);
            yield return new Written(first, string.Concat(characters.Select(c => c.Item1)), characters, place, name, word, shown);
        }

        static bool Joins(SyntaxNode? parent) => parent is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression };
        static SyntaxNode Outermost(SyntaxNode node)
        {
            while (Joins(node.Parent)) node = node.Parent!;
            return node;
        }
        static IEnumerable<ExpressionSyntax> Operands(ExpressionSyntax e) => e is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } sum ? Operands(sum.Left).Concat(Operands(sum.Right)) : [e];

        // A string's characters, or null when it isn't one izzy reads.
        List<(char, int, int)>? Characters(ExpressionSyntax node)
        {
            var characters = new List<(char, int, int)>();
            if (node is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } literal)
            {
                var token = literal.Token.Text;
                if (token.StartsWith("\"\"\"", StringComparison.Ordinal) || token.Length < 2 || !token.EndsWith('"')) return null;
                var first = At(literal.SpanStart) + token.IndexOf('"') + 1;
                var last = At(literal.Span.End) - 1;
                if (first < start || last > end) return null;
                if (IsPattern(literal))
                {
                    // ^/deals/(\d+)$: each group or class is a value.
                    foreach (Match m in Regex.Matches(text[first..last], @"\((?:[^()]|\([^()]*\))*\)[+*?]?|\[[^\]]*\][+*?]?|\\{1,2}[dwDWsS][+*?]?|\\{1,2}(?<c>.)|(?<c>[^$^])"))
                        characters.Add((m.Groups["c"].Success ? m.Groups["c"].Value[0] : Hole, first + m.Index, first + m.Index + m.Length));
                    return characters;
                }
                // Escapes aren't in an address.
                if (token.Contains('\\')) return null;
                for (var i = first; i < last; i++) characters.Add((text[i], i, i + 1));
                return characters;
            }
            if (node is not InterpolatedStringExpressionSyntax interpolated) return null;
            if (At(interpolated.StringStartToken.Span.End) < start || At(interpolated.Span.End) > end || interpolated.StringStartToken.Text.Contains("\"\"\"", StringComparison.Ordinal)) return null;
            foreach (var content in interpolated.Contents)
                if (content is InterpolationSyntax) characters.Add((Hole, At(content.SpanStart), At(content.Span.End)));
                else for (var i = At(content.SpanStart); i < At(content.Span.End); i++) characters.Add((text[i], i, i + 1));
            return characters.Any(c => c.Item1 == '\\') ? null : characters;
        }
    }

    // A pattern given to Regex, or [GeneratedRegex].
    static bool IsPattern(LiteralExpressionSyntax literal) => literal.Parent switch
    {
        ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: var on } } } => on.ToString().EndsWith("Regex", StringComparison.Ordinal),
        ArgumentSyntax { Parent.Parent: ObjectCreationExpressionSyntax made } => made.Type.ToString().EndsWith("Regex", StringComparison.Ordinal),
        AttributeArgumentSyntax { Parent.Parent: AttributeSyntax a } => a.Name.ToString().EndsWith("GeneratedRegex", StringComparison.Ordinal),
        _ => false,
    };

    static readonly HashSet<string> Opens = ["NavigateTo", "GetUriWithQueryParameters", "GetUriWithQueryParameter", "ToAbsoluteUri"];
    static readonly HashSet<string> Compares = ["StartsWith", "EndsWith", "Contains", "Equals", "IndexOf", "StartsWithSegments", "IsMatch"];

    static readonly Regex Goes = new(@"^(?:Go|Nav|Open|Link|View|Visit|Href|Url|To[A-Z]|Back)|(?:Link|Href|Url|Page)$");
    static readonly Regex HoldsPath = new(@"path|ur[il]|route|href|relative|address|\bpage", RegexOptions.IgnoreCase);

    // What a value's name says: LoginPath and ReturnUrl are an address; an ApiUrl or a FilePath is another kind, and a
    // cookie's Path isn't a link. What's left is sure only when a value is put into it, as nobody writes "deals/{id}" for a word.
    static (Place, string?, bool) ByName(string? name, bool filled)
    {
        if (name is null) return (filled ? Place.Value : Place.Loose, null, false);
        if (Regex.IsMatch(name, @"(?:File|Folder|Directory|Blob|Storage|Cache|Topic|Queue|Bucket|Key)", RegexOptions.IgnoreCase) || name == "Path") return (Place.Loose, name, false);
        if (Regex.IsMatch(name, @"(?:Href|Url|Uri|Route|Link|Address|Path)$", RegexOptions.IgnoreCase))
            return (Regex.IsMatch(name, @"(?:Api|Base|Endpoint|Client|Service|Image|Cdn)", RegexOptions.IgnoreCase) ? Place.Maybe : Place.Named, name, false);
        if (Regex.IsMatch(name, @"^_?(?:Page|Target|Return|Back|Home)(?:Page|To)?$", RegexOptions.IgnoreCase) && !filled) return (Place.Maybe, name, false);
        return (filled ? Place.Value : Place.Loose, name, false);
    }

    static (Place, string?, bool) PlaceOf(ExpressionSyntax expression, string? attribute)
    {
        SyntaxNode node = expression;
        var filled = expression is InterpolatedStringExpressionSyntax || expression is BinaryExpressionSyntax;
        var isAddress = attribute is not null && AddressAttribute.IsMatch(attribute);
        while (node.Parent is { } parent)
        {
            switch (parent)
            {
                // A value picked by a condition is where the condition is.
                case ConditionalExpressionSyntax c when c.Condition != node:
                case ParenthesizedExpressionSyntax or PostfixUnaryExpressionSyntax or CastExpressionSyntax:
                case SwitchExpressionArmSyntax arm when arm.Expression == node:
                case SwitchExpressionSyntax s when s.GoverningExpression != node:
                case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression }:
                    node = parent;
                    continue;
                case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression }:
                    return (Place.Built, null, false);
                case InterpolationSyntax:
                    return (Place.Built, null, false);
                case BinaryExpressionSyntax b:
                    return (Place.Compared, "==", HoldsPath.IsMatch((b.Left == node ? b.Right : b.Left).ToString()));
                case ConstantPatternSyntax or CaseSwitchLabelSyntax:
                    var tested = parent.Ancestors().Select(x => x switch { IsPatternExpressionSyntax p => p.Expression, SwitchStatementSyntax w => w.Expression, SwitchExpressionSyntax e => e.GoverningExpression, _ => null }).FirstOrDefault(x => x is not null);
                    return (Place.Compared, "is", tested is not null && HoldsPath.IsMatch(tested.ToString()));
                case MemberAccessExpressionSyntax:
                    return (Place.Built, null, false);
                // [Audited(Href = "orders/{id}")]; a [Route] is a controller's.
                case AttributeArgumentSyntax a:
                    return Regex.IsMatch((a.Parent?.Parent as AttributeSyntax)?.Name.ToString() ?? "", @"(?:^|\.)(?:Route|Http[A-Z]\w*|AcceptVerbs)$") ? (Place.Endpoint, null, false)
                        : ByName(a.NameEquals?.Name.Identifier.Text ?? a.NameColon?.Name.Identifier.Text, filled);
                case ArgumentSyntax argument:
                    if (argument.NameColon is { } named && ByName(named.Name.Identifier.Text, filled) is { Item1: Place.Named } says1) return says1;
                    if (argument.Parent?.Parent is InvocationExpressionSyntax call)
                    {
                        var method = call.Expression switch
                        {
                            MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
                            MemberBindingExpressionSyntax b => b.Name.Identifier.Text,
                            SimpleNameSyntax n => n.Identifier.Text,
                            _ => "a method",
                        };
                        var index = ((ArgumentListSyntax)argument.Parent).Arguments.IndexOf(argument);
                        if (Compares.Contains(method) || method is "Match" or "Matches" or "Replace") return IsPattern(expression as LiteralExpressionSyntax ?? SyntaxFactory.LiteralExpression(SyntaxKind.NullLiteralExpression))
                            ? (Place.Compared, "Regex", false) : (Place.Compared, method, method == "StartsWith" || HoldsPath.IsMatch(call.Expression.ToString()));
                        // An API's address or a file's, not a page's.
                        if (Regex.IsMatch(method, "^(?:Map[A-Z]|Combine$)")) return (Place.Endpoint, null, false);
                        if ((Opens.Contains(method) || method.Contains("Redirect", StringComparison.Ordinal)) && index == 0) return (Place.Address, null, false);
                        // The app's own way to NavigateTo.
                        if (index == 0 && Regex.IsMatch(method, "^(?:Go(?:To)?|Navigate\\w*)$")) return (Place.Named, null, false);
                        if (index == 0 && filled && Goes.IsMatch(method)) return (Place.Value, method, false);
                        return (Place.Call, method, isAddress || Goes.IsMatch(method));
                    }
                    if (argument.Parent?.Parent is ElementAccessExpressionSyntax or ImplicitElementAccessSyntax) return (Place.Endpoint, null, false);
                    // new("Deals", "deals"), a menu's item; not a request to an API or a file.
                    if (argument.Parent?.Parent is BaseObjectCreationExpressionSyntax made)
                    {
                        var type = (made as ObjectCreationExpressionSyntax)?.Type.ToString();
                        if (made.ArgumentList!.Arguments.Any(x => x.ToString().StartsWith("HttpMethod.", StringComparison.Ordinal))) return (Place.Loose, "a request", false);
                        if (type is not null && Regex.IsMatch(type, "Request|Uri|Http|File|Path|Stream|Blob|Regex")) return (Place.Loose, $"new {type}", false);
                        return (Place.Value, null, made.ArgumentList!.Arguments.IndexOf(argument) > 0 && made.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression });
                    }
                    return (Place.Value, null, false);
                case AssignmentExpressionSyntax a when a.Right == node:
                    var target = a.Left is MemberAccessExpressionSyntax left ? left.Name.Identifier.Text : (a.Left as IdentifierNameSyntax)?.Identifier.Text;
                    return a.IsKind(SyntaxKind.AddAssignmentExpression) ? (Place.Built, null, false) : ByName(target, filled);
                case EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax v }:
                    // The value of an attribute, or of an @value on the page.
                    if (v.Identifier.Text == "_") return isAddress ? (Place.Address, attribute, false) : attribute is null ? (Place.Loose, null, false)
                        : WordsAttribute.IsMatch(attribute) ? (Place.Endpoint, null, false) : (filled ? Place.Value : Place.Loose, attribute, false);
                    return ByName(v.Identifier.Text, filled);
                case EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax p }:
                    return ByName(p.Identifier.Text, filled);
                // d => $"deals/{d.Id}": what the lambda is for.
                case LambdaExpressionSyntax lambda when lambda.Body == node:
                    node = parent;
                    continue;
                // "deals" + tab is var href ? … : …: named again on its way to what the member returns.
                case IsPatternExpressionSyntax { Pattern: VarPatternSyntax } or ArrowExpressionClauseSyntax or ReturnStatementSyntax:
                    var member = parent.Ancestors().FirstOrDefault(x => x is MethodDeclarationSyntax or PropertyDeclarationSyntax or LocalFunctionStatementSyntax or LambdaExpressionSyntax);
                    var says = member switch { MethodDeclarationSyntax m => m.Identifier.Text, PropertyDeclarationSyntax p => p.Identifier.Text, LocalFunctionStatementSyntax l => l.Identifier.Text, _ => null };
                    return ByName(says, filled);
                default:
                    return (Place.Value, null, false);
            }
        }
        return (Place.Value, null, false);
    }
}
