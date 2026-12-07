using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace WesleysTapeTerminal
{
    public enum ListOrder { Alphabetical, Table }

    [BepInPlugin(Guid, "WesleysTapeTerminal", Version)]
    [BepInDependency("imabatby.lethallevelloader")]
    [BepInDependency("JacobG5.WesleyMoonScripts", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "wesleystapeterminal", Version = "0.2.0";
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> Enabled, ShowLocked;
        internal static ConfigEntry<int> ScrapValue;
        internal static ConfigEntry<ListOrder> Order;
        internal static string TablePath;

        private void Awake()
        {
            Log = Logger;
            Config.SaveOnConfigSet = false;
            Enabled = Config.Bind("General", "Enabled", true, "Turns the TAPE / TAPES terminal and chat commands on or off.");
            Order = Config.Bind("General", "ListOrder", ListOrder.Alphabetical, "Alphabetical: list sorted by moon name. Table: list follows the line order of WesleysTapeTerminal.tapes.txt.");
            ShowLocked = Config.Bind("General", "ShowLocked", true, "Show a ??? line in place of each locked tape.");
            ScrapValue = Config.Bind("General", "ScrapValue", 0, new ConfigDescription("Scrap value of a spawned tape copy (set by the host).", new AcceptableValueRange<int>(0, 10000)));
            Config.Save();
            Config.SaveOnConfigSet = true;
            TablePath = Path.Combine(Paths.ConfigPath, "WesleysTapeTerminal.tapes.txt");
            new Harmony(Guid).PatchAll(typeof(Patches));
            Log.LogInfo($"WesleysTapeTerminal {Version} loaded");
        }
    }
}
