using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using LethalLevelLoader;
using UnityEngine;

namespace WesleysTapeTerminal
{
    internal class Tape
    {
        public string Moon, Name, ItemName;
        public Item Item;
        public ExtendedLevel Level;
        public string Label => Name == "" ? Moon : $"{Moon} ({Name})";
    }

    internal static class Tapes
    {
        private static List<Tape> table = new List<Tape>();
        private static DateTime stamp;
        private static int levelCount, itemCount;
        internal static int Skipped;
        private static readonly Type cassette = AccessTools.TypeByName("WesleyMoonScripts.Components.LevelCassetteItem");
        private static readonly FieldInfo sceneField = cassette != null ? AccessTools.Field(cassette, "LevelSceneName") : null;
        private static readonly FieldInfo unlockField = cassette != null ? AccessTools.Field(cassette, "unlockLevel") : null;
        private static readonly FieldInfo loaderField = cassette != null ? AccessTools.Field(cassette, "LoaderName") : null;

        internal static string Spaced(string s)
        {
            var b = new StringBuilder();
            foreach (char c in (s ?? "").ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c)) b.Append(c);
                else if (char.IsWhiteSpace(c) && b.Length > 0 && b[b.Length - 1] != ' ') b.Append(' ');
            }
            return b.ToString().Trim();
        }

        internal static string Key(string s)
        {
            string k = Spaced(s);
            foreach (var suf in new[] { " videotape", " tape" })
                if (k.EndsWith(suf, StringComparison.Ordinal) && k.Length > suf.Length) { k = k.Substring(0, k.Length - suf.Length); break; }
            return k.Replace(" ", "");
        }

        private static List<Item> Items => StartOfRound.Instance?.allItemsList?.itemsList ?? new List<Item>();

        internal static List<Tape> All
        {
            get
            {
                if (!File.Exists(Plugin.TablePath)) WriteDefault();
                if (!File.Exists(Plugin.TablePath)) return table;
                var t = File.GetLastWriteTimeUtc(Plugin.TablePath);
                int lc = PatchedContent.ExtendedLevels.Count, ic = Items.Count;
                if (t != stamp || lc != levelCount || ic != itemCount) { stamp = t; levelCount = lc; itemCount = ic; Read(); }
                return table;
            }
        }

        private static bool Unlocks(Item item, ExtendedLevel level)
        {
            var c = cassette != null ? item?.spawnPrefab?.GetComponent(cassette) : null;
            return c != null && loaderField.GetValue(c) as string == "Galetry" && unlockField.GetValue(c) is true && (level == null || level.SelectableLevel?.sceneName == sceneField.GetValue(c) as string);
        }

        private static void Read()
        {
            table = new List<Tape>();
            Skipped = 0;
            string[] lines;
            try { lines = File.ReadAllLines(Plugin.TablePath); }
            catch (Exception e) { Plugin.Log.LogWarning($"Can't read {Plugin.TablePath}: {e.Message}"); return; }
            for (int n = 0; n < lines.Length; n++)
            {
                string line = lines[n].Trim();
                if (line == "" || line.StartsWith("#", StringComparison.Ordinal)) continue;
                void Bad(string why) { Skipped++; Plugin.Log.LogWarning($"tapes.txt line {n + 1} skipped ({why}): {line}"); }
                var f = line.Split('|').Select(x => x.Trim()).ToArray();
                if (f.Length != 3 || f[0] == "" || f[2] == "") { Bad("needs: Moon | Tape name | Item"); continue; }
                var level = PatchedContent.ExtendedLevels.FirstOrDefault(l => Key(l.NumberlessPlanetName) == Key(f[0]));
                if (level == null) { Bad("unknown moon"); continue; }
                var named = Items.Where(i => i != null && i.spawnPrefab != null && Spaced(i.itemName) == Spaced(f[2])).ToList();
                if (named.Count == 0) named = Items.Where(i => i != null && i.spawnPrefab != null && Spaced(i.name) == Spaced(f[2])).ToList();
                var item = named.FirstOrDefault(i => Unlocks(i, level)) ?? named.FirstOrDefault();
                if (item == null) { Bad("item not found"); continue; }
                string name = Key(f[1]) == Key(level.NumberlessPlanetName) ? "" : f[1];
                if (table.Any(x => x.Level == level)) { Bad("duplicate moon"); continue; }
                if (name != "" && table.Any(x => x.Name != "" && Key(x.Name) == Key(name))) { Bad("duplicate tape name"); continue; }
                if (name != "" && PatchedContent.ExtendedLevels.Any(l => l != level && Key(l.NumberlessPlanetName) == Key(name))) { Bad("tape name is another moon's name"); continue; }
                if (table.Any(x => x.Item == item)) { Bad("duplicate item"); continue; }
                table.Add(new Tape { Moon = level.NumberlessPlanetName, Name = name, ItemName = item.itemName, Item = item, Level = level });
            }
            Plugin.Log.LogInfo($"Tape table: {table.Count} tapes, {Skipped} lines skipped");
        }

        private static void WriteDefault()
        {
            if (Items.Count == 0 || PatchedContent.ExtendedLevels.Count == 0) return;
            var rows = Discover();
            if (rows.Count == 0)
            {
                using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("tapes.txt");
                using var r = new StreamReader(s);
                rows = r.ReadToEnd().Split('\n').Select(l => l.Split('|').Select(x => x.Trim()).ToArray()).Where(f => f.Length == 3).ToList();
                Plugin.Log.LogWarning("No videotape items found in the game, writing the built-in tape table.");
            }
            rows = rows.OrderBy(f => f[0], StringComparer.OrdinalIgnoreCase).ToList();
            int w0 = rows.Max(f => f[0].Length), w1 = Math.Max(9, rows.Max(f => f[1].Length));
            var sb = new StringBuilder();
            sb.AppendLine("# Moon | Tape name (empty = same as moon) | Item to spawn (item name as scanned in game)");
            sb.AppendLine("# Edit freely; changes apply on the next TAPE / TAPES command. Delete this file to get the defaults back.");
            foreach (var f in rows) sb.AppendLine($"{f[0].PadRight(w0)} | {f[1].PadRight(w1)} | {f[2]}");
            try { File.WriteAllText(Plugin.TablePath, sb.ToString()); }
            catch (Exception e) { Plugin.Log.LogWarning($"Can't write {Plugin.TablePath}: {e.Message}"); }
        }

        private static List<string[]> Discover()
        {
            var rows = new List<string[]>();
            if (cassette == null) return rows;
            foreach (var item in Items)
            {
                if (!Unlocks(item, null)) continue;
                string sc = sceneField.GetValue(item.spawnPrefab.GetComponent(cassette)) as string;
                var level = PatchedContent.ExtendedLevels.FirstOrDefault(l => l.SelectableLevel != null && l.SelectableLevel.sceneName == sc);
                if (level == null || rows.Any(r => Key(r[0]) == Key(level.NumberlessPlanetName))) continue;
                string name = item.itemName ?? "";
                if (Spaced(name).EndsWith(" videotape", StringComparison.Ordinal)) name = name.Substring(0, name.Length - " videotape".Length).Trim();
                rows.Add(new[] { level.NumberlessPlanetName, Key(name) == Key(level.NumberlessPlanetName) ? "" : name, item.itemName });
            }
            var roart = PatchedContent.ExtendedLevels.FirstOrDefault(l => Key(l.NumberlessPlanetName) == "roart");
            var bury = Items.FirstOrDefault(i => i != null && i.spawnPrefab != null && Key(i.itemName) == "burythechild");
            if (roart != null && bury != null && !rows.Any(r => Key(r[0]) == "roart")) rows.Add(new[] { roart.NumberlessPlanetName, "Bury the child", bury.itemName });
            return rows;
        }

        internal static bool Unlocked(Tape t) => !t.Level.IsRouteLocked;

        internal static List<Tape> Ordered()
        {
            var l = All.AsEnumerable();
            return (Plugin.Order.Value == ListOrder.Alphabetical ? l.OrderBy(t => t.Moon, StringComparer.OrdinalIgnoreCase) : l).ToList();
        }

        internal static List<Tape> Listed() => Ordered().Where(Unlocked).ToList();

        internal static List<(string key, object target)> Keys()
        {
            var keys = new List<(string, object)>();
            var tapes = All;
            foreach (var t in Listed().Concat(tapes.Where(x => !Unlocked(x))))
            {
                keys.Add((Key(t.Moon), t));
                if (t.Name != "") keys.Add((Key(t.Name), t));
            }
            foreach (var l in PatchedContent.ExtendedLevels)
                if (!l.IsRouteHidden && !tapes.Any(t => t.Level == l)) keys.Add((Key(l.NumberlessPlanetName), l));
            return keys.Where(k => k.Item1 != "").ToList();
        }

        internal static object Resolve(string q, List<(string key, object target)> keys)
        {
            if (q == "") return null;
            foreach (var k in keys) if (k.key == q) return k.target;
            if (q.Length < 3) return null;
            foreach (var k in keys) if (k.key.StartsWith(q, StringComparison.Ordinal)) return k.target;
            return null;
        }

        internal static object Find(string q, List<(string key, object target)> keys, List<Tape> ordered)
        {
            if (int.TryParse(q, out int n) && n >= 1 && n <= ordered.Count) return ordered[n - 1];
            return Resolve(q, keys);
        }

        internal static string List(bool chat)
        {
            var ordered = Ordered();
            int unlocked = ordered.Count(Unlocked);
            bool show = Plugin.ShowLocked.Value;
            var sb = new StringBuilder();
            if (chat)
            {
                var items = ordered.Where(t => show || Unlocked(t)).Select(t => Unlocked(t) ? t.Moon : "???").ToList();
                sb.Append($"Tapes {unlocked}/{ordered.Count}: ").Append(items.Count > 0 ? string.Join(", ", items) : "none");
                if (ordered.Count == 0) sb.Append(" (no tape table, check BepInEx/config/WesleysTapeTerminal.tapes.txt)");
                if (Skipped > 0) sb.Append($" ({Skipped} table lines skipped, see log)");
                return sb.ToString();
            }
            sb.AppendLine($"VIDEOTAPES ({unlocked}/{ordered.Count} unlocked)").AppendLine();
            if (ordered.Count == 0) sb.AppendLine("No videotapes found. Check BepInEx/config/WesleysTapeTerminal.tapes.txt.");
            for (int i = 0; i < ordered.Count; i++)
            {
                var t = ordered[i];
                if (Unlocked(t)) sb.AppendLine($"{i + 1,2}  {t.Label}");
                else if (show) sb.AppendLine($"{i + 1,2}  ???");
            }
            sb.AppendLine().AppendLine("\"TAPE [name]\" puts a tape in a free slot.");
            if (Skipped > 0) sb.AppendLine($"{Skipped} table lines skipped, see the BepInEx log.");
            return sb.ToString();
        }
    }
}
