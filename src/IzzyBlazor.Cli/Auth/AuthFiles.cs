using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IzzyBlazor.Cli;

static partial class Auth
{
    /// <summary>
    /// A settings file's values set in place by their path (AzureAd:TenantId): its comments, order and spacing
    /// kept, a missing section written where the others are.
    /// </summary>
    internal static class Settings
    {
        static readonly JsonReaderOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        static readonly JsonSerializerOptions Strings = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        sealed record Property(string Name, int NameStart, int ValueStart, int ValueEnd, bool IsObject);

        // The properties of the object that opens at <paramref name="open"/>, and where it closes.
        static (List<Property> Properties, int Close)? Read(string text, int open)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var byteOpen = Encoding.UTF8.GetByteCount(text.AsSpan(0, open));
            int Char(long offset) => Encoding.UTF8.GetCharCount(bytes, 0, byteOpen + (int)offset);
            var reader = new Utf8JsonReader(bytes.AsSpan(byteOpen), Options);
            try
            {
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
                var found = new List<Property>();
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == 0) return (found, Char(reader.TokenStartIndex));
                    if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1) continue;
                    var nameStart = Char(reader.TokenStartIndex);
                    var name = reader.GetString()!;
                    reader.Read();
                    var valueStart = Char(reader.TokenStartIndex);
                    var isObject = reader.TokenType == JsonTokenType.StartObject;
                    reader.Skip();
                    found.Add(new Property(name, nameStart, valueStart, Char(reader.BytesConsumed), isObject));
                }
            }
            catch (JsonException) { }
            return null;
        }

        static int RootOpen(string text)
        {
            var i = 0;
            while (i < text.Length && (char.IsWhiteSpace(text[i]) || text[i] == '﻿')) i++;
            // A comment before the root: let the reader find it.
            if (i < text.Length && text[i] == '{') return i;
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), Options);
            try { return reader.Read() && reader.TokenType == JsonTokenType.StartObject ? Encoding.UTF8.GetCharCount(Encoding.UTF8.GetBytes(text), 0, (int)reader.TokenStartIndex) : -1; }
            catch (JsonException) { return -1; }
        }

        /// <summary>The file with the value at <paramref name="path"/> set (a string); null when it isn't JSON izzy can read.</summary>
        public static string? Set(string text, string path, string value)
        {
            var nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var parts = path.Split(':');
            var open = RootOpen(text);
            if (open < 0) return null;
            for (var i = 0; i < parts.Length; i++)
            {
                if (Read(text, open) is not { } layout) return null;
                var (properties, close) = layout;
                var match = properties.FirstOrDefault(p => p.Name.Equals(parts[i], StringComparison.OrdinalIgnoreCase));
                if (match is not null && i == parts.Length - 1)
                    return text[..match.ValueStart] + JsonSerializer.Serialize(value, Strings) + text[match.ValueEnd..];
                if (match is not null && match.IsObject)
                {
                    open = match.ValueStart;
                    continue;
                }
                if (match is not null) return null;
                // The rest of the path, as nested objects, after the object's last property.
                var outer = AppSettings.Indent(text, open);
                var indent = properties.Count > 0 ? AppSettings.Indent(text, properties[0].NameStart) : outer + "  ";
                var entry = Entry(parts[i..], value, indent, nl);
                if (properties.Count > 0)
                {
                    // A new section goes first at the top level, as Microsoft's templates put theirs; a value, last.
                    if (i == 0 && parts.Length > 1)
                        return text[..properties[0].NameStart] + entry + "," + nl + indent + text[properties[0].NameStart..];
                    var last = properties[^1];
                    return text[..last.ValueEnd] + "," + nl + indent + entry + text[last.ValueEnd..];
                }
                return text[..(open + 1)] + nl + indent + entry + nl + outer + text[close..];
            }
            return null;
        }

        /// <summary>
        /// The file without the value or section at <paramref name="path"/> (Authentication:Google), and without a
        /// section left empty by it; the text as it is when it hasn't the path, null when it isn't JSON izzy can read.
        /// </summary>
        public static string? Remove(string text, string path)
        {
            var parts = path.Split(':');
            var open = RootOpen(text);
            if (open < 0) return null;
            for (var i = 0; i < parts.Length; i++)
            {
                if (Read(text, open) is not { } layout) return null;
                var (properties, close) = layout;
                var index = properties.FindIndex(p => p.Name.Equals(parts[i], StringComparison.OrdinalIgnoreCase));
                if (index < 0) return text;
                var match = properties[index];
                if (i < parts.Length - 1)
                {
                    if (!match.IsObject) return text;
                    open = match.ValueStart;
                    continue;
                }
                string removed;
                // With the comma and line break between it and its neighbor.
                if (index + 1 < properties.Count) removed = text[..match.NameStart] + text[properties[index + 1].NameStart..];
                else if (index > 0) removed = text[..properties[index - 1].ValueEnd] + text[match.ValueEnd..];
                else removed = text[..(open + 1)] + text[close..];
                // The section it was the last of goes too.
                return properties.Count == 1 && i > 0 ? Remove(removed, string.Join(':', parts[..i])) : removed;
            }
            return text;
        }

        static string Entry(string[] parts, string value, string indent, string nl) =>
            parts.Length == 1
                ? $"{JsonSerializer.Serialize(parts[0], Strings)}: {JsonSerializer.Serialize(value, Strings)}"
                : $"{JsonSerializer.Serialize(parts[0], Strings)}: {{{nl}{indent}  {Entry(parts[1..], value, indent + "  ", nl)}{nl}{indent}}}";

        /// <summary>The value at <paramref name="path"/>, or null.</summary>
        public static string? Get(string text, string path)
        {
            try
            {
                JsonNode? node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                foreach (var part in path.Split(':'))
                    node = node is JsonObject o ? o.FirstOrDefault(p => p.Key.Equals(part, StringComparison.OrdinalIgnoreCase)).Value : null;
                return node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;
            }
            catch (JsonException) { return null; }
        }
    }

    /// <summary>A project's user secrets (secrets.json, as dotnet user-secrets keeps it), by flattened key.</summary>
    internal static class Secrets
    {
        static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        static JsonObject Load(string path)
        {
            if (!File.Exists(path)) return [];
            try { return JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? []; }
            catch (JsonException) { throw new UsageException($"{path} (the project's user secrets) isn't valid JSON, so izzy left it. Fix it, or delete it."); }
        }

        /// <summary>Whether the file has a value at the key, flat (AzureAd:ClientSecret) or nested.</summary>
        public static bool Has(string? path, string key)
        {
            if (path is null || !File.Exists(path)) return false;
            var root = Load(path);
            if (root.Any(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && p.Value is JsonValue)) return true;
            JsonNode? node = root;
            foreach (var part in key.Split(':'))
                node = node is JsonObject o ? o.FirstOrDefault(p => p.Key.Equals(part, StringComparison.OrdinalIgnoreCase)).Value : null;
            return node is JsonValue;
        }

        /// <summary>
        /// Sets the key, flat as dotnet user-secrets writes it, or in its section where the file has the key's
        /// sections nested ({"AzureAd": {…}}): the same key twice would stop the app at startup. The file's other
        /// secrets stay; the file is readable by its owner alone.
        /// </summary>
        public static void Set(string path, string key, string value)
        {
            var root = Load(path);
            foreach (var k in root.Select(p => p.Key).Where(k => k.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList()) root.Remove(k);
            var parts = key.Split(':');
            JsonObject? section = root;
            foreach (var part in parts[..^1])
                section = section?.FirstOrDefault(p => p.Key.Equals(part, StringComparison.OrdinalIgnoreCase)).Value as JsonObject;
            if (section is not null && parts.Length > 1)
            {
                foreach (var k in section.Select(p => p.Key).Where(k => k.Equals(parts[^1], StringComparison.OrdinalIgnoreCase)).ToList()) section.Remove(k);
                section[parts[^1]] = value;
            }
            else root[key] = value;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, root.ToJsonString(Indented) + "\n");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}
