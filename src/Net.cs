using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace WesleysTapeTerminal
{
    internal static class Net
    {
        private const string Req = "WTT.Req", Res = "WTT.Res", Val = "WTT.Val";
        private static readonly Dictionary<ulong, float> lastSpawn = new Dictionary<ulong, float>();
        private static float pendingSince = -1;
        private static bool hostHasMod;
        private static CustomMessagingManager registered;

        private static readonly FieldInfo grabbing = AccessTools.Field(typeof(PlayerControllerB), "currentlyGrabbingObject");
        private static readonly FieldInfo invalidated = AccessTools.Field(typeof(PlayerControllerB), "grabInvalidated");
        private static readonly FieldInfo grabRoutine = AccessTools.Field(typeof(PlayerControllerB), "grabObjectCoroutine");
        private static readonly FieldInfo throwing = AccessTools.Field(typeof(PlayerControllerB), "throwingObject");
        private static readonly FieldInfo dropping = AccessTools.Field(typeof(PlayerControllerB), "waitingToDropItem");
        private static readonly FieldInfo switched = AccessTools.Field(typeof(PlayerControllerB), "timeSinceSwitchingSlots");
        private static readonly MethodInfo firstEmpty = AccessTools.Method(typeof(PlayerControllerB), "FirstEmptyItemSlot");
        private static readonly MethodInfo specialGrab = AccessTools.Method(typeof(PlayerControllerB), "SetSpecialGrabAnimationBool");
        private static readonly MethodInfo grabRpc = AccessTools.Method(typeof(PlayerControllerB), "GrabObjectServerRpc");
        private static readonly MethodInfo grabObject = AccessTools.Method(typeof(PlayerControllerB), "GrabObject");
        private static readonly MethodInfo addChat = AccessTools.Method(typeof(HUDManager), "AddChatMessage");

        private static NetworkManager Nm => NetworkManager.Singleton;
        private static bool IsServer => Nm != null && Nm.IsServer;

        private static int FirstEmpty(PlayerControllerB p, GrabbableObject g) => (int)firstEmpty.Invoke(p, new object[] { g });

        internal static void Say(string msg, bool chat)
        {
            var hud = HUDManager.Instance;
            if (hud == null || string.IsNullOrEmpty(msg)) return;
            var p = StartOfRound.Instance?.localPlayerController;
            var term = p != null && p.inTerminalMenu ? UnityEngine.Object.FindObjectOfType<Terminal>() : null;
            if (term != null)
            {
                var node = ScriptableObject.CreateInstance<TerminalNode>();
                node.displayText = msg.TrimEnd() + "\n\n";
                node.clearPreviousText = false;
                term.LoadNewNode(node);
                return;
            }
            if (addChat != null)
                foreach (var line in msg.Split('\n').Select(l => l.TrimEnd()).Where(l => l != "")) addChat.Invoke(hud, new object[] { line, "", -1, false });
        }

        internal static void Register()
        {
            var cm = Nm?.CustomMessagingManager;
            if (cm == null || cm == registered) return;
            registered = cm;
            hostHasMod = IsServer;
            pendingSince = -1;
            lastSpawn.Clear();
            cm.RegisterNamedMessageHandler(Req, OnReq);
            cm.RegisterNamedMessageHandler(Res, OnRes);
            cm.RegisterNamedMessageHandler(Val, OnVal);
        }

        internal static void Unregister()
        {
            var cm = registered;
            registered = null;
            if (cm == null) return;
            foreach (var n in new[] { Req, Res, Val }) try { cm.UnregisterNamedMessageHandler(n); } catch { }
        }

        private static void Send(string name, ulong to, Action<FastBufferWriter> write)
        {
            var cm = Nm?.CustomMessagingManager;
            if (cm == null) return;
            var w = new FastBufferWriter(256, Allocator.Temp, 4096);
            try { write(w); cm.SendNamedMessage(name, to, w, NetworkDelivery.ReliableSequenced); }
            finally { w.Dispose(); }
        }

        private static void SendAll(string name, Action<FastBufferWriter> write)
        {
            var cm = Nm?.CustomMessagingManager;
            if (cm == null) return;
            var w = new FastBufferWriter(256, Allocator.Temp, 4096);
            try { write(w); cm.SendNamedMessageToAll(name, w, NetworkDelivery.ReliableSequenced); }
            finally { w.Dispose(); }
        }

        private static string CantGrab(PlayerControllerB p, Item item)
        {
            if (p == null || p.isPlayerDead || !p.isPlayerControlled) return "You can't carry a tape right now.";
            if (!GameNetworkManager.Instance.gameHasStarted && !item.canBeGrabbedBeforeGameStart) return "Items can't be picked up before the game starts.";
            if (p.twoHanded) return "Drop your two-handed item first.";
            if (FirstEmpty(p, item.spawnPrefab.GetComponent<GrabbableObject>()) == -1) return "No free inventory slot. Nothing spawned.";
            return null;
        }

        internal static string Request(Tape t, bool chat)
        {
            var p = StartOfRound.Instance?.localPlayerController;
            string no = CantGrab(p, t.Item);
            if (no != null) return no;
            float now = Time.realtimeSinceStartup;
            if (pendingSince >= 0 && now - pendingSince < 5f) return "Still waiting for the last tape.";
            if (IsServer) return Spawn(p, Tapes.Spaced(t.ItemName), chat) ?? $"Spawning {t.Label}...";
            pendingSince = now;
            Send(Req, NetworkManager.ServerClientId, w => { w.WriteValueSafe(Tapes.Spaced(t.ItemName)); w.WriteValueSafe(chat); });
            p.StartCoroutine(Timeout(now, chat));
            return $"Spawning {t.Label}...";
        }

        private static IEnumerator Timeout(float started, bool chat)
        {
            yield return new WaitForSecondsRealtime(4f);
            if (pendingSince != started) yield break;
            pendingSince = -1;
            Say(hostHasMod ? "No answer from the host. Try again." : "No answer from the host. The host needs WesleysTapeTerminal.", chat);
        }

        private static void OnReq(ulong sender, FastBufferReader r)
        {
            if (!IsServer) return;
            r.ReadValueSafe(out string item);
            r.ReadValueSafe(out bool chat);
            var p = StartOfRound.Instance?.allPlayerScripts?.FirstOrDefault(x => x != null && x.isPlayerControlled && x.actualClientId == sender);
            string err = p == null ? "You can't carry a tape right now." : Spawn(p, item, chat);
            if (err != null) Send(Res, sender, w => { w.WriteValueSafe(false); w.WriteValueSafe(0UL); w.WriteValueSafe(err); w.WriteValueSafe(chat); });
        }

        private static string Spawn(PlayerControllerB p, string itemKey, bool chat)
        {
            ulong id = p.actualClientId;
            if (!Plugin.Enabled.Value) return "Videotape spawning is off on the host.";
            if (p.isPlayerDead) return "You can't carry a tape right now.";
            if (lastSpawn.TryGetValue(id, out float last) && Time.realtimeSinceStartup - last < 2f) return "Wait a moment before the next tape.";
            var tape = Tapes.All.FirstOrDefault(t => Tapes.Spaced(t.ItemName) == itemKey);
            if (tape == null) return "The host's tape table doesn't have that tape.";
            if (!Tapes.Unlocked(tape)) return "That tape isn't unlocked yet.";
            lastSpawn[id] = Time.realtimeSinceStartup;
            var sor = StartOfRound.Instance;
            bool inShip = p.isInHangarShipRoom;
            var go = UnityEngine.Object.Instantiate(tape.Item.spawnPrefab, p.transform.position + Vector3.up * 0.5f, Quaternion.identity, inShip ? sor.elevatorTransform : sor.propsContainer);
            var g = go.GetComponent<GrabbableObject>();
            var no = go.GetComponent<NetworkObject>();
            if (g == null || no == null) { UnityEngine.Object.Destroy(go); return "That item can't be spawned."; }
            g.fallTime = 0f;
            g.isInFactory = p.isInsideFactory;
            g.isInElevator = inShip;
            g.isInShipRoom = inShip;
            no.Spawn();
            int value = Plugin.ScrapValue.Value;
            g.SetScrapValue(value);
            SendAll(Val, w => { w.WriteValueSafe(no.NetworkObjectId); w.WriteValueSafe(value); w.WriteValueSafe(inShip); w.WriteValueSafe(g.isInFactory); });
            if (id == Nm.LocalClientId) p.StartCoroutine(Grab(p, no.NetworkObjectId, chat));
            else Send(Res, id, w => { w.WriteValueSafe(true); w.WriteValueSafe(no.NetworkObjectId); w.WriteValueSafe(""); w.WriteValueSafe(chat); });
            return null;
        }

        private static void OnRes(ulong sender, FastBufferReader r)
        {
            if (IsServer || sender != NetworkManager.ServerClientId) return;
            r.ReadValueSafe(out bool ok);
            r.ReadValueSafe(out ulong obj);
            r.ReadValueSafe(out string msg);
            r.ReadValueSafe(out bool chat);
            hostHasMod = true;
            pendingSince = -1;
            var p = StartOfRound.Instance?.localPlayerController;
            if (!ok) Say(msg, chat);
            else if (p != null) p.StartCoroutine(Grab(p, obj, chat));
        }

        private static void OnVal(ulong sender, FastBufferReader r)
        {
            if (IsServer || sender != NetworkManager.ServerClientId) return;
            r.ReadValueSafe(out ulong obj);
            r.ReadValueSafe(out int value);
            r.ReadValueSafe(out bool inShip);
            r.ReadValueSafe(out bool inFactory);
            if (!Nm.SpawnManager.SpawnedObjects.TryGetValue(obj, out var no) || !no.TryGetComponent<GrabbableObject>(out var g)) return;
            g.SetScrapValue(value);
            g.isInFactory = inFactory;
            g.isInElevator = inShip;
            g.isInShipRoom = inShip;
            if (inShip && !no.AutoObjectParentSync && StartOfRound.Instance != null && !g.isHeld) g.transform.SetParent(StartOfRound.Instance.elevatorTransform, true);
        }

        private static bool Busy(PlayerControllerB p) =>
            p.inTerminalMenu || p.isTypingChat || p.inSpecialMenu || p.quickMenuManager.isMenuOpen || p.isGrabbingObjectAnimation || p.inSpecialInteractAnimation
            || (bool)throwing.GetValue(p) || p.IsInspectingItem || p.inAnimationWithEnemy != null || p.jetpackControls || p.disablingJetpackControls
            || StartOfRound.Instance.suckingPlayersOutOfShip || p.activatingItem || (bool)dropping.GetValue(p) || (float)switched.GetValue(p) < 0.2f;

        private static IEnumerator Grab(PlayerControllerB p, ulong obj, bool chat)
        {
            NetworkObject no = null;
            for (float t = 0; t < 5f && !Nm.SpawnManager.SpawnedObjects.TryGetValue(obj, out no); t += Time.deltaTime) yield return null;
            var g = no != null ? no.GetComponent<GrabbableObject>() : null;
            if (g == null) { Say("The tape didn't arrive.", chat); yield break; }
            for (float t = 0; t < 120f && !p.isPlayerDead && Busy(p); t += Time.deltaTime) yield return null;
            if (g == null) yield break;
            string name = g.itemProperties.itemName;
            if (p.isPlayerDead || !p.isPlayerControlled || Busy(p) || g.isHeld || g.isPocketed || p.twoHanded || p.sinkingValue > 0.73f || FirstEmpty(p, g) == -1)
            {
                Say($"{name} was left on the floor.", chat);
                yield break;
            }
            grabbing.SetValue(p, g);
            invalidated.SetValue(p, false);
            g.InteractItem();
            if (!g.grabbable || FirstEmpty(p, g) == -1)
            {
                grabbing.SetValue(p, null);
                Say($"{name} was left on the floor.", chat);
                yield break;
            }
            var a = p.playerBodyAnimator;
            a.SetBool("GrabInvalidated", false);
            a.SetBool("GrabValidated", false);
            a.SetBool("cancelHolding", false);
            a.ResetTrigger("Throw");
            specialGrab.Invoke(p, new object[] { true, null });
            p.isGrabbingObjectAnimation = true;
            p.cursorIcon.enabled = false;
            p.cursorTip.text = "";
            p.twoHanded = g.itemProperties.twoHanded;
            p.carryWeight = Mathf.Clamp(p.carryWeight + (g.itemProperties.weight - 1f), 1f, 10f);
            StartOfRound.Instance.SendChangedWeightEvent();
            p.grabObjectAnimationTime = g.itemProperties.grabAnimationTime > 0f ? g.itemProperties.grabAnimationTime : 0.4f;
            grabRpc.Invoke(p, new object[] { (NetworkObjectReference)g.NetworkObject });
            if (grabRoutine.GetValue(p) is Coroutine c) p.StopCoroutine(c);
            grabRoutine.SetValue(p, p.StartCoroutine((IEnumerator)grabObject.Invoke(p, null)));
            Say($"{name} added to your inventory.", chat);
        }
    }
}
