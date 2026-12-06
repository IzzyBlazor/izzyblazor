using System.Text.Json;

namespace IzzyBlazor.Preview;

/// <summary>One custom persona from <see cref="IzzyPreview.PersonaFile"/>.</summary>
internal sealed record PreviewPersona(string Name, string[] Roles, Dictionary<string, string> Claims, string? User);

/// <summary>Reads <see cref="IzzyPreview.PersonaFile"/> on each request, so edits apply without a restart.</summary>
internal static class PreviewPersonaFile
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    private sealed record FileShape(List<PersonaShape>? Personas);

    private sealed record PersonaShape(string? Name, string[]? Roles, Dictionary<string, string>? Claims, string? User);

    /// <summary>The file's personas: empty when there's no file. Throws <see cref="JsonException"/> when it's broken.</summary>
    public static IReadOnlyList<PreviewPersona> Read(string contentRoot)
    {
        var path = Path.Combine(contentRoot, IzzyPreview.PersonaFile);
        if (!File.Exists(path))
        {
            return [];
        }

        var file = JsonSerializer.Deserialize<FileShape>(File.ReadAllText(path), Options);
        return (file?.Personas ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p.Name))
            .Select(p => new PreviewPersona(p.Name!, p.Roles ?? [], p.Claims ?? [], p.User))
            .ToList();
    }
}
