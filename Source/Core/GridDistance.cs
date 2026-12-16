using System;

namespace BeyondTheBorder
{
    internal static class GridDistance
    {
        internal const int Unreached = int.MaxValue / 4;
        internal const int Step = 3;
        private const int Diagonal = 4;

        internal static void Fill(int[] cells, int width, int height)
        {
            if (width <= 0 || height <= 0) return;
            Sweep(cells, width, height, 0, 1);
            Sweep(cells, width, height, width * height - 1, -1);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static int Lower(int a, int b)
        {
            int delta = a - b;
            return b + (delta & (delta >> 31));
        }

        private static void Sweep(int[] cells, int width, int height, int cursor, int advance)
        {
            int stride = width * advance;
            int carry = cells[cursor];
            for (int left = width - 1; left > 0; --left)
            {
                cursor += advance;
                cells[cursor] = carry = Lower(cells[cursor], carry + Step);
            }
            cursor += advance;
            for (int rows = height - 1; rows > 0; --rows)
            {
                int previous = cursor - stride;
                int near = Unreached;
                int across = cells[previous];
                carry = Unreached;
                for (int remaining = width; remaining > 0; --remaining)
                {
                    previous += advance;
                    int far = remaining == 1 ? Unreached : cells[previous];
                    int slant = Lower(near, far) + Diagonal;
                    int direct = Lower(across + Step, cells[cursor]);
                    carry = Lower(carry + Step, Lower(slant, direct));
                    cells[cursor] = carry;
                    cursor += advance;
                    near = across;
                    across = far;
                }
            }
        }
    }
}
