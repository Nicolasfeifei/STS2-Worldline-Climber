namespace NeuralBridge;

public static class NeuralCharacter
{
    public static string NormalizeId(string? modelId)
    {
        string value = (modelId ?? string.Empty).Trim();
        int separator = value.LastIndexOf('.');
        if (separator >= 0 && separator + 1 < value.Length)
            value = value[(separator + 1)..];
        return value.ToUpperInvariant();
    }
}
