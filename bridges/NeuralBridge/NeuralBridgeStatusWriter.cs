using System.Text.Json;
using Godot;

namespace NeuralBridge;

internal static class NeuralBridgeStatusWriter
{
    private static long _lastWriteMs;

    public static void Write(bool active, bool scanAvailable, string decision)
    {
        long now = System.Environment.TickCount64;
        if (now - _lastWriteMs < 1000)
            return;
        _lastWriteMs = now;
        try
        {
            string path = ProjectSettings.GlobalizePath("user://neural_bridge_status.json");
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new
            {
                active,
                scanAvailable,
                lastTickUtc = DateTimeOffset.UtcNow,
                decision,
            }));
            File.Move(temporary, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            GD.PrintErr($"[NeuralBridge] Failed to write status: {ex.GetType().Name}");
        }
    }
}
