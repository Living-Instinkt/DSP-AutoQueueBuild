using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace AutoQueueBuild
{
    /// <summary>
    /// Overlays each build-bar icon with the number of that building currently queued in the
    /// replicator and an ETA, so auto-queued crafts are visible while they build.
    ///
    /// Postfix on <c>UIBuildMenu._OnUpdate()</c> — the per-frame refresh that already rewrites
    /// <c>childNumTexts</c>. We create one small Text per button slot (12) once, then update it.
    /// </summary>
    [HarmonyPatch(typeof(UIBuildMenu))]
    internal static class BuildBarOverlayPatch
    {
        private const int Slots = 12;
        private static readonly Text[] Overlays = new Text[Slots];
        private static UIBuildMenu _boundTo;
        private static long _lastUpdateTick = long.MinValue;

        private static readonly Color OverlayColor = new Color(1f, 0.72f, 0.2f, 1f); // amber

        [HarmonyPostfix]
        [HarmonyPatch("_OnUpdate")]
        private static void OnUpdate_Postfix(UIBuildMenu __instance)
        {
            if (Plugin.Enabled == null || !Plugin.Enabled.Value) { HideAll(); return; }
            if (Plugin.ShowBarOverlay == null || !Plugin.ShowBarOverlay.Value) { HideAll(); return; }

            Player player = GameMain.mainPlayer;
            if (player == null || player.mecha == null || player.mecha.forge == null) { HideAll(); return; }

            EnsureOverlays(__instance);

            int cat = __instance.currentCategory;
            // Only building categories (1..9) carry a queue overlay - matches the vanilla count loop.
            if (cat < 1 || cat > 9) { HideAll(); return; }

            // Throttle recompute; the text persists between updates.
            // (Guard against the long.MinValue seed underflowing the delta on first run.)
            long tick = GameMain.gameTick;
            if (_lastUpdateTick != long.MinValue)
            {
                long delta = tick - _lastUpdateTick;
                if (delta >= 0 && delta < 6) return;
            }
            _lastUpdateTick = tick;

            ItemProto[,] protos = BuildMenuClickPatch.ProtosValue();
            if (protos == null) return;

            MechaForge forge = player.mecha.forge;
            int cols = protos.GetLength(1);

            for (int l = 0; l < Slots; l++)
            {
                Text t = Overlays[l];
                if (t == null) continue;

                ItemProto proto = (cat < protos.GetLength(0) && l < cols) ? protos[cat, l] : null;
                RecipeProto recipe = proto != null ? proto.handcraft : null;
                if (recipe == null) { t.text = ""; continue; }

                int queued = ForgeInfo.QueuedCrafts(forge, recipe.ID);
                if (queued <= 0) { t.text = ""; continue; }

                string time = ForgeInfo.FormatSeconds(ForgeInfo.SecondsUntilDone(forge, player.mecha, recipe.ID));
                t.text = time.Length > 0 ? ("+" + queued + " (" + time + ")") : ("+" + queued);

                if (Plugin.DebugLog != null && Plugin.DebugLog.Value && !_loggedShow)
                {
                    _loggedShow = true;
                    Plugin.Log.LogInfo("[overlay] slot " + l + " item " + proto.ID + " -> \"" + t.text.Replace("\n", " ") + "\"");
                }
            }
        }

        private static bool _loggedShow;

        /// <summary>Create (once) a small Text over each button slot, cloning font from childNumTexts.</summary>
        private static void EnsureOverlays(UIBuildMenu menu)
        {
            if (_boundTo == menu && Overlays[0] != null) return;

            if (_boundTo != menu)
            {
                for (int i = 0; i < Slots; i++) Overlays[i] = null;
                _boundTo = menu;
            }

            Text[] baseTexts = menu.childNumTexts;
            if (baseTexts == null) return;

            for (int l = 0; l < Slots && l < baseTexts.Length; l++)
            {
                if (Overlays[l] != null) continue;
                Text src = baseTexts[l];
                if (src == null || src.font == null) continue;

                // Fresh GameObject (not a clone) so no inherited components rewrite our text.
                var go = new GameObject("aqb-queue-overlay", typeof(RectTransform), typeof(CanvasRenderer));
                go.transform.SetParent(src.transform.parent, false);

                Text t = go.AddComponent<Text>();
                t.font = src.font;
                t.fontStyle = FontStyle.Bold;
                t.fontSize = Mathf.Max(2, src.fontSize - 1);
                t.color = OverlayColor;
                t.alignment = TextAnchor.LowerCenter;
                t.horizontalOverflow = HorizontalWrapMode.Overflow;
                t.verticalOverflow = VerticalWrapMode.Overflow;
                t.raycastTarget = false;
                t.text = "";

                // Sit just ABOVE the icon (pivot bottom + anchor top) so it never covers the art.
                var rt = (RectTransform)go.transform;
                rt.sizeDelta = new Vector2(90f, 18f);
                rt.anchorMin = new Vector2(0.5f, 1f);
                rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 0f);
                rt.anchoredPosition = new Vector2(0f, 2f);

                // Dark outline so it stays legible against any background.
                var outline = go.AddComponent<Outline>();
                outline.effectColor = new Color(0f, 0f, 0f, 0.9f);
                outline.effectDistance = new Vector2(1.2f, -1.2f);

                Overlays[l] = t;
            }

            if (Plugin.DebugLog != null && Plugin.DebugLog.Value && !_loggedCreate)
            {
                _loggedCreate = true;
                int made = 0;
                for (int i = 0; i < Slots; i++) if (Overlays[i] != null) made++;
                Plugin.Log.LogInfo("[overlay] created " + made + "/" + Slots + " overlay texts (baseTexts="
                    + (baseTexts != null ? baseTexts.Length.ToString() : "null") + ")");
            }
        }

        private static bool _loggedCreate;

        private static void HideAll()
        {
            for (int l = 0; l < Slots; l++)
                if (Overlays[l] != null) Overlays[l].text = "";
        }
    }
}
