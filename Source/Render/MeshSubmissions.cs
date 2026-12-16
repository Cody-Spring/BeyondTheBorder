using System;
using UnityEngine;
using Waylith.Rendering;

namespace BeyondTheBorder
{
    internal sealed class MeshSubmissions
    {
        private static readonly Func<UnityEngine.Material, Waylith.Rendering.Material[]> Extra =
            typeof(UnityEngine.Material).GetProperty("ExtraPassMaterials",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.GetMethod?.CreateDelegate<Func<UnityEngine.Material, Waylith.Rendering.Material[]>>();

        private struct Slot
        {
            public Mesh mesh;
            public UnityEngine.Shader shader;
            public MeshDrawCommand command;
        }

        private Slot[] slots;
        private int cursor;
        private System.Numerics.Matrix4x4 transform;
        private int previousCount;

        public void Begin(in Matrix4x4 matrix)
        {
            var next = Matrix4x4.ToNumerics(matrix);
            if (slots != null)
            {
                if (transform != next) { Array.Clear(slots, 0, Math.Max(cursor, previousCount)); cursor = 0; }
                else if (previousCount > cursor) Array.Clear(slots, cursor, previousCount - cursor);
            }
            transform = next;
            previousCount = cursor;
            cursor = 0;
        }

        public void Draw(Mesh mesh, in Matrix4x4 matrix, UnityEngine.Material material, int layer)
        {
            if (cursor < 512 && Extra != null && mesh && material)
            {
                slots ??= new Slot[128];
                if (cursor == slots.Length) Array.Resize(ref slots, cursor * 2);
                ref Slot slot = ref slots[cursor++];
                var engineMaterial = material.engineMaterial;
                var shader = material.shader;
                byte pass = LayerPassRouter.Resolve(layer);
                ref var cmd = ref slot.command;
                if (ReferenceEquals(slot.mesh, mesh) && ReferenceEquals(cmd.Material, engineMaterial)
                    && ReferenceEquals(slot.shader, shader) && cmd.Layer == layer && cmd.PassId == pass)
                {
                    MeshDrawSubmission.Enqueue(in cmd);
                    return;
                }
                if (Extra(material).Length == 0)
                {
                    slot.mesh = mesh;
                    slot.shader = shader;
                    cmd = new MeshDrawCommand(mesh.EngineMesh, engineMaterial, default, transform, 0, pass, layer: layer);
                    MeshDrawSubmission.Enqueue(in cmd);
                    return;
                }
            }
            UnityEngine.Graphics.DrawMesh(mesh, matrix, material, layer);
        }
    }
}
