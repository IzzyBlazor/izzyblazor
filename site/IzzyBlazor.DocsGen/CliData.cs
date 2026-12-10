using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace IzzyBlazor.DocsGen;

// The components as the izzy CLI reads them (components.json beside its catalog): what
// izzyblazor.api.json holds, trimmed to plain text, with each documented component's category,
// docs page and examples from the site's registry. The CLI has no
// manifest per component; this file is made from what the docs already hold.

/// <summary>The whole file.</summary>
public sealed record CliFile
{
    /// <summary>The file's shape. An izzy that meets a higher number than it knows uses its own copy.</summary>
    public int Format { get; init; } = 1;

    public required string Version { get; init; }

    /// <summary>The docs' groups, in their order.</summary>
    public required List<string> Categories { get; init; }

    /// <summary>The shared bases' parameters, recorded once; a component names the ones it takes.</summary>
    public required List<CliBase> Bases { get; init; }
    public required List<CliComponent> Components { get; init; }


    /// <summary>
    /// The types an app can add its own tokens to (those with a <c>Token(string)</c> factory: Accent, Color), each
    /// with its built-in values (<c>Accent.Primary</c>), for a form's choices beside the app's own.
    /// </summary>
    public List<CliTokenType>? TokenTypes { get; init; }

    /// <summary>The library's CSS variables, public and internal (izzy list tokens); null when not asked for.</summary>
    public List<CliToken>? Tokens { get; init; }
}

public sealed record CliBase(string Name, List<CliParameter> Parameters);

/// <summary>A type that takes <c>Token("name")</c>, with its built-in values.</summary>
public sealed record CliTokenType(string Name, List<CliMember> Values);

/// <summary>A component, or a part of one (<c>DataGridColumn</c>).</summary>
public sealed record CliComponent
{
    public required string Name { get; init; }

    /// <summary>The name with its type parameters, as the docs write it: <c>Select&lt;TValue&gt;</c>.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Its docs id (<c>data-grid</c>); null for a part and for a component with no page.</summary>
    public string? Id { get; init; }

    /// <summary>For a part, the id of the component whose page documents it.</summary>
    public string? PartOf { get; init; }
    public string? Category { get; init; }
    public string? Summary { get; init; }
    public string? Docs { get; init; }
    public CliModes? Modes { get; init; }
    public List<string>? TypeParameters { get; init; }
    public required List<string> Bases { get; init; }
    public required List<CliParameter> Parameters { get; init; }

    /// <summary>The options a form shows first, most important first (the library's <c>[ImportantParameters]</c>, after the required ones).</summary>
    public List<string>? Important { get; init; }

    /// <summary>Render fragments: content, not options.</summary>
    public required List<CliMember> Slots { get; init; }
    public required List<CliMember> Events { get; init; }
    public List<string>? Parts { get; init; }
    public List<CliExampleRef>? Examples { get; init; }


    /// <summary>
    /// What marks its outermost element in a page, whatever its options: its tag when it is one of ours
    /// (<c>&lt;ib-dialog&gt;</c>) and its classes. Null for one that can't be drawn alone.
    /// </summary>
    public List<string>? Root { get; init; }

    /// <summary>Those of <see cref="Root"/> no other component draws: an element with one is this component's.</summary>
    public List<string>? Own { get; init; }

    /// <summary>The marks of other components that it draws inside itself: such an element is a part of it.</summary>
    public List<string>? Inside { get; init; }

    /// <summary>The components that draw the same element as this one with some of its options set (Row for Stack).</summary>
    public List<string>? Like { get; init; }
}

public sealed record CliModes(string Static, string Interactive, string? Notes);

public sealed record CliMember(string Name, string Type, string? Summary);

/// <summary>An option a tag can set.</summary>
public sealed record CliParameter
{
    public required string Name { get; init; }

    /// <summary>The type as C# writes it.</summary>
    public required string Type { get; init; }

    /// <summary>What a form draws for it: "bool", "enum", "string", "number", or "other" (shown with its type, edited as text).</summary>
    public required string Kind { get; init; }

    /// <summary>An enum's values.</summary>
    public List<string>? Values { get; init; }

    /// <summary>How an enum value is written in Razor: <c>ButtonVariant.{value}</c>.</summary>
    public string? Write { get; init; }
    public string? Default { get; init; }
    public string? Summary { get; init; }
    public bool Required { get; init; }
    public bool Bindable { get; init; }
    public bool Responsive { get; init; }
}

/// <summary>An example on a component's pages: <c>name</c> is its id without the component's.</summary>
public sealed record CliExampleRef(string Id, string Name, string Title, bool InteractiveOnly);

public static partial class CliData
{
    const string Site = "https://izzyblazor.com/docs/components/";

    static readonly JsonSerializerOptions Json = new(ApiFile.JsonOptions) { WriteIndented = false, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault };

    public static string Write(ApiFile api, string registryPath, Dictionary<string, RootMarks>? roots = null, List<CliToken>? tokens = null)
    {
        var registry = JsonNode.Parse(File.ReadAllText(registryPath), documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!;
        var documented = registry["components"]!.AsArray().Select(c => c!.AsObject()).ToList();
        var byName = documented.ToDictionary(c => (string)c["name"]!, StringComparer.Ordinal);
        // A part two components list (MenuItem: Menu and ContextMenu) belongs to the one it's named for.
        var partOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var owners in documented.SelectMany(c => (c["parts"]?.AsArray() ?? []).Select(p => (Part: (string)p!, Owner: c))).GroupBy(p => p.Part))
        {
            static int Shared(string a, string b) => a.Zip(b).TakeWhile(p => p.First == p.Second).Count();
            partOf[owners.Key] = (string)owners.MaxBy(o => Shared(owners.Key, (string)o.Owner["name"]!)).Owner["id"]!;
        }

        var enums = api.Types.Where(t => t.Kind == "enum").ToDictionary(t => t.Name, StringComparer.Ordinal);

        var components = new List<CliComponent>();
        foreach (var c in api.Components.Where(c => c.Obsolete is null).OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            byName.TryGetValue(c.Name, out var entry);
            var id = (string?)entry?["id"];
            List<CliExampleRef>? refs = null;
            if (entry is not null)
            {
                refs = [];
                var listed = (entry["examples"]?.AsArray() ?? []).Concat((entry["topics"]?.AsArray() ?? []).SelectMany(t => t!["examples"]?.AsArray() ?? []));
                foreach (var e in listed)
                {
                    var exampleId = (string)e!["id"]!;
                    var modes = e["modes"]?.AsArray().Select(m => (string)m!).ToList();
                    refs.Add(new CliExampleRef(exampleId, exampleId.StartsWith(id + "-", StringComparison.Ordinal) ? exampleId[(id!.Length + 1)..] : exampleId,
                        (string)e["title"]!, modes is ["interactive"]));
                }
            }

            components.Add(new CliComponent
            {
                Name = c.Name, DisplayName = c.DisplayName, Id = id, PartOf = id is null ? partOf.GetValueOrDefault(c.Name) : null,
                Category = (string?)entry?["category"],
                Summary = (string?)entry?["summary"] ?? Plain(c.Summary),
                Docs = id is not null ? Site + id : partOf.TryGetValue(c.Name, out var parent) ? Site + parent : null,
                Modes = c.Modes is null ? null : new CliModes(c.Modes.Static, c.Modes.Interactive, c.Modes.Notes),
                TypeParameters = c.TypeParameters,
                Bases = c.Bases,
                Parameters = Parameters(c.Properties, enums),
                Important = c.Important,
                Slots = c.Properties.Where(IsSlot).Select(Member).ToList(),
                Events = c.Events.Where(e => e.Obsolete is null).Select(Member).ToList(),
                Parts = entry?["parts"]?.AsArray().Select(p => (string)p!).ToList(),
                Examples = refs,
                Root = roots?.GetValueOrDefault(c.Name)?.Root,
                Own = roots?.GetValueOrDefault(c.Name)?.Own is { Count: > 0 } own ? own : null,
                Inside = roots?.GetValueOrDefault(c.Name)?.Inside is { Count: > 0 } inside ? inside : null,
                Like = roots?.GetValueOrDefault(c.Name)?.Like is { Count: > 0 } like ? like : null,
            });
        }

        var file = new CliFile
        {
            Version = api.Version,
            Categories = registry["categories"]!.AsArray().Select(c => (string)c!).ToList(),
            Bases = api.Bases.Select(b => new CliBase(b.Name, Parameters(b.Properties, enums))).ToList(),
            Components = components,
            Tokens = tokens,
            TokenTypes = api.Types
                .Where(t => t.Obsolete is null && t.Members.Any(m => m.Name == "Token" && m.Type.StartsWith(t.Name + " Token(string", StringComparison.Ordinal)))
                .Select(t => new CliTokenType(t.Name, t.Members.Where(m => m.Obsolete is null && m.Type == t.Name).Select(Member).ToList()))
                .ToList(),
        };
        return JsonSerializer.Serialize(file, Json);
    }

    static List<CliParameter> Parameters(List<ApiMember> properties, Dictionary<string, ApiType> enums) =>
        properties.Where(p => p.Obsolete is null && !IsSlot(p) && !p.Type.StartsWith("EventCallback", StringComparison.Ordinal)).Select(p =>
        {
            var type = p.Type.TrimEnd('?');
            // Responsive<ButtonSize> takes one value or one per breakpoint: a form offers the one.
            var inner = Regex.Match(type, @"^Responsive<(.+)>$") is { Success: true } m ? m.Groups[1].Value.TrimEnd('?') : type;
            enums.TryGetValue(inner, out var values);
            return new CliParameter
            {
                Name = p.Name, Type = p.Type,
                Kind = values is not null ? "enum" : inner switch
                {
                    "bool" => "bool",
                    "string" => "string",
                    "int" or "long" or "double" or "decimal" or "float" => "number",
                    _ => "other",
                },
                Values = values?.Members.Where(v => v.Obsolete is null).Select(v => v.Name).ToList(),
                Write = values is null ? null : inner + ".{value}",
                Default = p.Default, Summary = Plain(p.Summary),
                Required = p.Required, Bindable = p.Bindable, Responsive = p.Responsive,
            };
        }).ToList();

    static bool IsSlot(ApiMember member) => member.Type.StartsWith("RenderFragment", StringComparison.Ordinal);

    static CliMember Member(ApiMember member) => new(member.Name, member.Type, Plain(member.Summary));

    /// <summary>
    /// A doc comment's HTML as one line of text, its code in Markdown backticks: a <c>c</c>, a
    /// <c>paramref</c> and a <c>see cref</c> with no text of its own all came through as <c>code</c>.
    /// </summary>
    static string? Plain(string? html) =>
        html is null ? null : Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(BlockTags().Replace(CodeTags().Replace(html, Backticked), " "), "")), " ").Trim();

    // Code with a backtick in it takes two, and a space inside when it starts or ends with one.
    static string Backticked(Match code)
    {
        var text = Spaces().Replace(code.Groups[1].Value, " ").Trim();
        if (!text.Contains('`')) return $"`{text}`";
        var pad = text.StartsWith('`') || text.EndsWith('`') ? " " : "";
        return $"``{pad}{text}{pad}``";
    }

    [GeneratedRegex("<code>(.*?)</code>", RegexOptions.Singleline)]
    private static partial Regex CodeTags();

    [GeneratedRegex("</?(p|li|ul|ol|br|div|pre)[^>]*>")]
    private static partial Regex BlockTags();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
