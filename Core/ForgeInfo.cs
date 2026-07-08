using System.Collections.Generic;
using UnityEngine;

namespace AutoQueueBuild
{
    /// <summary>
    /// Read-only queries against the mecha replicator (<c>MechaForge</c>) for a specific recipe.
    /// </summary>
    internal static class ForgeInfo
    {
        /// <summary>Top-level crafts of <paramref name="recipeId"/> still queued (sum of task counts).</summary>
        internal static int QueuedCrafts(MechaForge forge, int recipeId)
        {
            List<ForgeTask> tasks = forge?.tasks;
            if (tasks == null) return 0;

            int total = 0;
            for (int i = 0; i < tasks.Count; i++)
            {
                ForgeTask t = tasks[i];
                if (t != null && t.parentTaskIndex < 0 && t.recipeId == recipeId)
                    total += t.count;
            }
            return total;
        }

        /// <summary>
        /// Seconds until the last queued craft of <paramref name="recipeId"/> finishes.
        /// Mirrors <c>MechaForge.GameTick</c>'s totalTime maths: the queue is FIFO (tasks[0]
        /// first), so ETA is the cumulative remaining ticks of tasks[0..lastForRecipe].
        /// </summary>
        internal static float SecondsUntilDone(MechaForge forge, Mecha mecha, int recipeId)
        {
            List<ForgeTask> tasks = forge?.tasks;
            if (tasks == null || mecha == null) return 0f;

            int lastIdx = -1;
            for (int i = 0; i < tasks.Count; i++)
            {
                ForgeTask t = tasks[i];
                if (t != null && t.parentTaskIndex < 0 && t.recipeId == recipeId)
                    lastIdx = i;
            }
            if (lastIdx < 0) return 0f;

            double ticks = 0.0;
            for (int i = 0; i <= lastIdx && i < tasks.Count; i++)
            {
                ForgeTask t = tasks[i];
                if (t == null) continue;
                ticks += (double)t.tickSpend * t.count - t.tick;
            }

            float speed = mecha.replicateSpeed;
            if (speed <= 0.0001f) speed = 1f;
            // 600000 == 60 fps * 10000 tick-units per tickSpend (same constant the game uses).
            return (float)(ticks / 600000.0 / speed);
        }

        /// <summary>Compact human-readable duration for the icon overlay.</summary>
        internal static string FormatSeconds(float s)
        {
            if (s <= 0f) return "";
            if (s < 1f) return "<1s";
            if (s < 60f) return Mathf.RoundToInt(s) + "s";
            int m = Mathf.FloorToInt(s / 60f);
            if (m < 60) return m + "m";
            return (m / 60) + "h";
        }
    }
}
