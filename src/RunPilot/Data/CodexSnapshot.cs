using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace CombatSolver.RunPilot.Data;

public sealed class CodexSnapshot
{
    public static CodexSnapshot Empty { get; } = new();

    public CodexSnapshot(
        IEnumerable<KeyValuePair<string, CodexCharacterCache>>? characters = null,
        CodexGlobalCache? global = null)
    {
        var copy = new Dictionary<string, CodexCharacterCache>(StringComparer.OrdinalIgnoreCase);
        if (characters is not null)
        {
            foreach (var pair in characters)
            {
                if (!string.IsNullOrWhiteSpace(pair.Key) && pair.Value is not null)
                {
                    copy[pair.Key] = pair.Value;
                }
            }
        }

        Characters = new ReadOnlyDictionary<string, CodexCharacterCache>(copy);
        Global = global;
    }

    public IReadOnlyDictionary<string, CodexCharacterCache> Characters { get; }
    public CodexGlobalCache? Global { get; }

    public CodexCharacterCache? ForCharacter(string? character)
    {
        return !string.IsNullOrWhiteSpace(character) && Characters.TryGetValue(character, out var value)
            ? value
            : null;
    }

    internal CodexSnapshot WithSync(CodexCharacterCache character, CodexGlobalCache global)
    {
        var characters = new Dictionary<string, CodexCharacterCache>(Characters, StringComparer.OrdinalIgnoreCase);
        characters[character.Character] = character;
        return new CodexSnapshot(characters, global);
    }
}

internal sealed class CodexDiskSnapshot
{
    [JsonPropertyName("version")] public int Version { get; init; } = 1;
    [JsonPropertyName("characters")] public Dictionary<string, CodexCharacterCache> Characters { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    [JsonPropertyName("global")] public CodexGlobalCache? Global { get; init; }

    public static CodexDiskSnapshot From(CodexSnapshot snapshot)
    {
        return new CodexDiskSnapshot
        {
            Characters = new Dictionary<string, CodexCharacterCache>(snapshot.Characters, StringComparer.OrdinalIgnoreCase),
            Global = snapshot.Global
        };
    }

    public CodexSnapshot ToSnapshot() => new(Characters, Global);
}
