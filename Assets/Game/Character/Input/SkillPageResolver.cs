using System;
using Game.Character.Sim;

namespace Game.Character.Input
{
    /// <summary>
    /// Maps physical skill buttons + the active skill page to logical <c>SkillSlot0..7</c> bits before the sim
    /// (Design/02 "Rebinding &amp; skill pages", Design/11). Pages are selected by holding a page modifier (the next
    /// page while held) and/or cycling the base page. Total logical slots are capped at 8.
    /// <para>The slot a physical button maps to is fixed when it goes down and kept until it is released, so changing
    /// pages mid-hold never produces a spurious release / press of another slot.</para>
    /// Pure C#; the caller feeds it once per observation (frame) and passes the output to a <see cref="ButtonLatch"/>.
    /// </summary>
    public sealed class SkillPageResolver
    {
        public const int MaxLogicalSlots = 8;
        public const int MaxPhysicalButtons = 8;

        private readonly int[] _assignedSlot = new int[MaxPhysicalButtons];
        private uint _physicalHeld;
        private int _basePage;

        /// <param name="buttonsPerPage">Physical skill buttons per page (1..8). Default 4 (Design/02).</param>
        public SkillPageResolver(int buttonsPerPage = 4)
        {
            if (buttonsPerPage < 1 || buttonsPerPage > MaxPhysicalButtons)
                throw new ArgumentOutOfRangeException(nameof(buttonsPerPage));
            ButtonsPerPage = buttonsPerPage;
            PageCount = Math.Max(1, MaxLogicalSlots / buttonsPerPage);
            for (int i = 0; i < _assignedSlot.Length; i++) _assignedSlot[i] = -1;
        }

        public int ButtonsPerPage { get; }
        public int PageCount { get; }
        public int BasePage => _basePage;

        public void CyclePage(int delta)
        {
            _basePage = ((_basePage + delta) % PageCount + PageCount) % PageCount;
        }

        /// <summary>The page physical presses currently map to.</summary>
        public int ActivePage(bool modifierHeld) => (_basePage + (modifierHeld ? 1 : 0)) % PageCount;

        /// <summary>Logical slot (0..7) for physical button <paramref name="physical"/> on <paramref name="page"/>, or -1.</summary>
        public int SlotFor(int physical, int page)
        {
            if (physical < 0 || physical >= ButtonsPerPage || page < 0 || page >= PageCount) return -1;
            int slot = page * ButtonsPerPage + physical;
            return slot < MaxLogicalSlots ? slot : -1;
        }

        /// <summary>
        /// Resolve one observation. Physical masks use bit i for physical skill button i. Outputs are
        /// <see cref="InputButton"/> masks (SkillSlot bits only).
        /// </summary>
        public void Resolve(uint physicalHeld, uint physicalPressedExtra, uint physicalReleasedExtra, bool modifierHeld,
            out uint logicalHeld, out uint logicalPressedExtra, out uint logicalReleasedExtra)
        {
            int page = ActivePage(modifierHeld);
            logicalHeld = 0;
            logicalPressedExtra = 0;
            logicalReleasedExtra = 0;

            for (int i = 0; i < ButtonsPerPage; i++)
            {
                uint bit = 1u << i;
                bool wasHeld = (_physicalHeld & bit) != 0;
                bool isHeld = (physicalHeld & bit) != 0;

                // Tap inside one observation (pressed and released, not held now): report on the current page.
                if (!isHeld && (physicalPressedExtra & bit) != 0)
                {
                    int tapSlot = wasHeld ? _assignedSlot[i] : SlotFor(i, page);
                    uint tapMask = SlotMask(tapSlot);
                    logicalPressedExtra |= tapMask;
                    logicalReleasedExtra |= tapMask;
                }

                if (wasHeld && !isHeld)
                {
                    logicalReleasedExtra |= SlotMask(_assignedSlot[i]);
                    _assignedSlot[i] = -1;
                }
                else if (!wasHeld && isHeld)
                {
                    _assignedSlot[i] = SlotFor(i, page);
                }
                else if (isHeld && (physicalReleasedExtra & bit) != 0 && (physicalPressedExtra & bit) != 0)
                {
                    // Released and pressed again within the observation: close the old slot, open on the current page.
                    logicalReleasedExtra |= SlotMask(_assignedSlot[i]);
                    _assignedSlot[i] = SlotFor(i, page);
                    logicalPressedExtra |= SlotMask(_assignedSlot[i]);
                }

                if (isHeld) logicalHeld |= SlotMask(_assignedSlot[i]);
            }

            _physicalHeld = physicalHeld;
        }

        public void Reset()
        {
            _physicalHeld = 0;
            _basePage = 0;
            for (int i = 0; i < _assignedSlot.Length; i++) _assignedSlot[i] = -1;
        }

        public static uint SlotMask(int slot) =>
            slot < 0 || slot >= MaxLogicalSlots ? 0u : (uint)InputButton.SkillSlot0 << slot;
    }
}
