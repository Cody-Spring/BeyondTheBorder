using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public static class RealtimePlant
    {
        public static Vector2[] Detect(ThingDef[] defs)
        {
            if (defs == null) return null;
            Vector2[] sizes = null;
            for (int i = 0; i < defs.Length; i++)
            {
                if (!Mismatch(defs[i], out Vector2 size)) continue;
                sizes ??= new Vector2[defs.Length];
                sizes[i] = size;
                BtbStats.realtimePlantDefs++;
            }
            return sizes;
        }

        public static bool Mismatch(ThingDef def, out Vector2 size)
        {
            size = default;
            if (def?.plant == null || def.graphicData == null || def.drawerType != DrawerType.RealtimeOnly) return false;
            Graphic g = def.graphicData.Graphic;
            if (g == null) return false;
            size = g.drawSize;
            FloatRange v = def.plant.visualSizeRange;
            float printMin = def.graphicData.drawSize.x * v.min, printMax = def.graphicData.drawSize.x * v.max;
            bool sizeDiffers = Mathf.Abs(printMin - size.x) > 0.01f * size.x || Mathf.Abs(printMax - size.x) > 0.01f * size.x;
            bool offsetDiffers = def.graphicData.DrawOffsetForRot(Rot4.North).sqrMagnitude > 1e-6f;
            return size.x > 0f && (sizeDiffers || offsetDiffers);
        }
    }
}
