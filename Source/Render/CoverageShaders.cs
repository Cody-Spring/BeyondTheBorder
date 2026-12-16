using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Verse;
using W = Waylith.Rendering;

namespace BeyondTheBorder
{
    internal static class CoverageShaders
    {
        private static readonly Dictionary<string, Shader> stages = new();
        public static Shader Snow => Bind("Snow", "BTB_Coverage", 16, 4);
        public static Shader Fade => Bind("TerrainFadeRough", "BTB_Surface", 16, 2);
        public static Shader Water => Bind("TerrainWater", "BTB_WaterCoverage", 96, 5);
        public static Shader Depth => Bind("WaterDepth", "BTB_DepthCoverage", 32, 2);

        private static Shader Bind(string source, string key, int bytes, int samplers)
        {
            if (stages.TryGetValue(key, out var result)) return result;
            ShaderDef def = DefDatabase<ShaderDef>.GetNamedSilentFail(source);
            if (def?.shaderProgram == null) throw new InvalidOperationException("Missing game shader " + source);
            var program = (W.ShaderProgramDefinition)AccessTools.Method(typeof(object), "MemberwiseClone").Invoke(def.shaderProgram, null);
            program.vertexShaderFileName = key + ".vert.glsl";
            var layout = W.ShaderSourceLoader.CreateMaterialLayout(program.fragmentShaderFileName);
            if (layout.HasErrors || layout.UniformSize != bytes || layout.TextureSlots.Length != samplers)
                throw new InvalidOperationException("Unsupported game shader layout for " + source);

            var uniforms = new List<W.MaterialUniformSlot>(layout.UniformSlots);
            void Append(string name, W.MaterialUniformType type)
            {
                uniforms.Add(new W.MaterialUniformSlot(bytes, type, name, Shader.PropertyToID(name),
                    W.MaterialUniformValue.Zero(type), -1));
                bytes += 16;
            }
            Append("_BtbDomain", W.MaterialUniformType.Vector4);
            Append("_BtbFloodChannel", W.MaterialUniformType.Vector4);
            Append("_BtbSmoothEdge", W.MaterialUniformType.Float);
            var textures = new W.MaterialTextureSlot[samplers + 1];
            Array.Copy(layout.TextureSlots, textures, samplers);
            textures[samplers] = new W.MaterialTextureSlot(samplers, samplers + 1, "_CovTex", Shader.PropertyToID("_CovTex"), true);
            var extended = new W.MaterialLayout(uniforms.ToArray(), textures, bytes, layout.StorageBufferSlots, false, layout.UniformBlocks);
            if (extended.HasErrors) throw new InvalidOperationException("Invalid coverage layout for " + source);
            var engine = W.ShaderRegistry.Register(new W.Shader(key, key, program, def.shaderKeywords, extended, program.ToPipelineState()));
            return stages[key] = Shader.ForDef(key, engine);
        }
    }
}
