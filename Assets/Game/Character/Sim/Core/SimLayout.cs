using System;
using System.Reflection;
using System.Text;
using Unity.Collections.LowLevel.Unsafe;

namespace Game.Character.Sim
{
    /// <summary>
    /// Layout guard for raw-byte hashing (Design/01: "padding zeroed").
    /// <para>Approach: (1) every state struct is padding-free — the sum of its field sizes equals its size, checked
    /// recursively here; (2) no <c>bool</c>/<c>char</c>/reference/pointer fields (bool has non-canonical true values,
    /// references are forbidden); (3) worlds are created by <see cref="WorldStateOps.Reset"/> (MemClear of the whole
    /// block) and slots are MemCleared before reuse, so the never-written slack after each character in its
    /// <see cref="SimConstants.CharacterStride"/> slot is always zero; (4) element sizes used for fixed byte buffers
    /// match the declared <c>Size</c> constants. Call at startup (runner) and in tests.</para>
    /// </summary>
    public static class SimLayout
    {
        /// <summary>Every struct stored in WorldState / TickInputs (elements of byte buffers listed explicitly).</summary>
        public static readonly Type[] StateRoots =
        {
            typeof(WorldState), typeof(CharacterState), typeof(ProjectileState), typeof(PropState),
            typeof(PendingHit), typeof(SimEvent), typeof(StatusEffect), typeof(TickInputs), typeof(TickInput),
            typeof(SimCommand),
        };

        /// <summary>Returns null if the layout is valid, otherwise a description of every problem.</summary>
        public static string Validate()
        {
            var sb = new StringBuilder();
            foreach (Type t in StateRoots) CheckStruct(t, sb);

            CheckSize<TickInput>(TickInput.Size, sb);
            CheckSize<SimCommand>(SimCommand.Size, sb);
            CheckSize<ProjectileState>(ProjectileState.Size, sb);
            CheckSize<PropState>(PropState.Size, sb);
            CheckSize<PendingHit>(PendingHit.Size, sb);
            CheckSize<SimEvent>(SimEvent.Size, sb);
            CheckSize<StatusEffect>(StatusEffect.Size, sb);

            int cs = UnsafeUtility.SizeOf<CharacterState>();
            if (cs > SimConstants.CharacterStride)
                sb.AppendLine(
                    $"CharacterState is {cs} bytes > CharacterStride {SimConstants.CharacterStride}; raise SimConstants.CharacterStride.");
            if (SimConstants.CharacterStride % 8 != 0)
                sb.AppendLine("CharacterStride must be a multiple of 8.");

            return sb.Length == 0 ? null : sb.ToString();
        }

        /// <summary>Throws if <see cref="Validate"/> finds a problem.</summary>
        public static void AssertValid()
        {
            string err = Validate();
            if (err != null) throw new InvalidOperationException("Sim state layout invalid:\n" + err);
        }

        /// <summary>Padding / forbidden-field check for one struct type (null if fine). Exposed for tests.</summary>
        internal static string CheckType(Type t)
        {
            var sb = new StringBuilder();
            CheckStruct(t, sb);
            return sb.Length == 0 ? null : sb.ToString();
        }

        private static void CheckSize<T>(int declared, StringBuilder sb) where T : unmanaged
        {
            int actual = UnsafeUtility.SizeOf<T>();
            if (actual != declared)
                sb.AppendLine($"{typeof(T).Name}: sizeof = {actual}, but {typeof(T).Name}.Size = {declared}.");
        }

        private static void CheckStruct(Type t, StringBuilder sb)
        {
            if (!t.IsValueType || t.IsPrimitive || t.IsEnum) return;
            if (!UnsafeUtility.IsUnmanaged(t))
            {
                sb.AppendLine($"{t.Name} is not unmanaged.");
                return;
            }

            int sum = 0;
            foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Type ft = f.FieldType;
                if (ft == typeof(bool) || ft == typeof(char) || ft == typeof(decimal) || ft.IsPointer ||
                    ft == typeof(IntPtr) || ft == typeof(UIntPtr))
                    sb.AppendLine($"{t.Name}.{f.Name}: type {ft.Name} not allowed in sim state (use byte / int).");

                sum += UnsafeUtility.SizeOf(ft);

                bool ownStruct = ft.IsValueType && !ft.IsPrimitive && !ft.IsEnum &&
                                 ft.Assembly == typeof(SimLayout).Assembly
                                 && f.GetCustomAttribute<System.Runtime.CompilerServices.FixedBufferAttribute>() ==
                                 null;
                if (ownStruct) CheckStruct(ft, sb);
            }

            int size = UnsafeUtility.SizeOf(t);
            if (sum != size)
                sb.AppendLine(
                    $"{t.Name}: implicit padding — fields sum to {sum} bytes but sizeof is {size}. Reorder fields or add explicit Reserved fields.");
        }
    }
}