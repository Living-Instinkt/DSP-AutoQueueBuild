using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace AutoQueueBuild
{
    /// <summary>
    /// Clicking a building in the bottom build bar that you own zero of will, if the full
    /// craft tree is affordable from your current inventory, queue it into the mecha
    /// replicator instead of just flashing "insufficient materials".
    ///
    /// The recursion, feasibility check, material reservation and refund-on-cancel are all
    /// done by the game's own <c>MechaForge.AddTask</c>; this plugin is only the trigger.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.livinginstinkt.dsp.autoqueuebuild";
        public const string Name = "AutoQueueBuild";
        public const string Version = "1.1.2";

        internal static ManualLogSource Log;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<int> CraftsPerClick;
        internal static ConfigEntry<int> ShiftClickCrafts;
        internal static ConfigEntry<int> CtrlClickCrafts;
        internal static ConfigEntry<bool> ShowTip;
        internal static ConfigEntry<bool> PlaySound;

        // Placement-time auto-craft (running dry mid-build).
        internal static ConfigEntry<bool> PlacementCraft;
        internal static ConfigEntry<int> PlacementBuffer;
        internal static ConfigEntry<int> PlacementCheckInterval;

        // Build-bar icon overlay (queued quantity + ETA).
        internal static ConfigEntry<bool> ShowBarOverlay;

        // Diagnostics.
        internal static ConfigEntry<bool> DebugLog;

        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;

            Enabled = Config.Bind(
                "General", "Enabled", true,
                "Master switch. When off, the build bar behaves exactly like vanilla.");

            CraftsPerClick = Config.Bind(
                "General", "CraftsPerClick", 1,
                new ConfigDescription(
                    "How many handcraft executions to queue per plain click (1 = one craft of the building).",
                    new AcceptableValueRange<int>(1, 100)));

            CtrlClickCrafts = Config.Bind(
                "General", "CtrlClickCrafts", 1,
                new ConfigDescription(
                    "How many to queue on Ctrl+click.",
                    new AcceptableValueRange<int>(1, 100)));

            ShiftClickCrafts = Config.Bind(
                "General", "ShiftClickCrafts", 5,
                new ConfigDescription(
                    "How many to queue on Shift+click.",
                    new AcceptableValueRange<int>(1, 100)));

            ShowTip = Config.Bind(
                "Feedback", "ShowTip", true,
                "Show an on-screen tip when a build is queued to the replicator.");

            PlaySound = Config.Bind(
                "Feedback", "PlaySound", true,
                "Play the build-menu click sound when a build is queued.");

            PlacementCraft = Config.Bind(
                "Placement", "AutoCraftWhilePlacing", false,
                "OPT-IN. When true, running out of a building mid-placement auto-queues more (up to PlacementBuffer) so you can keep building. Off by default; the build-bar click is the only automatic queue.");

            PlacementBuffer = Config.Bind(
                "Placement", "PlacementBuffer", 5,
                new ConfigDescription(
                    "How many of the building to keep queued in the replicator while placing on empty inventory.",
                    new AcceptableValueRange<int>(1, 50)));

            PlacementCheckInterval = Config.Bind(
                "Placement", "CheckIntervalTicks", 10,
                new ConfigDescription(
                    "Game ticks between placement top-up checks (higher = less frequent, cheaper).",
                    new AcceptableValueRange<int>(1, 60)));

            ShowBarOverlay = Config.Bind(
                "UI", "ShowBarOverlay", true,
                "Show queued quantity and build ETA on the build-bar icons.");

            DebugLog = Config.Bind(
                "Debug", "DebugLog", false,
                "Verbose diagnostic logging to the BepInEx console/log. Leave off for normal play.");

            _harmony = new Harmony(Guid);
            _harmony.PatchAll();

            Log.LogInfo($"{Name} v{Version} loaded.");
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
            _harmony = null;
        }
    }
}
