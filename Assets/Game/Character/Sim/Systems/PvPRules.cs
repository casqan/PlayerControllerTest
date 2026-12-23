namespace Game.Character.Sim
{
    /// <summary>Outcome of <see cref="PvPRules.Resolve"/> for one attacker / victim pair.</summary>
    public struct PvPResult
    {
        /// <summary>False: the hit is dropped (friendly fire off, dead victim / attacker).</summary>
        public bool CanHit;
        /// <summary>False: the victim gets no sim hit-stop (PvP); only a cosmetic <see cref="SimEventType.HitStopStarted"/> flag.</summary>
        public bool VictimSimHitStop;
        /// <summary>Multiplier on the attacker's hit-stop (1 for PvE).</summary>
        public float AttackerHitStopScale;
        /// <summary>Reserved (M4): the attacker slows on a perfect dodge in PvP.</summary>
        public bool AttackerSlowOnPerfectDodge;
    }

    /// <summary>
    /// PvE / PvP differences in one place (AGENTS.md rule 11, Design/01), resolved per hit from the pair. M3 has no zones:
    /// PvP = attacker and victim are both <see cref="ArchetypeFlags.PlayerControlled"/>; everything else is PvE. Teams:
    /// same non-zero team never hits unless <see cref="CombatTuning.FriendlyFire"/>. Stateless.
    /// </summary>
    public static class PvPRules
    {
        public static PvPResult Resolve(in CharacterState attacker, in CharacterState victim, SimTables tables)
        {
            ref readonly CombatTuning tuning = ref tables.Tuning.Combat;
            PvPResult r = new PvPResult { CanHit = true, VictimSimHitStop = true, AttackerHitStopScale = 1f };
            if (victim.HasFlag(CharacterFlags.Dead) || attacker.HasFlag(CharacterFlags.Dead))
            {
                r.CanHit = false;
                return r;
            }

            // Self hits (AffectsSelf explosions) are decided by the caller; teams never block them.
            if (attacker.EntityId == victim.EntityId) return r;

            if (attacker.Team != 0 && attacker.Team == victim.Team && tuning.FriendlyFire == 0)
            {
                r.CanHit = false;
                return r;
            }

            if (IsPlayer(attacker, tables) && IsPlayer(victim, tables))
            {
                r.VictimSimHitStop = false;
                r.AttackerHitStopScale = Fixed16.ToFloat(tuning.PvPAttackerHitStopScaleFx);
                r.AttackerSlowOnPerfectDodge = true;
            }

            return r;
        }

        /// <summary>Props and the environment (no attacker): PvE; only a dead victim refuses.</summary>
        public static PvPResult ResolveEnvironment(in CharacterState victim)
        {
            return new PvPResult
            {
                CanHit = !victim.HasFlag(CharacterFlags.Dead), VictimSimHitStop = true, AttackerHitStopScale = 1f,
            };
        }

        private static bool IsPlayer(in CharacterState c, SimTables tables) =>
            tables.TryGetArchetypeOf(in c, out CharacterArchetypeRow a) && a.Has(ArchetypeFlags.PlayerControlled);
    }
}
