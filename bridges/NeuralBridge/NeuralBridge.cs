using System.Reflection;
using System.Text.Json.Nodes;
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

        dynamic advisorLoop = loop;
        dynamic? scan = advisorLoop.LastScan;
        dynamic? decision = scan?.Decision;
        if (decision == null)
            decision = advisorLoop.AskDecision;
        string kind = decision?.Kind.ToString() ?? string.Empty;
        bool scanAvailable = decision != null;

        if (active && RunManager.Instance.DebugOnlyGetState() is { } run)
        {
            string character = NeuralCharacter.NormalizeId(run.Players[0].Character.Id.Entry);
            if (character is not ("IRONCLAD" or "SILENT" or "DEFECT" or "REGENT" or "NECROBINDER" or "FOOL"))
            {
                NeuralBridgeStatusWriter.Write(active: false, scanAvailable, "UNSUPPORTED_CHARACTER");
                LogSignature($"unsupported:{character}");
                return false;
            }
        }

        bool allow = active && !paused && NeuralDecisionFilter.ShouldAllow(kind, CombatManager.Instance.IsInProgress, settings);
        if (allow && scan == null && decision != null
            && TryApplyCurrentDecision(advisorLoop, decision, kind))
            return false;
        NeuralBridgeStatusWriter.Write(active, scanAvailable, kind);
        LogSignature($"{active}:{allow}:{kind}:{CombatManager.Instance.IsInProgress}");
        return allow;
    }

    private static bool TryApplyCurrentDecision(dynamic loop, dynamic decision, string kind)
    {
        try
        {
            dynamic? reply = loop.AskReply;
            JsonArray? actions = reply?["actions"] as JsonArray;
            if (actions == null || actions.Count == 0)
                return false;
            int row = (int)actions[0]!["row"]!;
            Type decisionType = decision.GetType();
            Type assist = AccessTools.TypeByName("SpireAdvisor.Game.Assist");
            MethodInfo? apply = AccessTools.Method(assist, "Apply", [decisionType, typeof(int)]);
            if (apply == null)
                return false;
            apply.Invoke(null, [decision, row]);
            loop.RequestImmediateScan();
            LogSignature($"direct:{kind}:{row}");
            return true;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[NeuralBridge] Direct action fallback failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static void LogSignature(string signature)
    {
        if (string.Equals(signature, _lastLogSignature, StringComparison.Ordinal))
            return;
        _lastLogSignature = signature;
        GD.Print($"[NeuralBridge] {signature}");
    }
}
