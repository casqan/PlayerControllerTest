namespace Game.Character.Sim
{
    /// <summary>
    /// xxHash64 over raw struct bytes (Design/01: "state hashing runs over raw struct bytes"). Allocation-free.
    /// Correct only because every state struct is padding-free and created from zeroed memory (see SimLayout).
    /// </summary>
    public static unsafe class StateHash
    {
        private const ulong P1 = 11400714785074694791UL;
        private const ulong P2 = 14029467366897019727UL;
        private const ulong P3 = 1609587929392839161UL;
        private const ulong P4 = 9650029242287828579UL;
        private const ulong P5 = 2870177450012600261UL;

        /// <summary>Hash the raw bytes of an unmanaged value.</summary>
        public static ulong Of<T>(in T value, ulong seed = 0) where T : unmanaged
        {
            fixed (T* p = &value)
                return XxHash64((byte*)p, sizeof(T), seed);
        }

        /// <summary>Hash the whole world block.</summary>
        public static ulong World(in WorldState world) => Of(world);

        /// <summary>Hash one character slot (for divergence reports: which entity diverged).</summary>
        public static ulong Character(in WorldState world, int entityId) => Of(world.GetCharacter(entityId));

        public static ulong XxHash64(byte* p, long length, ulong seed = 0)
        {
            byte* end = p + length;
            ulong h;

            if (length >= 32)
            {
                byte* limit = end - 32;
                ulong v1 = seed + P1 + P2;
                ulong v2 = seed + P2;
                ulong v3 = seed;
                ulong v4 = seed - P1;
                do
                {
                    v1 = Round(v1, *(ulong*)p); p += 8;
                    v2 = Round(v2, *(ulong*)p); p += 8;
                    v3 = Round(v3, *(ulong*)p); p += 8;
                    v4 = Round(v4, *(ulong*)p); p += 8;
                } while (p <= limit);

                h = Rotl(v1, 1) + Rotl(v2, 7) + Rotl(v3, 12) + Rotl(v4, 18);
                h = Merge(h, v1);
                h = Merge(h, v2);
                h = Merge(h, v3);
                h = Merge(h, v4);
            }
            else
            {
                h = seed + P5;
            }

            h += (ulong)length;

            while (p + 8 <= end)
            {
                h ^= Round(0, *(ulong*)p);
                h = Rotl(h, 27) * P1 + P4;
                p += 8;
            }

            if (p + 4 <= end)
            {
                h ^= *(uint*)p * P1;
                h = Rotl(h, 23) * P2 + P3;
                p += 4;
            }

            while (p < end)
            {
                h ^= *p * P5;
                h = Rotl(h, 11) * P1;
                p++;
            }

            h ^= h >> 33;
            h *= P2;
            h ^= h >> 29;
            h *= P3;
            h ^= h >> 32;
            return h;
        }

        private static ulong Rotl(ulong x, int r) => (x << r) | (x >> (64 - r));

        private static ulong Round(ulong acc, ulong input)
        {
            acc += input * P2;
            acc = Rotl(acc, 31);
            return acc * P1;
        }

        private static ulong Merge(ulong acc, ulong val)
        {
            acc ^= Round(0, val);
            return acc * P1 + P4;
        }
    }
}
