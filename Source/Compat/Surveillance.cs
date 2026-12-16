using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Profile;

namespace BeyondTheBorder
{
    internal static class Surveillance
    {
        internal readonly record struct Observer(IntVec3 Origin, int Radius, Rot4 Rotation, float Slope,
            bool Cone, bool OverRock, bool OverWalls, IntVec3 ScopeCenter);
        private readonly record struct View(int Playstyle, object Avatar, Pawn Anchor, Pawn Walkie, Pawn Scope, Thing Camera);
        private sealed class State
        {
            public HashSet<Observer> pending = new();
            public HashSet<Observer> active = new();
            public readonly List<ExteriorAwareness> bands = new();
            public readonly Dictionary<int, string> saved = new();
            public View view;
            public bool reveal, pendingReveal, merged, soft;
            public int revision;
            public bool[] visible, own, discovered;
            public ExteriorAwareness drawn;
            public int drawFrame = -1;
        }

        private static ConditionalWeakTable<Map, State> maps;
        private static State capture, drawing;
        private static Map capturingMap;
        internal static bool Enabled => maps != null;
        internal static Func<bool> HardWalls, HardOcclusion, UsesGrade, UsesUndiscovered, Planning;
        private static Func<bool> softEnabled;
        internal static Func<float> Brightness, FadeIn, FadeOut, EdgeWidth, EdgeCenter, ScreenBlur;
        internal static Func<int> BlurRadius, BlurPasses, Sharpness, StyleVersion, DrawLayer;
        internal static Func<string, Texture, int, Material> GradeMaterial;
        internal static Action<Material, float> ApplyGrade;
        internal static Func<Building, bool> SeeThrough;
        internal static Func<Material> DarkMaterial;
        private static Func<int> playstyle;
        private static Func<object> avatar;
        private static Func<bool> lockAwareness;
        private static Func<Pawn> anchor, walkie, scope;
        private static Func<Thing> camera;
        private static Func<Map, bool> scopeMoved, scopeActive;
        private static Func<MapComponent, bool[]> visibleCells, discoveredCells, viewCells;
        private static Func<MapComponent, bool> mergedVision;
        private static AccessTools.FieldRef<GlowGrid, Map> gridMap;
        private static MethodInfo applyFog, cameraRect, applyScope, drawSoft, refreshScope;

        internal static void Install()
        {
            if (!ModsConfig.IsActive("ferny.surveillanceshift")) return;
            var harmony = new Harmony("cody.beyondtheborder.surveillance");
            try
            {
                Type fog = FindType("MapComponent_FogOfWar"), soft = FindType("SoftFogRenderer"),
                    cast = FindType("ShadowCaster"), scopeType = FindType("ScopeView"),
                    style = FindType("FogStyle"), shader = FindType("FogShader"), state = FindType("State"),
                    compat = FindType("ModCompatibility");
                HardWalls = Static<bool>(soft, "HardWalls");
                HardOcclusion = Static<bool>(soft, "HardOcclusion");
                softEnabled = Static<bool>(soft, "Enabled");
                UsesGrade = Static<bool>(style, "UsesGrade");
                UsesUndiscovered = Static<bool>(style, "UsesUndiscoveredFog");
                Planning = Static<bool>(FindType("PlanningMode"), "Active");
                Brightness = Static<float>(style, "HardcoreLevel");
                FadeIn = Static<float>(soft, "FadeInSeconds");
                FadeOut = Static<float>(soft, "FadeOutSeconds");
                EdgeWidth = Static<float>(soft, "EdgeWidth");
                EdgeCenter = Static<float>(soft, "EdgeCenter");
                BlurRadius = Static<int>(soft, "BlurRadius");
                BlurPasses = Static<int>(soft, "BlurPasses");
                Sharpness = Static<int>(soft, "HardSharpness");
                StyleVersion = Static<int>(style, "Version");
                DrawLayer = Static<int>(soft, "DrawLayer");
                DarkMaterial = Static<Material>(fog, "DarkFogMat");
                GradeMaterial = Bind<Func<string, Texture, int, Material>>(shader, "CreateMaterial");
                ApplyGrade = Bind<Action<Material, float>>(shader, "Apply");
                ScreenBlur = Bind<Func<float>>(shader, "CurrentBlurRadius");
                SeeThrough = Bind<Func<Building, bool>>(compat, "IsSeeThroughWall");
                Type perspective = AccessTools.TypeByName("PerspectiveShift.State");
                if (ModsConfig.IsActive("ferny.perspectiveshift") && perspective != null)
                {
                    playstyle = Static<int>(perspective, "CurrentMode");
                    avatar = Static<object>(perspective, "Avatar");
                    lockAwareness = Static<bool>(perspective, "awarenessLockedToCharacter");
                    anchor = Static<Pawn>(perspective, "lastAvatarPawn");
                }
                walkie = Static<Pawn>(FindType("WalkieView"), "Target");
                scope = Static<Pawn>(scopeType, "ActivePawn");
                camera = Static<Thing>(state, "ActiveFeedCamera");
                scopeMoved = Bind<Func<Map, bool>>(scopeType, "ScopeMoved");
                scopeActive = Bind<Func<Map, bool>>(scopeType, "IsActiveOn");
                visibleCells = Field<bool[]>(fog, "visibleCells");
                discoveredCells = Field<bool[]>(fog, "discovered");
                viewCells = Field<bool[]>(fog, "viewCells");
                mergedVision = Field<bool>(fog, "lastMerged");
                gridMap = AccessTools.FieldRefAccess<GlowGrid, Map>("map");
                applyFog = Method(fog, "ApplyFog");
                applyScope = Method(scopeType, "ApplyFieldOfView");
                drawSoft = Method(soft, "Draw");
                refreshScope = Method(fog, "RefreshScopeOverlay");
                cameraRect = AccessTools.PropertyGetter(typeof(CameraDriver), nameof(CameraDriver.CurrentViewRect));

                Patch(harmony, Method(fog, "RecalculateVisibility"), nameof(Begin), transpiler: nameof(RevealBranches), finalizer: nameof(End));
                Patch(harmony, refreshScope, nameof(BeginScope), finalizer: nameof(EndScope));
                Patch(harmony, applyFog, postfix: nameof(Commit));
                Patch(harmony, Method(cast, "ComputeFieldOfView"), nameof(CaptureCircle));
                Patch(harmony, Method(cast, "ComputeConeFieldOfView"), nameof(CaptureCone));
                Patch(harmony, applyScope, nameof(ReplaceWithScope));
                Patch(harmony, Method(scopeType, "ApplyCircle"), nameof(CaptureScope));
                Patch(harmony, Method(fog, "MapComponentUpdate"), nameof(BeginDraw),
                    transpiler: nameof(HardDrawBranch), finalizer: nameof(EndDraw));
                Patch(harmony, drawSoft, postfix: nameof(DrawSoft));
                Patch(harmony, Method(typeof(GlowGrid), nameof(GlowGrid.LightBlockerAdded)), postfix: nameof(BlockerChanged));
                Patch(harmony, Method(typeof(GlowGrid), nameof(GlowGrid.LightBlockerRemoved)), postfix: nameof(BlockerChanged));
                Patch(harmony, Method(typeof(Building_Door), "DoorOpen"), nameof(BeginDoor), nameof(EndDoor));
                Patch(harmony, Method(typeof(Building_Door), "DoorTryClose"), nameof(BeginDoor), nameof(EndDoor));
                Patch(harmony, Method(typeof(MemoryUtility), nameof(MemoryUtility.ClearAllMapsAndWorld)), nameof(Clear));
                maps = new();
                if (BtbLog.Benchmark) BtbLog.Message("Surveillance Shift support enabled.");
            }
            catch (Exception e)
            {
                harmony.UnpatchAll(harmony.Id);
                BtbLog.Warning("Surveillance Shift exterior fog bindings could not be resolved: " + e.Message);
            }
        }

        private static Type FindType(string name) => AccessTools.TypeByName("SurveillanceShift." + name)
            ?? throw new TypeLoadException(name);
        private static MethodInfo Method(Type type, string name) => AccessTools.Method(type, name)
            ?? throw new MissingMethodException(type.FullName, name);
        private static T Bind<T>(Type type, string name) where T : Delegate => Method(type, name).CreateDelegate<T>();
        private static Func<T> Static<T>(Type type, string name)
        {
            var field = AccessTools.Field(type, name);
            Expression member = field != null ? Expression.Field(null, field) :
                Expression.Call(AccessTools.PropertyGetter(type, name));
            return Expression.Lambda<Func<T>>(Expression.Convert(member, typeof(T))).Compile();
        }
        private static Func<MapComponent, T> Field<T>(Type type, string name)
        {
            var component = Expression.Parameter(typeof(MapComponent));
            return Expression.Lambda<Func<MapComponent, T>>(
                Expression.Field(Expression.Convert(component, type), name), component).Compile();
        }
        private static void Patch(Harmony harmony, MethodInfo method, string prefix = null, string postfix = null,
            string transpiler = null, string finalizer = null)
        {
            static HarmonyMethod Hook(string name) => name == null ? null : new HarmonyMethod(typeof(Surveillance), name);
            harmony.Patch(method, Hook(prefix), Hook(postfix), Hook(transpiler), Hook(finalizer));
        }

        private static void Begin(MapComponent __instance)
        {
            capturingMap = __instance.map;
            capture = maps.GetOrCreateValue(capturingMap);
            capture.pending.Clear();
            capture.pendingReveal = false;
        }

        private static void BeginScope(MapComponent __instance, out bool __state)
        {
            __state = scopeMoved(__instance.map);
            if (__state) Begin(__instance);
        }
        private static void End() { capture = null; capturingMap = null; }
        private static void EndScope(bool __state) { if (__state) End(); }

        private static IEnumerable<CodeInstruction> RevealBranches(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int count = code.Count(i => i.Calls(applyFog));
            int scopeIndex = code.FindIndex(i => i.Calls(applyScope));
            if (count != 3 || scopeIndex < 0 || code.FindLastIndex(i => i.Calls(applyScope)) != scopeIndex ||
                code.Take(scopeIndex).Count(i => i.Calls(applyFog)) != 2)
                throw new InvalidOperationException("The fog recalculation has an unknown reveal path.");
            foreach (var instruction in code)
            {
                if (instruction.Calls(applyFog) && count-- > 1)
                {
                    CodeInstruction hook = CodeInstruction.Call(typeof(Surveillance), nameof(Reveal));
                    hook.labels.AddRange(instruction.labels);
                    instruction.labels.Clear();
                    yield return hook;
                }
                yield return instruction;
            }
        }

        private static void Reveal()
        {
            if (capture != null) capture.pendingReveal = true;
        }

        private static void ReplaceWithScope(Map __0)
        {
            if (capture != null && __0 == capturingMap && scopeActive(__0)) capture.pending.Clear();
        }
        private static void CaptureCircle(IntVec3 __0, int __1, Map __2, bool __4, bool __5)
            => Add(__2, new Observer(__0, __1, Rot4.North, 1f, false, __4, __5, IntVec3.Invalid));
        private static void CaptureCone(IntVec3 __0, int __1, Rot4 __2, float __3, Map __4, bool __6)
            => Add(__4, new Observer(__0, __1, __2, __3, true, __6, false, IntVec3.Invalid));
        private static void CaptureScope(Map __0, IntVec3 __1, IntVec3 __2, int __3)
            => Add(__0, new Observer(__1, __3, Rot4.North, 1f, false, false, false, __2));

        private static void Add(Map map, Observer observer)
        {
            if (capture == null || map != capturingMap || observer.Radius < 1) return;
            IntVec3 target = observer.ScopeCenter.IsValid ? observer.ScopeCenter : observer.Origin;
            int z = target.z, maxZ = map.Size.z - 1;
            AasbBands bands = Integrations.Bands;
            if (bands != null && bands.banded(map))
            {
                for (int band = bands.surfaceBand(map); band < bands.bandCount(map); band++)
                {
                    CellRect rect = bands.rectOfBand(map, band);
                    if (!rect.Contains(observer.Origin)) continue;
                    z -= rect.minZ;
                    maxZ = rect.Height - 1;
                    break;
                }
            }
            int d = Math.Min(Math.Min(target.x, map.Size.x - 1 - target.x), Math.Min(z, maxZ - z));
            if (d <= observer.Radius + BlurRadius() * Math.Max(1, BlurPasses())) capture.pending.Add(observer);
        }

        private static View CurrentView()
        {
            object inhabited = avatar?.Invoke();
            return new View(playstyle?.Invoke() ?? 0, inhabited,
                inhabited == null && lockAwareness?.Invoke() == true ? anchor() : null, walkie(), scope(), camera());
        }

        private static void Commit(MapComponent __instance)
        {
            if (capture == null || __instance.map != capturingMap) return;
            State s = capture;
            var view = CurrentView();
            bool merged = mergedVision(__instance);
            bool soft = softEnabled();
            if (s.reveal != s.pendingReveal || s.view != view || s.merged != merged || s.soft != soft || !s.pending.SetEquals(s.active))
                s.revision++;
            (s.pending, s.active) = (s.active, s.pending);
            s.reveal = s.pendingReveal;
            s.view = view;
            s.merged = merged;
            s.soft = soft;
            s.own = visibleCells(__instance);
            s.visible = merged ? viewCells(__instance) : s.own;
            s.discovered = discoveredCells(__instance);
            ExteriorAwareness below = null;
            foreach (var band in s.bands)
            {
                band.Accept(s.active, s.revision, s.reveal, s.merged, s.soft, s.own, s.visible, s.discovered, below);
                below = band;
            }
        }

        private static void BlockerChanged(GlowGrid __instance, IntVec3 cell)
            => InvalidateSight(gridMap(__instance), cell);

        private static void BeginDoor(Building_Door __instance, out bool __state) => __state = __instance.Open;

        private static void EndDoor(Building_Door __instance, bool __state)
        {
            if (__state != __instance.Open) InvalidateSight(__instance.Map, __instance.Position);
        }

        private static void InvalidateSight(Map map, IntVec3 cell)
        {
            if (map == null || !maps.TryGetValue(map, out var s)) return;
            foreach (Observer observer in s.active)
            {
                if (!observer.ScopeCenter.IsValid && (Math.Abs(cell.x - observer.Origin.x) > observer.Radius ||
                    Math.Abs(cell.z - observer.Origin.z) > observer.Radius)) continue;
                s.revision++;
                break;
            }
        }

        internal static ExteriorAwareness Register(Map map, Frame frame, Snapshot snapshot, byte[] kinds)
        {
            State s = maps.GetOrCreateValue(map);
            ExteriorAwareness band = null, below = null;
            int slot = 0;
            for (; slot < s.bands.Count; slot++)
            {
                var candidate = s.bands[slot];
                if (candidate.frame.originZ == frame.originZ)
                {
                    if (candidate.frame.sizeX == frame.sizeX && candidate.frame.sizeZ == frame.sizeZ) band = candidate;
                    else
                    {
                        candidate.Dispose();
                        s.bands.RemoveAt(slot);
                    }
                    break;
                }
                if (candidate.frame.originZ > frame.originZ) break;
                below = candidate;
            }
            if (band == null)
            {
                band = new ExteriorAwareness(map, frame, snapshot, kinds);
                if (s.saved.Remove(frame.originZ, out var saved)) band.Load(saved);
                s.bands.Insert(slot, band);
            }
            else band.SetSnapshot(snapshot, kinds);
            band.Accept(s.active, s.revision, s.reveal, s.merged, s.soft, s.own, s.visible, s.discovered, below);
            return band;
        }

        internal static void Present(Map map, ExteriorAwareness band, CellRect view, in Matrix4x4 matrix, float shiftZ)
        {
            State s = maps.GetOrCreateValue(map);
            s.drawn = band;
            s.drawFrame = Time.frameCount;
            band.Place(view, matrix, shiftZ);
        }

        internal static void Expose(Map map)
        {
            if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars) return;
            State s = maps.GetOrCreateValue(map);
            string data = null;
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                var values = new List<string>();
                foreach (var pair in s.saved) values.Add(pair.Key + ":" + pair.Value);
                foreach (var band in s.bands)
                {
                    string packed = band.Save();
                    if (packed != null) values.Add(band.frame.originZ + ":" + packed);
                }
                data = values.Count == 0 ? null : string.Join("|", values);
            }
            Scribe_Values.Look(ref data, "exteriorSurveillanceDiscovery");
            if (Scribe.mode == LoadSaveMode.LoadingVars && data != null)
                foreach (string value in data.Split('|'))
                {
                    int split = value.IndexOf(':');
                    if (split > 0 && int.TryParse(value.AsSpan(0, split), out int band))
                        s.saved[band] = value[(split + 1)..];
                }
        }

        internal static void Remove(Map map)
        {
            if (!maps.TryGetValue(map, out var s)) return;
            foreach (var band in s.bands) band.Dispose();
            maps.Remove(map);
        }

        private static void Clear()
        {
            if (Current.Game?.Maps == null) return;
            foreach (Map map in Current.Game.Maps) Remove(map);
        }

        private static void BeginDraw(MapComponent __instance)
        {
            if (Patch_DrawClippers.InteriorNow(__instance.map)) { drawing = null; return; }
            drawing = __instance.map == Find.CurrentMap && maps.TryGetValue(__instance.map, out var s) &&
                s.drawFrame == Time.frameCount ? s : null;
        }
        private static void EndDraw() => drawing = null;
        private static IEnumerable<CodeInstruction> HardDrawBranch(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int refresh = code.FindIndex(i => i.Calls(refreshScope));
            int soft = code.FindIndex(refresh + 1, i => i.Calls(drawSoft));
            if (refresh < 0 || code.FindLastIndex(i => i.Calls(refreshScope)) != refresh ||
                soft < 0 || code.FindLastIndex(i => i.Calls(drawSoft)) != soft ||
                code.Count(i => i.Calls(cameraRect)) != 1 || code.FindIndex(i => i.Calls(cameraRect)) <= soft)
                throw new InvalidOperationException("The hard fog draw path is ambiguous.");
            foreach (var instruction in code)
            {
                if (instruction.Calls(cameraRect))
                {
                    var hook = CodeInstruction.Call(typeof(Surveillance), nameof(DrawHard));
                    hook.labels.AddRange(instruction.labels);
                    instruction.labels.Clear();
                    yield return hook;
                }
                yield return instruction;
            }
        }

        private static void DrawHard() => Draw(false);
        private static void DrawSoft()
        {
            if (Find.CurrentGravship == null) Draw(true);
        }

        private static void Draw(bool soft)
        {
            State s = drawing;
            if (s == null) return;
            bool planning = soft && Planning();
            bool valid = planning || s.view == CurrentView();
            s.drawn.Draw(soft, planning, valid);
        }
    }
}
