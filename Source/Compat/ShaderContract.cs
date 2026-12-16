using System;
using System.Collections.Generic;
using Verse;
using W = Waylith.Rendering;

namespace BeyondTheBorder
{
    internal static class ShaderContract
    {
        private static readonly Dictionary<string, bool> verified = new();

        internal static bool Supports(string name, string vector, string texture)
        {
            if (verified.TryGetValue(name, out bool valid)) return valid;
            try
            {
                var program = DefDatabase<ShaderDef>.GetNamedSilentFail(name)?.shaderProgram;
                if (program == null) throw new InvalidOperationException("missing ShaderDef or program");
                var layout = W.ShaderSourceLoader.CreateMaterialLayout(program.fragmentShaderFileName);
                valid = Matches(layout, vector, texture);
                if (!valid) throw new InvalidOperationException($"expected vec4 {vector} and sampler {texture}");
            }
            catch (Exception e)
            {
                BtbLog.Warning($"Unsupported {name} layout: {e.Message}");
                valid = false;
            }
            return verified[name] = valid;
        }

        internal static bool Matches(W.MaterialLayout layout, string vector, string texture)
        {
            if (layout.HasErrors) return false;
            foreach (var slot in layout.UniformSlots)
                if (slot.PropertyName == vector && slot.Type == W.MaterialUniformType.Vector4)
                    foreach (var sampler in layout.TextureSlots)
                        if (sampler.PropertyName == texture && sampler.Kind == W.MaterialTextureKind.Combined) return true;
            return false;
        }
    }
}
