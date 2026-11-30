using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace IzzyBlazor.Cli;

static partial class Database
{
    /// <summary>
    /// appsettings.json's ConnectionStrings, read and changed in place: its comments, order and spacing kept,
    /// the one value written as JSON writes a string.
    /// </summary>
    internal static class Json
    {
        static readonly JsonReaderOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        static readonly JsonSerializerOptions Strings = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        // Where things are in the file, in characters.
        sealed record Layout(int RootOpen, int RootClose, bool RootEmpty, int? SectionOpen, int? SectionClose, List<(string Name, int NameStart, int ValueStart, int ValueEnd)> Entries);

        static Layout? Read(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            int Char(long offset) => Encoding.UTF8.GetCharCount(bytes, 0, (int)offset);
            var reader = new Utf8JsonReader(bytes, Options);
            try
            {
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
                var rootOpen = Char(reader.TokenStartIndex);
                int? sectionOpen = null, sectionClose = null;
                var entries = new List<(string, int, int, int)>();
                var rootEmpty = true;
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == 0)
                        return new Layout(rootOpen, Char(reader.TokenStartIndex), rootEmpty, sectionOpen, sectionClose, entries);
                    if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1) continue;
                    rootEmpty = false;
                    var property = reader.GetString();
                    reader.Read();
                    if (!string.Equals(property, "ConnectionStrings", StringComparison.OrdinalIgnoreCase) || reader.TokenType != JsonTokenType.StartObject)
                    {
                        reader.Skip();
                        continue;
                    }
                    sectionOpen = Char(reader.TokenStartIndex);
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        var nameStart = Char(reader.TokenStartIndex);
                        var name = reader.GetString()!;
                        reader.Read();
                        var valueStart = Char(reader.TokenStartIndex);
                        reader.Skip();
                        var valueEnd = Char(reader.BytesConsumed);
                        entries.Add((name, nameStart, valueStart, valueEnd));
                    }
                    sectionClose = Char(reader.TokenStartIndex);
                }
            }
            catch (JsonException) { }
            return null;
        }

        /// <summary>The file's connection strings by name; null when it isn't JSON izzy can read.</summary>
        public static Dictionary<string, string>? ConnectionStrings(string text)
        {
            try
            {
                var root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (root is not JsonObject o) return null;
                var section = o.FirstOrDefault(p => p.Key.Equals("ConnectionStrings", StringComparison.OrdinalIgnoreCase)).Value as JsonObject;
                return section?.Where(p => p.Value is JsonValue v && v.GetValueKind() == JsonValueKind.String).ToDictionary(p => p.Key, p => (string)p.Value!) ?? [];
            }
            catch (JsonException) { return null; }
        }

        /// <summary>The file with ConnectionStrings:<paramref name="name"/> set to <paramref name="value"/>; null when it isn't JSON izzy can read.</summary>
        public static string? SetConnectionString(string text, string name, string value)
        {
            if (Read(text) is not { } layout) return null;
            var nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var json = JsonSerializer.Serialize(value, Strings);
            if (layout.Entries.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { Name: not null } entry)
                return text[..entry.ValueStart] + json + text[entry.ValueEnd..];
            if (layout.SectionOpen is { } open && layout.SectionClose is { } close)
            {
                if (layout.Entries.Count > 0)
                {
                    var last = layout.Entries[^1];
                    var indent = AppSettings.Indent(text, last.NameStart);
                    return text[..last.ValueEnd] + "," + nl + indent + JsonSerializer.Serialize(name, Strings) + ": " + json + text[last.ValueEnd..];
                }
                var outer = AppSettings.Indent(text, open);
                return text[..(open + 1)] + nl + outer + "  " + JsonSerializer.Serialize(name, Strings) + ": " + json + nl + outer + text[close..];
            }
            // A section of its own, first in the file, as Microsoft's template has it.
            var entryText = $"{nl}  \"ConnectionStrings\": {{{nl}    {JsonSerializer.Serialize(name, Strings)}: {json}{nl}  }}{(layout.RootEmpty ? nl : ",")}";
            return text[..(layout.RootOpen + 1)] + entryText + (layout.RootEmpty ? text[(layout.RootOpen + 1)..].TrimStart(' ', '\t', '\r', '\n') : text[(layout.RootOpen + 1)..]);
        }
    }

    /// <summary>The project file's package references, changed in place.</summary>
    internal static class Csproj
    {
        /// <summary>One package's reference made another's: its id and version, the rest of it kept.</summary>
        public static string Replace(string csproj, string oldId, string newId, string version)
        {
            var m = Regex.Match(csproj, $@"<PackageReference\b[^>]*\bInclude=""{Regex.Escape(oldId)}""[^>]*>", RegexOptions.IgnoreCase);
            if (!m.Success) return Add(csproj, newId, version, privateAssets: false);
            var element = Regex.Replace(m.Value, $@"\bInclude=""{Regex.Escape(oldId)}""", $"Include=\"{newId}\"", RegexOptions.IgnoreCase);
            // A central version (Directory.Packages.props) is left to it: no Version to change here.
            element = Regex.Replace(element, @"\bVersion=""[^""]*""", $"Version=\"{version}\"");
            return csproj[..m.Index] + element + csproj[(m.Index + m.Length)..];
        }

        /// <summary>A package reference after the project's last one, on a line of its own; in an item group of its own when it has none.</summary>
        public static string Add(string csproj, string id, string version, bool privateAssets)
        {
            var nl = csproj.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var element = $"<PackageReference Include=\"{id}\" Version=\"{version}\"{(privateAssets ? " PrivateAssets=\"all\"" : "")} />";
            var references = Regex.Matches(csproj, @"<PackageReference\b[^>]*?(/>|>[\s\S]*?</PackageReference>)", RegexOptions.IgnoreCase);
            if (references.Count == 0)
                return csproj.Replace("</Project>", $"  <ItemGroup>{nl}    {element}{nl}  </ItemGroup>{nl}{nl}</Project>", StringComparison.Ordinal);
            var last = references[^1];
            var end = last.Index + last.Length;
            return csproj[..end] + nl + AppSettings.Indent(csproj, last.Index) + element + csproj[end..];
        }
    }

    /// <summary>
    /// A settings file's text with its secrets shown as ********, for a diff: a connection string's password (and
    /// PostgreSQL's SSL Password), and a client secret at a key sign-in keeps one (AzureAd:ClientSecret). The
    /// rest of the file is as it is, so the old and new text compare line by line.
    /// </summary>
    public static string MaskedSettings(string text)
    {
        var bom = text.StartsWith('﻿') ? "﻿" : "";
        var bytes = Encoding.UTF8.GetBytes(text[bom.Length..]);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var path = new List<string?>();
        string? property = null;
        var replacements = new List<(int Start, int End, string Text)>();
        try
        {
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        property = reader.GetString();
                        continue;
                    case JsonTokenType.StartObject or JsonTokenType.StartArray:
                        path.Add(property);
                        break;
                    case JsonTokenType.EndObject or JsonTokenType.EndArray:
                        path.RemoveAt(path.Count - 1);
                        break;
                    // A value at a key, not in an array (the root object is the path's first, unnamed).
                    case JsonTokenType.String when property is not null && path.Skip(1).All(p => p is not null):
                        var key = string.Join(":", path.Skip(1).Append(property));
                        var value = reader.GetString() ?? "";
                        var masked = MaskedValue(key, value);
                        if (masked != value)
                            replacements.Add(((int)reader.TokenStartIndex, (int)reader.BytesConsumed, JsonSerializer.Serialize(masked, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })));
                        break;
                }
                property = null;
            }
        }
        catch (JsonException)
        {
            // Not JSON izzy can read: the passwords and client secrets it can see, by their look.
            var masked = Regex.Replace(text, @"(?i)\b(password|pwd|ssl\s*password)(\s*=\s*)[^;""]*", "$1$2********");
            return Regex.Replace(masked, @"(?i)(""ClientSecret""\s*:\s*"")[^""]*", "$1********");
        }
        if (replacements.Count == 0) return text;
        var result = new List<byte>(bytes.Length);
        var at = 0;
        foreach (var (start, end, replacement) in replacements)
        {
            result.AddRange(bytes[at..start]);
            result.AddRange(Encoding.UTF8.GetBytes(replacement));
            at = end;
        }
        result.AddRange(bytes[at..]);
        return bom + Encoding.UTF8.GetString([.. result]);
    }

    static string MaskedValue(string key, string value)
    {
        if (value.Length == 0) return value;
        if (key.StartsWith("ConnectionStrings:", StringComparison.OrdinalIgnoreCase) && key.Count(c => c == ':') == 1)
        {
            // Whichever provider's builder reads it: each refuses the others' keywords.
            foreach (var provider in Providers)
                if (TryParse(provider, value) is { } parsed && HasSecret(parsed)) return Masked(provider, value);
            return value;
        }
        return Auth.Fields.Any(f => f.Secret && f.Key is not null && f.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ? "********" : value;
    }

    /// <summary>
    /// A project's user secrets file (secrets.json in its id's folder, as dotnet user-secrets keeps it): keys
    /// flattened as it writes them (ConnectionStrings:DefaultConnection), a nested one read and changed too.
    /// </summary>
    internal static class Secrets
    {
        static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        static JsonObject Load(string path)
        {
            if (!File.Exists(path)) return [];
            try { return JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? []; }
            catch (JsonException) { throw new UsageException($"{path} (the project's user secrets) isn't valid JSON, so izzy left it. Mend it, or delete it."); }
        }

        public static string? Get(string path, string name)
        {
            var root = Load(path);
            if (root.FirstOrDefault(p => p.Key.Equals($"ConnectionStrings:{name}", StringComparison.OrdinalIgnoreCase)).Value is JsonValue flat) return (string?)flat;
            return root.FirstOrDefault(p => p.Key.Equals("ConnectionStrings", StringComparison.OrdinalIgnoreCase)).Value is JsonObject nested
                && nested.FirstOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value is JsonValue value ? (string?)value : null;
        }

        /// <summary>Sets the connection string (null takes it out), keeping the file's other secrets.</summary>
        public static void Set(string path, string name, string? value)
        {
            var root = Load(path);
            foreach (var key in root.Select(p => p.Key).Where(k => k.Equals($"ConnectionStrings:{name}", StringComparison.OrdinalIgnoreCase)).ToList()) root.Remove(key);
            if (root.FirstOrDefault(p => p.Key.Equals("ConnectionStrings", StringComparison.OrdinalIgnoreCase)) is { Value: JsonObject nested } section)
            {
                foreach (var key in nested.Select(p => p.Key).Where(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList()) nested.Remove(key);
                if (value is not null) nested[name] = value;
                if (nested.Count == 0) root.Remove(section.Key);
            }
            else if (value is not null) root[$"ConnectionStrings:{name}"] = value;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, root.ToJsonString(Indented) + "\n");
            // Only its owner reads it, where the system has modes.
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}
