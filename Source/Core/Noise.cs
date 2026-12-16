using UnityEngine;

namespace BeyondTheBorder
{
    public static class Noise
    {
        public static uint HashU(int x, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + z * 668265263 + seed * 982451653);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return h;
            }
        }

        public static float Hash(int x, int z, int seed) => (HashU(x, z, seed) & 0xFFFFFF) / 16777216f;

        public static float Value(float x, float z, int seed)
        {
            int ix = Mathf.FloorToInt(x), iz = Mathf.FloorToInt(z);
            float fx = x - ix, fz = z - iz;
            fx = fx * fx * (3f - 2f * fx);
            fz = fz * fz * (3f - 2f * fz);
            float a = Mathf.Lerp(Hash(ix, iz, seed), Hash(ix + 1, iz, seed), fx);
            float b = Mathf.Lerp(Hash(ix, iz + 1, seed), Hash(ix + 1, iz + 1, seed), fx);
            return Mathf.Lerp(a, b, fz);
        }

        public static float Natural(float x, float z, int seed)
        {
            float wx = x + (Value(x * 0.7f, z * 0.7f, seed + 101) - 0.5f) * 1.6f;
            float wz = z + (Value(x * 0.7f + 31.7f, z * 0.7f - 12.3f, seed + 103) - 0.5f) * 1.6f;
            return Rotated(wx, wz, 0.52f, 1f, seed) * 0.57f + Rotated(wx, wz, 1.91f, 2.03f, seed + 17) * 0.29f + Rotated(wx, wz, 2.87f, 4.1f, seed + 31) * 0.14f;
        }

        public static float Rounded(float x, float z, int seed)
        {
            float wx = x + (Value(x * 0.65f, z * 0.65f, seed + 101) - 0.5f) * 0.35f;
            float wz = z + (Value(x * 0.65f + 31.7f, z * 0.65f - 12.3f, seed + 103) - 0.5f) * 0.35f;
            return Rotated(wx, wz, 0.52f, 1f, seed) * 0.74f + Rotated(wx, wz, 1.91f, 1.95f, seed + 17) * 0.20f + Rotated(wx, wz, 2.87f, 3.8f, seed + 31) * 0.06f;
        }

        private static float Rotated(float x, float z, float angle, float scale, int seed)
        {
            float c = Mathf.Cos(angle) * scale, s = Mathf.Sin(angle) * scale;
            return Value(x * c - z * s, x * s + z * c, seed);
        }

        public static float Fbm(float x, float z, int seed)
        {
            return Value(x, z, seed) * 0.57f + Value(x * 2.03f, z * 2.03f, seed + 17) * 0.29f + Value(x * 4.1f, z * 4.1f, seed + 31) * 0.14f;
        }
    }
}
