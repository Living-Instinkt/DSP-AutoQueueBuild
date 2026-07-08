using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AutoQueueBuild
{
    /// <summary>
    /// Prefix on <c>UIBuildMenu.OnChildButtonClick(int)</c> — the handler for the bottom
    /// build bar (both mouse clicks and the number-key shortcuts route through it).
    ///
    /// Vanilla behaviour for an item you own zero of (Assembly-CSharp, OnChildButtonClick):
    ///
    ///     if (player.package.GetItemCount(iD) &lt;= 0 &amp;&amp; (currentCategory != 9 || index != 1))
    ///     {
    ///         if (!flag) { warningSystem.Broadcast(InsufficientMaterials); UIRealtimeTip.Popup("Insufficient materials"); }
    ///         return;            // &lt;-- refuses to select the building
    ///     }
    ///
    /// We intercept ONLY that zero-inventory case: if the building's full handcraft tree is
    /// affordable from current inventory we queue it and swallow the click; otherwise we defer
    /// to the stock handler so the player still gets correct "insufficient materials" feedback.
    /// </summary>
    [HarmonyPatch(typeof(UIBuildMenu))]
    internal static class BuildMenuClickPatch
    {
        // protos is a PRIVATE STATIC ItemProto[16, 13] on UIBuildMenu.
        private static readonly FieldInfo ProtosField = AccessTools.Field(typeof(UIBuildMenu), "protos");

        /// Shared accessor for the private static build-menu proto grid.
        internal static ItemProto[,] ProtosValue() => ProtosField.GetValue(null) as ItemProto[,];

        // Private instance fields used for the stock double-click-opens-replicator behaviour.
        private static readonly AccessTools.FieldRef<UIBuildMenu, int> DblClickIndexRef =
            AccessTools.FieldRefAccess<UIBuildMenu, int>("dblClickIndex");
        private static readonly AccessTools.FieldRef<UIBuildMenu, double> DblClickTimeRef =
            AccessTools.FieldRefAccess<UIBuildMenu, double>("dblClickTime");

        // Same constant the game uses for its double-click window.
        private const double DoubleClickWindow = 0.33000001311302185;

        [HarmonyPrefix]
        [HarmonyPatch("OnChildButtonClick")]
        // Return true => run the original method unchanged. Return false => we handled it.
        private static bool OnChildButtonClick_Prefix(UIBuildMenu __instance, int index)
        {
            if (Plugin.Enabled == null || !Plugin.Enabled.Value)
                return true;

            Player player = GameMain.mainPlayer;
            if (player == null || player.package == null)
                return true;

            // Resolve the clicked building proto exactly as the game does.
            if (!(ProtosField.GetValue(null) is ItemProto[,] protos))
                return true;

            int cat = __instance.currentCategory;
            if (cat < 0 || cat >= protos.GetLength(0) || index < 0 || index >= protos.GetLength(1))
                return true;

            ItemProto proto = protos[cat, index];
            if (proto == null)
                return true;

            int itemId = proto.ID;

            // Respect the same unlock gate the original applies before acting.
            if (!__instance.showButtonsAnyways && !GameMain.history.ItemUnlocked(itemId))
                return true;

            // Only diverge from vanilla when you own NONE of the item. If you have any,
            // the stock handler selects it into your hand as usual.
            if (player.package.GetItemCount(itemId) > 0)
                return true;

            // Foundation auto-fill special case (category 9, index 1) — leave to the game.
            if (cat == 9 && index == 1)
                return true;

            // Preserve stock double-click (opens the replicator focused on the item).
            bool isDoubleClick = index == DblClickIndexRef(__instance)
                                 && GameMain.gameTime - DblClickTimeRef(__instance) < DoubleClickWindow;
            if (isDoubleClick)
                return true;

            // The handcraft recipe that produces this building.
            RecipeProto recipe = proto.handcraft;
            if (recipe == null || !GameMain.history.RecipeUnlocked(recipe.ID))
                return true; // genuinely uncraftable -> let vanilla say "insufficient materials"

            Mecha mecha = player.mecha;
            if (mecha == null || mecha.forge == null)
                return true;

            // How many to queue this click: Shift = 5, Ctrl = 1, plain = CraftsPerClick.
            int crafts = CraftsForClick();

            // AddTask runs the game's own recursive feasibility test; PredictTaskCount tells us
            // the most we can actually afford right now so a Shift-click for 5 still adds what it
            // can instead of failing outright.
            MechaForge forge = mecha.forge;
            int queuedBefore = ForgeInfo.QueuedCrafts(forge, recipe.ID);
            int affordable = forge.PredictTaskCount(recipe.ID, crafts);
            if (affordable > crafts) affordable = crafts;
            if (affordable > 0)
                forge.AddTask(recipe.ID, affordable);

            int queuedNow = ForgeInfo.QueuedCrafts(forge, recipe.ID);

            // Nothing queued and can't afford one -> let vanilla show "insufficient materials".
            if (queuedNow <= 0)
                return true;

            // Handled. Keep the double-click timer coherent so a quick second click still opens
            // the replicator, matching stock feel.
            DblClickIndexRef(__instance) = index;
            DblClickTimeRef(__instance) = GameMain.gameTime;

            // Re-show the tip at the cursor on every click, with the current total build time.
            if (Plugin.ShowTip == null || Plugin.ShowTip.Value)
            {
                string secs = ForgeInfo.FormatSeconds(ForgeInfo.SecondsUntilDone(forge, mecha, recipe.ID));
                string label = (queuedNow > queuedBefore) ? "Added to queue" : "In queue";
                ShowTipAtCursor(secs.Length > 0 ? (label + " (" + secs + ")") : label);
            }

            if (Plugin.PlaySound == null || Plugin.PlaySound.Value)
                VFAudio.Create("build-menu-child", null, Vector3.zero, false, 0, -1, -1L).Play();

            return false; // skip original -> suppresses the vanilla "insufficient materials" spam
        }

        private static int CraftsForClick()
        {
            if (VFInput.shift)
                return Plugin.ShiftClickCrafts != null ? Mathf.Max(1, Plugin.ShiftClickCrafts.Value) : 5;
            if (VFInput.control)
                return Plugin.CtrlClickCrafts != null ? Mathf.Max(1, Plugin.CtrlClickCrafts.Value) : 1;
            return Plugin.CraftsPerClick != null ? Mathf.Max(1, Plugin.CraftsPerClick.Value) : 1;
        }

        /// <summary>Show a realtime tip at the mouse cursor (nudged up so it clears the build bar).</summary>
        private static void ShowTipAtCursor(string text)
        {
            UIGame uiGame = UIRoot.instance != null ? UIRoot.instance.uiGame : null;
            if (uiGame == null || uiGame.generalTips == null)
            {
                UIRealtimeTip.Popup(text, false, 0);
                return;
            }
            Rect r = uiGame.generalTips.panelRect;
            float x = Input.mousePosition.x / Screen.width * r.width;
            float y = Input.mousePosition.y / Screen.height * r.height + 40f; // above the cursor
            UIRealtimeTip.Popup(text, new Vector2(x, y), false);
        }
    }
}
