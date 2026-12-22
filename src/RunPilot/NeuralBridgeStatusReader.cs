using System.Text.Json;
using Godot;

namespace CombatSolver.RunPilot;

internal sealed record NeuralBridgeStatus(
    bool Active,
    bool ScanAvailable,
    DateTimeOffset LastTickUtc,
    string Decision);

internal static class NeuralBridgeStatusReader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };
    private static long _lastReadMs;
    private static string _code = "neural_wait";
    private static string _detail = "等待 SpireAdvisor 与推理服务";

    public static string Code => _code;
    public static string Detail => _detail;

    public static void Refresh()
    {
        long now = System.Environment.TickCount64;
        if (now - _lastReadMs < 1000)
            return;
        _lastReadMs = now;
        string path = ProjectSettings.GlobalizePath("user://neural_bridge_status.json");
        try
        {
            if (!File.Exists(path))
            {
                Set("neural_wait", "等待 SpireAdvisor 与推理服务");
                return;
            }
            using FileStream stream = new(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);
            NeuralBridgeStatus? status = JsonSerializer.Deserialize<NeuralBridgeStatus>(stream, JsonOptions);
            if (status == null)
            {
                Set("neural_wait", "神经网络状态文件无效");
                return;
            }
            double age = (DateTimeOffset.UtcNow - status.LastTickUtc).TotalSeconds;
            if (age > 5)
            {
                Set("neural_wait", "推理服务未响应，局外操作已暂停");
            }
            else if (!status.Active)
            {
                Set("neural_wait", "SpireAdvisor 自动运行未启用");
            }
            else if (!status.ScanAvailable)
            {
                Set("neural_wait", "神经网络正在初始化");
            }
            else
            {
                Set("neural", string.IsNullOrWhiteSpace(status.Decision)
                    ? "SpireNet 局外 · CombatSolver 战斗"
                    : $"SpireNet {status.Decision} · CombatSolver 战斗");
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Set("neural_wait", "神经网络状态暂不可用");
        }
    }

    private static void Set(string code, string detail)
    {
        _code = code;
        _detail = detail;
    }
}
