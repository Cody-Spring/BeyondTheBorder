using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace BeyondTheBorder
{
    public partial class ExteriorRenderer
    {
        private Mesh borderRing;
        private int borderSizeX, borderSizeZ;
        private float borderIn = -1f, borderOut = -1f;
        private static Material borderMat;
        private static int borderMatVersion = -1;
        private static PlayableBorderStyle borderMatStyle;
        private static Vector4 borderMatRect, borderMatLine, borderMatOutline;

        private static readonly int BorderRectId = Shader.PropertyToID("_Rect");
        private static readonly int BorderLineId = Shader.PropertyToID("_Line");
        private static readonly int BorderOutlineId = Shader.PropertyToID("_Outline");
        private static readonly int BorderShapeId = Shader.PropertyToID("_Shape");
        private static readonly int BorderPatternId = Shader.PropertyToID("_Pattern");
        private static readonly int BorderExtraId = Shader.PropertyToID("_Extra");

        public int DrawPlayableBorder(int sx, int sz, int originX, int originZ, float yOffset = 0f)
        {
            BorderSettings settings = BorderMod.Settings;
            PlayableBorderStyle style = settings.playableBorder;
            if (style == PlayableBorderStyle.Off || (!settings.borderLineVisible && settings.showBorderToggle)) return 0;
            BorderLineSettings p = settings.ActiveBorderLine;

            Camera cam = Find.Camera;
            float camSize = cam != null && cam.orthographic ? cam.orthographicSize : 0f;
            float zoomFade = 1f;
            if (p.hideZoom > 0f && camSize > 0f)
            {
                zoomFade = Mathf.Clamp01((camSize - p.hideZoom * 0.8f) / (p.hideZoom * 0.2f));
                if (zoomFade <= 0f) return 0;
            }

            if (borderSizeX != sx || borderSizeZ != sz)
            {
                DestroyPlayableBorder();
                borderSizeX = sx; borderSizeZ = sz;
            }
            float cpp = camSize > 0f ? 2f * camSize / Mathf.Max(Screen.height, 1) : 0.2f;
            BorderLinePattern.Reach(style, p, cpp, out float needIn, out float needOut);
            if (borderRing == null || needIn > borderIn || needOut > borderOut || needIn < borderIn * 0.5f - 0.05f || needOut < borderOut * 0.5f - 0.05f)
            {
                if (borderRing != null) Object.Destroy(borderRing);
                borderIn = Mathf.Ceil(needIn * 1.25f * 8f) / 8f;
                borderOut = Mathf.Ceil(needOut * 1.25f * 8f) / 8f;
                borderRing = MakeBorderRing(sx, sz, -Mathf.Min(borderIn, Mathf.Min(sx, sz) * 0.5f), borderOut);
            }

            if (borderMat == null)
            {
                Shader shader = ShaderDatabase.LoadShader("BTB_BorderLine");
                if (shader == null) return 0;
                borderMat = new Material(shader) { name = "BTB_BorderLine", renderQueue = 3600 };
                borderMatVersion = -1;
            }

            if (borderMatVersion != BorderLineSettings.Version || borderMatStyle != style)
            {
                borderMatVersion = BorderLineSettings.Version;
                borderMatStyle = style;
                float patA = 0f, patB = 0f, patC = 0f;
                switch (style)
                {
                    case PlayableBorderStyle.SurveyDashes: patA = p.dashLength; patB = p.gapLength; patC = p.snapCorners ? 1f : 0f; break;
                    case PlayableBorderStyle.Dotted: patA = p.dotSpacing; patC = p.snapCorners ? 1f : 0f; break;
                    case PlayableBorderStyle.DoubleLine: patA = p.doubleSpacing; break;
                    case PlayableBorderStyle.ShadedRim: patA = p.rimDepth; patB = (int)p.rimSide; patC = (int)p.rimFalloff; break;
                    case PlayableBorderStyle.SoftGlow: patA = p.glowRadius; patB = p.glowIntensity; break;
                    case PlayableBorderStyle.CornerBrackets: patA = p.armLength; break;
                }
                borderMat.SetVector(BorderShapeId, new Vector4((int)style, p.pixelWidth ? p.widthPx : p.width, p.pixelWidth ? 1f : 0f, p.offset));
                borderMat.SetVector(BorderPatternId, new Vector4(patA, patB, patC, 0f));
                borderMatLine = borderMatOutline = new Vector4(-1f, 0f, 0f, 0f);
            }

            var rect = new Vector4(0f, 0f, sx, sz);
            if (rect != borderMatRect) { borderMatRect = rect; borderMat.SetVector(BorderRectId, rect); }
            float night = p.nightDim > 0f ? Mathf.Lerp(1f, Mathf.Clamp01(map.skyManager.CurSkyGlow), p.nightDim) : 1f;
            night = Mathf.Round(night * 64f) / 64f;
            var line = new Vector4(p.r, p.g, p.b, p.opacity * zoomFade);
            var outline = p.outline && style != PlayableBorderStyle.ShadedRim && style != PlayableBorderStyle.SoftGlow
                ? new Vector4(p.outlineR, p.outlineG, p.outlineB, p.outlineOpacity * zoomFade) : Vector4.zero;
            if (line != borderMatLine || outline != borderMatOutline || night != borderMatNight)
            {
                borderMatLine = line; borderMatOutline = outline; borderMatNight = night;
                borderMat.SetVector(BorderLineId, line);
                borderMat.SetVector(BorderOutlineId, outline);
                borderMat.SetVector(BorderExtraId, new Vector4(p.outlineMul, night, 0f, 0f));
            }

            var matrix = Matrix4x4.Translate(new Vector3(originX, yOffset, originZ));
            Graphics.DrawMesh(borderRing, matrix, borderMat, baseLayer);
            return 1;
        }

        private static float borderMatNight = -1f;

        private static Mesh MakeBorderRing(float sx, float sz, float inner, float outer)
        {
            var v = new List<Vector3>(16); var c = new List<Color32>(16); var t = new List<int>(24);
            float y = Altitudes.AltitudeFor(AltitudeLayer.MetaOverlays);
            void Q(float x0, float z0, float x1, float z1, float x2, float z2, float x3, float z3)
            {
                int n = v.Count;
                v.Add(new Vector3(x0,y,z0)); v.Add(new Vector3(x1,y,z1)); v.Add(new Vector3(x2,y,z2)); v.Add(new Vector3(x3,y,z3));
                for (int i = 0; i < 4; i++) c.Add(new Color32(255,255,255,255));
                t.Add(n); t.Add(n+1); t.Add(n+2); t.Add(n); t.Add(n+2); t.Add(n+3);
            }
            Q(-inner,-inner,sx+inner,-inner,sx+outer,-outer,-outer,-outer);
            Q(sx+inner,sz+inner,-inner,sz+inner,-outer,sz+outer,sx+outer,sz+outer);
            Q(-inner,sz+inner,-inner,-inner,-outer,-outer,-outer,sz+outer);
            Q(sx+inner,-inner,sx+inner,sz+inner,sx+outer,sz+outer,sx+outer,-outer);
            var mesh = new Mesh { name = "BTB_PlayableBorder" };
            mesh.SetVertices(v); mesh.SetColors(c); mesh.SetTriangles(t, 0); mesh.RecalculateBounds();
            return mesh;
        }

        private void DestroyPlayableBorder()
        {
            if (borderRing != null) Object.Destroy(borderRing);
            borderRing = null;
            borderIn = borderOut = -1f;
        }
    }
}
