using System;
using System.Linq;
using HarmonyLib;
using LethalLevelLoader;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace WesleysTapeTerminal
{
    internal static class Commands
    {
        internal static string Run(string input, bool chat)
        {
            var parts = (input ?? "").Trim().Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return null;
            string cmd = parts[0].ToLowerInvariant();
            if (cmd != "tape" && cmd != "tapes") return null;
            try { return Resolve(parts.Length > 1 ? parts[1] : "", chat); }
            catch (Exception e) { Plugin.Log.LogError(e); return "Tape command failed, see the BepInEx log."; }
        }

        private static string Resolve(string arg, bool chat)
        {
            string q = Tapes.Key(arg);
            if (q == "") return Tapes.List(chat);
            var m = Tapes.Find(q, Tapes.Keys(), Tapes.Ordered());
            if (m == null) return int.TryParse(q, out int n) ? $"No tape #{n}. Type TAPES for the list." : $"No tape or moon matches \"{arg.Trim().ToUpperInvariant()}\".";
            if (m is ExtendedLevel l) return $"{l.NumberlessPlanetName} doesn't have a tape.";
            var t = (Tape)m;
            if (!Tapes.Unlocked(t)) return "That tape isn't unlocked yet.";
            return Net.Request(t, chat);
        }
    }

    internal static class Patches
    {
        [HarmonyPatch(typeof(Terminal), "ParsePlayerSentence"), HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static bool Parse(Terminal __instance, ref TerminalNode __result)
        {
            if (!Plugin.Enabled.Value) return true;
            string text = __instance.screenText?.text ?? "";
            int added = __instance.textAdded;
            if (added <= 0 || added > text.Length) return true;
            string reply = Commands.Run(text.Substring(text.Length - added), false);
            if (reply == null) return true;
            var node = ScriptableObject.CreateInstance<TerminalNode>();
            node.displayText = "\n" + reply.TrimEnd() + "\n\n";
            node.clearPreviousText = true;
            __result = node;
            return false;
        }

        [HarmonyPatch(typeof(HUDManager), "SubmitChat_performed"), HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static bool Chat(HUDManager __instance, InputAction.CallbackContext context)
        {
            if (!Plugin.Enabled.Value || !context.performed) return true;
            var p = GameNetworkManager.Instance?.localPlayerController;
            if (p == null || !p.isTypingChat || __instance.chatTextField == null) return true;
            string text = (__instance.chatTextField.text ?? "").TrimStart();
            if (!text.StartsWith("/", StringComparison.Ordinal)) return true;
            string reply = Commands.Run(text.Substring(1), true);
            if (reply == null) return true;
            p.isTypingChat = false;
            __instance.chatTextField.text = "";
            EventSystem.current?.SetSelectedGameObject(null);
            if (__instance.typingIndicator != null) __instance.typingIndicator.enabled = false;
            Net.Say(reply, true);
            return false;
        }

        private const string OtherEntry = ">TAPE [name]\nType tapes for more info.";

        [HarmonyPatch(typeof(Terminal), "TextPostProcess"), HarmonyPostfix]
        private static void Other(Terminal __instance, TerminalNode node, ref string __result)
        {
            if (!Plugin.Enabled.Value || node == null || __result == null || __result.Contains(OtherEntry)) return;
            var other = __instance.terminalNodes?.allKeywords?.FirstOrDefault(k => k != null && k.word == "other")?.specialKeywordResult;
            if (node != other) return;
            __result = __result.TrimEnd() + "\n\n" + OtherEntry + "\n\n";
        }

        [HarmonyPatch(typeof(StartOfRound), "Start"), HarmonyPostfix]
        private static void Start() => Net.Register();

        [HarmonyPatch(typeof(StartOfRound), "OnDestroy"), HarmonyPostfix]
        private static void Stop() => Net.Unregister();

    }
}
