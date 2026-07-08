using System.Collections.Generic;
using HarmonyLib;

namespace AutoQueueBuild
{
    /// <summary>
    /// When you keep placing a building after your inventory hits zero, the game marks each
    /// pending preview <c>EBuildCondition.NotEnoughItem</c> and the mecha stalls. This tops the
    /// replicator up to a small buffer of that building so construction can continue.
    ///
    /// Postfix on <c>PlayerAction_Build.GameTick(long)</c>: cheap checks first, then (throttled)
    /// query/queue via the game's own <c>PredictTaskCount</c> + <c>AddTask</c>.
    /// </summary>
    [HarmonyPatch(typeof(PlayerAction_Build))]
    internal static class PlacementCraftPatch
    {
        private static long _lastLogTick = long.MinValue;

        private static bool Dbg => Plugin.DebugLog != null && Plugin.DebugLog.Value;

        private static void Log(long tick, string msg)
        {
            if (!Dbg) return;
            // Throttle to ~once per 30 ticks so we don't flood the log.
            if (_lastLogTick != long.MinValue && tick - _lastLogTick >= 0 && tick - _lastLogTick < 30) return;
            _lastLogTick = tick;
            Plugin.Log.LogInfo("[placement] " + msg);
        }

        [HarmonyPostfix]
        [HarmonyPatch("GameTick")]
        private static void GameTick_Postfix(PlayerAction_Build __instance, long timei)
        {
            if (Plugin.Enabled == null || !Plugin.Enabled.Value) return;
            if (Plugin.PlacementCraft == null || !Plugin.PlacementCraft.Value) return;

            // Throttle: no need to re-plan every tick.
            int interval = Plugin.PlacementCheckInterval != null ? Plugin.PlacementCheckInterval.Value : 10;
            if (interval > 1 && timei % interval != 0) return;

            Player player = __instance.player;
            if (player == null || player.package == null) return;

            int handId = player.inhandItemId;
            if (handId <= 0) return;

            // Only act when you own NONE of the item in hand (the "placing on empty" case).
            int have = player.package.GetItemCount(handId);
            if (have > 0) return;

            BuildTool tool = __instance.activeTool ?? __instance.noneTool;
            List<BuildPreview> previews = tool != null ? tool.buildPreviews : null;

            // Is the player actually trying to place this item but short on materials?
            bool shortForHand = false;
            int notEnoughCount = 0;
            if (previews != null)
            {
                for (int i = 0; i < previews.Count; i++)
                {
                    BuildPreview p = previews[i];
                    if (p == null) continue;
                    if (p.condition == EBuildCondition.NotEnoughItem)
                    {
                        notEnoughCount++;
                        if (p.item != null && p.item.ID == handId) shortForHand = true;
                    }
                }
            }

            if (Dbg)
            {
                Log(timei, string.Format("hand={0} have=0 tool={1} previews={2} notEnough={3} shortForHand={4}",
                    handId, tool != null ? tool.GetType().Name : "null",
                    previews != null ? previews.Count : -1, notEnoughCount, shortForHand));
            }

            if (!shortForHand) return;

            ItemProto proto = LDB.items.Select(handId);
            RecipeProto recipe = proto != null ? proto.handcraft : null;
            if (recipe == null || !GameMain.history.RecipeUnlocked(recipe.ID))
            {
                Log(timei, "no unlocked handcraft recipe for item " + handId);
                return;
            }

            Mecha mecha = player.mecha;
            if (mecha == null || mecha.forge == null) return;

            int buffer = Plugin.PlacementBuffer != null ? Plugin.PlacementBuffer.Value : 5;
            int want = buffer - ForgeInfo.QueuedCrafts(mecha.forge, recipe.ID);
            if (want <= 0) return;

            // How many can we actually afford right now (recursive feasibility)?
            int affordable = mecha.forge.PredictTaskCount(recipe.ID, want);
            if (affordable > want) affordable = want;
            if (affordable <= 0)
            {
                Log(timei, "recipe " + recipe.ID + " wanted " + want + " but affordable=0 (missing raw mats)");
                return;
            }

            ForgeTask task = mecha.forge.AddTask(recipe.ID, affordable);
            if (Plugin.DebugLog != null && Plugin.DebugLog.Value)
                Plugin.Log.LogInfo("[placement] queued " + affordable + " x recipe " + recipe.ID
                    + " (task=" + (task != null ? "ok" : "null") + ")");
        }
    }
}
