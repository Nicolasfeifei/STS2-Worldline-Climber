using System.Reflection;
using HarmonyLib;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Runs;

namespace NeuralBridge;

[ModInitializer(nameof(Initialize))]
internal static class Entry
{
    public static void Initialize()
    {
        new Harmony("Nicolasfeifei.NeuralBridge").PatchAll(typeof(Entry).Assembly);
        GD.Print("[NeuralBridge] SpireAdvisor combat arbitration loaded");
    }
}

[HarmonyPatch]
internal static class AutoPlayTickBridge
{
    [HarmonyTargetMethod]
    private static MethodBase TargetMethod()
    {
        Type autoPlay = AccessTools.TypeByName("SpireAdvisor.Game.AutoPlay")
            ?? throw new MissingMethodException("SpireAdvisor.Game.AutoPlay was not found. SpireAdvisor 1.9.0 is required.");
        Type advisorLoop = AccessTools.TypeByName("SpireAdvisor.Advisor.AdvisorLoop")
            ?? throw new MissingMethodException("SpireAdvisor.Advisor.AdvisorLoop was not found.");
        return AccessTools.Method(autoPlay, "Tick", [advisorLoop, typeof(double), typeof(bool)])
            ?? throw new MissingMethodException("SpireAdvisor.Game.AutoPlay.Tick(AdvisorLoop, double, bool) was not found.");
    }

    private static bool Prefix(object __instance, object loop, bool paused)
        => NeuralBridgeTick.Allow(__instance, loop, paused);
}

internal static class NeuralBridgeTick
{
    private static string _lastLogSignature = string.Empty;

    public static bool Allow(object autoPlay, object loop, bool paused)
    {
        NeuralFilterSettings settings = NeuralBridgeSettingsReader.Read();
        bool active = settings.MasterEnabled && settings.NeuralBridgeEnabled;
        autoPlay.GetType().GetProperty("Enabled")?.SetValue(autoPlay, active);

        object? scan = loop.GetType().GetProperty("LastScan")?.GetValue(loop);
        object? decision = GetMember(scan, "Decision");
        string kind = GetMember(decision, "Kind")?.ToString() ?? string.Empty;
        bool scanAvailable = scan != null && decision != null;

        if (active && RunManager.Instance.DebugOnlyGetState() is { } run
            && !string.Equals(NeuralCharacter.NormalizeId(run.Players[0].Character.Id.Entry), "IRONCLAD", StringComparison.OrdinalIgnoreCase))
        {
            NeuralBridgeStatusWriter.Write(active: false, scanAvailable, "UNSUPPORTED_CHARACTER");
            LogSignature($"unsupported:{run.Players[0].Character.Id.Entry}");
            return false;
        }

        bool allow = active && !paused && NeuralDecisionFilter.ShouldAllow(kind, CombatManager.Instance.IsInProgress, settings);
        NeuralBridgeStatusWriter.Write(active, scanAvailable, kind);
        LogSignature($"{active}:{allow}:{kind}:{CombatManager.Instance.IsInProgress}");
        return allow;
    }

    private static object? GetMember(object? instance, string name)
    {
        if (instance == null)
            return null;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type type = instance.GetType();
        return type.GetProperty(name, flags)?.GetValue(instance)
            ?? type.GetField(name, flags)?.GetValue(instance);
    }

    private static void LogSignature(string signature)
    {
        if (string.Equals(signature, _lastLogSignature, StringComparison.Ordinal))
            return;
        _lastLogSignature = signature;
        GD.Print($"[NeuralBridge] {signature}");
    }
}
