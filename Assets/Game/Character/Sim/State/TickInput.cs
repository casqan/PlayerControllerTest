using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>Logical buttons (Design/02). One bit each in the <see cref="TickInput"/> bitmasks.</summary>
    [Flags]
    public enum InputButton : uint
    {
        None = 0,
        Jump = 1u << 0,
        Dodge = 1u << 1,
        LightAttack = 1u << 2,
        HeavyAttack = 1u << 3,
        Aim = 1u << 4,
        Fire = 1u << 5,
        LockOn = 1u << 6,
        Interact = 1u << 7,
        Ultimate = 1u << 8,
        SkillSlot0 = 1u << 9,
        SkillSlot1 = 1u << 10,
        SkillSlot2 = 1u << 11,
        SkillSlot3 = 1u << 12,
        SkillSlot4 = 1u << 13,
        SkillSlot5 = 1u << 14,
        SkillSlot6 = 1u << 15,
        SkillSlot7 = 1u << 16,
    }

    /// <summary>Latched target-switch direction (Design/02, 09).</summary>
    public enum TargetSwitchDirection : byte
    {
        None = 0,
        Left = 1,
        Right = 2,
        Up = 3,
        Down = 4,
    }

    /// <summary>
    /// Raw per-tick input for one entity (Design/02). 20 bytes: the Design/02 field set (~16 bytes) plus one explicit
    /// reserved byte so the struct has no implicit padding (raw-byte hashing).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct TickInput : IEquatable<TickInput>
    {
        public const int Size = 20;
        public const int ButtonCount = 17;

        /// <summary>Buttons held at this tick.</summary>
        public uint ButtonsHeld;
        /// <summary>Pressed at any point since the last tick (catches sub-tick taps).</summary>
        public uint ButtonsLatched;
        /// <summary>Released at any point since the last tick.</summary>
        public uint ButtonsReleasedLatched;
        /// <summary>Quantized move stick, -127..127.</summary>
        public sbyte MoveX;
        public sbyte MoveY;
        /// <summary>Quantized 0..65535 → [0, 360) degrees.</summary>
        public ushort CameraYaw;
        /// <summary>Quantized, ±32767 → ±<see cref="MaxPitchDegrees"/>.</summary>
        public short CameraPitch;
        /// <summary>Latched <see cref="TargetSwitchDirection"/>.</summary>
        public byte TargetSwitch;
        /// <summary>Explicit padding; always 0.</summary>
        public byte Reserved;

        public const float MaxPitchDegrees = 90f;

        public bool IsHeld(InputButton b) => (ButtonsHeld & (uint)b) != 0;
        public bool IsLatched(InputButton b) => (ButtonsLatched & (uint)b) != 0;
        public bool IsReleasedLatched(InputButton b) => (ButtonsReleasedLatched & (uint)b) != 0;

        public void SetHeld(InputButton b, bool held)
        {
            if (held) ButtonsHeld |= (uint)b;
            else ButtonsHeld &= ~(uint)b;
        }

        public Vector2 Move
        {
            get => new Vector2(DequantizeAxis(MoveX), DequantizeAxis(MoveY));
            set
            {
                MoveX = QuantizeAxis(value.x);
                MoveY = QuantizeAxis(value.y);
            }
        }

        public float CameraYawDegrees
        {
            get => DequantizeYaw(CameraYaw);
            set => CameraYaw = QuantizeYaw(value);
        }

        public float CameraPitchDegrees
        {
            get => DequantizePitch(CameraPitch);
            set => CameraPitch = QuantizePitch(value);
        }

        public TargetSwitchDirection TargetSwitchDir
        {
            get => (TargetSwitchDirection)TargetSwitch;
            set => TargetSwitch = (byte)value;
        }

        // --- Quantization helpers (used by input sources at the edge; the sim reads the quantized values) ---

        public static sbyte QuantizeAxis(float v)
        {
            if (float.IsNaN(v)) return 0;
            if (v > 1f) v = 1f;
            else if (v < -1f) v = -1f;
            return (sbyte)Mathf.RoundToInt(v * 127f);
        }

        public static float DequantizeAxis(sbyte q) => q / 127f;

        public static ushort QuantizeYaw(float degrees)
        {
            if (float.IsNaN(degrees) || float.IsInfinity(degrees)) return 0;
            float d = degrees % 360f;
            if (d < 0f) d += 360f;
            int q = Mathf.RoundToInt(d * (65536f / 360f));
            return (ushort)(q & 0xFFFF); // 360 wraps to 0
        }

        public static float DequantizeYaw(ushort q) => q * (360f / 65536f);

        public static short QuantizePitch(float degrees)
        {
            if (float.IsNaN(degrees)) return 0;
            if (degrees > MaxPitchDegrees) degrees = MaxPitchDegrees;
            else if (degrees < -MaxPitchDegrees) degrees = -MaxPitchDegrees;
            return (short)Mathf.RoundToInt(degrees * (32767f / MaxPitchDegrees));
        }

        public static float DequantizePitch(short q) => q * (MaxPitchDegrees / 32767f);

        public bool Equals(TickInput o) =>
            ButtonsHeld == o.ButtonsHeld && ButtonsLatched == o.ButtonsLatched &&
            ButtonsReleasedLatched == o.ButtonsReleasedLatched && MoveX == o.MoveX && MoveY == o.MoveY &&
            CameraYaw == o.CameraYaw && CameraPitch == o.CameraPitch && TargetSwitch == o.TargetSwitch &&
            Reserved == o.Reserved;

        public override bool Equals(object obj) => obj is TickInput o && Equals(o);

        public override int GetHashCode() =>
            unchecked((int)(ButtonsHeld * 31 + ButtonsLatched * 17 + ButtonsReleasedLatched * 7 + CameraYaw) ^ MoveX ^ (MoveY << 8));
    }

    /// <summary>Kinds of rare, discrete requests carried next to TickInput (Design/02, 11). Processing lands in M6.</summary>
    public enum SimCommandType : ushort
    {
        None = 0,
        Equip = 1,
        Unequip = 2,
        Socket = 3,
        Unsocket = 4,
    }

    /// <summary>A tick-stamped discrete request (equip / socket change). 20 bytes, no padding.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SimCommand
    {
        public const int Size = 20;

        public int EntityId;
        public SimCommandType Type;
        public ushort Reserved;
        public int Arg0;
        public int Arg1;
        public int Arg2;
    }

    /// <summary>Fixed-capacity per-tick command list (world-wide, applied in list order by the Input phase).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct SimCommandBuffer
    {
        public const int Capacity = SimConstants.MaxCommandsPerTick;

        public int Count;
        public int Reserved;
        internal fixed byte Bytes[Capacity * SimCommand.Size];
    }

    /// <summary>
    /// All inputs for one world tick: one <see cref="TickInput"/> per character slot (slot = entity id - 1) plus the
    /// tick's <see cref="SimCommand"/>s. Blittable; stored in the input-history ring.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct TickInputs
    {
        public const int Capacity = SimConstants.MaxCharacters;

        internal fixed byte Bytes[Capacity * TickInput.Size];
        public SimCommandBuffer Commands;
    }

    public static unsafe class TickInputsExtensions
    {
        /// <summary>Mutable access to the input of a character slot.</summary>
        public static ref TickInput AtSlot(this ref TickInputs inputs, int slot)
        {
            if ((uint)slot >= TickInputs.Capacity) throw new ArgumentOutOfRangeException(nameof(slot));
            return ref Unity.Collections.LowLevel.Unsafe.UnsafeUtility.As<byte, TickInput>(ref inputs.Bytes[slot * TickInput.Size]);
        }

        /// <summary>Mutable access by entity id (1-based).</summary>
        public static ref TickInput ForEntity(this ref TickInputs inputs, int entityId) => ref inputs.AtSlot(entityId - 1);

        /// <summary>Read a slot's input from a readonly reference (copy).</summary>
        public static TickInput Get(this in TickInputs inputs, int slot)
        {
            if ((uint)slot >= TickInputs.Capacity) throw new ArgumentOutOfRangeException(nameof(slot));
            fixed (byte* p = inputs.Bytes)
                return *(TickInput*)(p + slot * TickInput.Size);
        }

        public static void Clear(this ref TickInputs inputs)
        {
            fixed (TickInputs* p = &inputs)
                Unity.Collections.LowLevel.Unsafe.UnsafeUtility.MemClear(p, sizeof(TickInputs));
        }

        public static bool TryAddCommand(this ref TickInputs inputs, in SimCommand cmd)
        {
            ref SimCommandBuffer b = ref inputs.Commands;
            if (b.Count >= SimCommandBuffer.Capacity) return false;
            Unity.Collections.LowLevel.Unsafe.UnsafeUtility.As<byte, SimCommand>(ref b.Bytes[b.Count * SimCommand.Size]) = cmd;
            b.Count++;
            return true;
        }

        public static SimCommand GetCommand(this in TickInputs inputs, int index)
        {
            if ((uint)index >= (uint)inputs.Commands.Count) throw new ArgumentOutOfRangeException(nameof(index));
            fixed (byte* p = inputs.Commands.Bytes)
                return *(SimCommand*)(p + index * SimCommand.Size);
        }
    }
}
