using System;
using UnityEngine;

namespace Game.Character.Sim
{
    /// <summary>
    /// The single sim entry point (Design/00, 01). Each phase runs for every active character in ascending entity-id
    /// (= slot) order before the next phase starts. Per-entity work is done by stateless systems on
    /// <c>ref CharacterState</c>; cross-entity effects go through <see cref="WorldState.Pending"/>.
    /// Phases not yet implemented are explicit empty stubs so later tasks fill them in place.
    /// </summary>
    public static class WorldSimulation
    {
        /// <summary>
        /// Advance <paramref name="world"/> by one tick. <paramref name="ctx"/>.Tick must equal world.Tick (the tick being
        /// simulated); afterwards world.Tick is incremented. Snapshotting and hashing ("Events + snapshot") are done by
        /// the caller on the returned state (see <see cref="SimRunner"/>), because the rings live outside WorldState.
        /// </summary>
        public static void SimulateWorld(ref WorldState world, in TickInputs inputs, in SimContext ctx)
        {
            if (ctx.Tick != world.Tick)
                throw new InvalidOperationException($"SimContext.Tick {ctx.Tick} != WorldState.Tick {world.Tick}.");
            if (ctx.Motor == null)
                throw new InvalidOperationException("SimContext.Motor is null.");

            PhaseInput(ref world, in inputs, in ctx);          // 1
            PhaseEdges(ref world, in inputs, in ctx);          // 2
            PhaseBuffer(ref world, in inputs, in ctx);         // 3
            PhaseTargeting(ref world, in inputs, in ctx);      // 4
            PhaseAction(ref world, in inputs, in ctx);         // 5
            PhaseResources(ref world, in inputs, in ctx);      // 6
            PhaseMovementMode(ref world, in inputs, in ctx);   // 7
            PhaseVelocity(ref world, in inputs, in ctx);       // 8
            PhaseMotor(ref world, in ctx);                     // 9
            PhaseSoftSeparation(ref world, in ctx);            // 10
            PhaseHitDetection(ref world, in ctx);              // 11
            PhaseProjectiles(ref world, in ctx);               // 12
            PhaseReactions(ref world, in ctx);                 // 13
            PhaseEvents(ref world, in ctx);                    // 14

            world.Tick++;
        }

        // 1. Input: start-of-tick housekeeping + SimCommands (equip changes etc. land in M6).
        private static void PhaseInput(ref WorldState world, in TickInputs inputs, in SimContext ctx)
        {
            WorldStateOps.ClearEvents(ref world);
            // SimCommands: applied in list order once equipment exists (M6). Nothing to apply in M1.
        }

        // 2. Edges: press / release / hold derivation, tap/hold intents (task 04, Design/02).
        private static void PhaseEdges(ref WorldState world, in TickInputs inputs, in SimContext ctx)
        {
            ref readonly InputTuning tuning = ref ctx.Tables.Tuning.Input;
            for (int slot = 0; slot < CharacterArray.Capacity; slot++)
            {
                ref CharacterState c = ref world.CharacterAtSlot(slot);
                if (c.Active == 0) continue;
                // IntentContext from the current action's transitions / the entry table (combo graph); None without a moveset.
                IntentContext context = ActionInput.BuildContext(in c, ctx.Tables);
                InputEdgeSystem.Tick(ref c, inputs.Get(slot), in context, in tuning);
            }
        }

        // 3. Buffer: accept / replace / expire intents (M2, Design/04).
        private static void PhaseBuffer(ref WorldState world, in TickInputs inputs, in SimContext ctx)
        {
            for (int slot = 0; slot < CharacterArray.Capacity; slot++)
            {
                ref CharacterState c = ref world.CharacterAtSlot(slot);
                if (c.Active == 0) continue;
                BufferSystem.Tick(ref c, inputs.Get(slot), in ctx);
            }
        }

        // 4. Targeting: soft target, lock-on, switching (Design/09).
        private static void PhaseTargeting(ref WorldState world, in TickInputs inputs, in SimContext ctx) { }

        // 5. Action: advance per-entity time scale (16.16), then the action timeline (M2, Design/04, 08).
        private static void PhaseAction(ref WorldState world, in TickInputs inputs, in SimContext ctx)
        {
            for (int slot = 0; slot < CharacterArray.Capacity; slot++)
            {
                ref CharacterState c = ref world.CharacterAtSlot(slot);
                if (c.Active == 0) continue;
                HitStopSystem.Tick(ref c, in ctx); // head of 5: hit-stop bookkeeping before the time scale advances
                ActionSystem.Tick(ref c, inputs.Get(slot), in ctx, ref world.Events);
            }
        }

        // 6. Resources: regen, cooldowns, drains (M3, Design/10).
        private static void PhaseResources(ref WorldState world, in TickInputs inputs, in SimContext ctx)
        {
            for (int slot = 0; slot < CharacterArray.Capacity; slot++)
            {
                ref CharacterState c = ref world.CharacterAtSlot(slot);
                if (c.Active == 0) continue;
                ResourceSystem.Run(ref c, in ctx, ref world.Events);
            }
        }

        // 7. Movement mode: grounding / landing, jump, mode transitions, locomotion velocity, facing, gravity scale
        //    (Design/03). Emits Jumped / Landed.
        private static void PhaseMovementMode(ref WorldState world, in TickInputs inputs, in SimContext ctx)
        {
            for (int slot = 0; slot < CharacterArray.Capacity; slot++)
            {
                ref CharacterState c = ref world.CharacterAtSlot(slot);
                if (c.Active == 0) continue;
                MovementModeSystem.Tick(ref c, inputs.Get(slot), in ctx, ref world.Events);
            }
        }

        // 8. Velocity composition (Design/03): planar = locomotion × weight + action motion + external;
        //    VerticalVelocity += gravity × GravityScale × dt, applied exactly once, here. Scaled by the entity's time scale.
        private static void PhaseVelocity(ref WorldState world, in TickInputs inputs, in SimContext ctx)
        {
            ref readonly MovementTuning tuning = ref ctx.Tables.Tuning.Movement;
            float dt = ctx.Dt;
            for (int slot = 0; slot < CharacterArray.Capacity; slot++)
            {
                ref CharacterState c = ref world.CharacterAtSlot(slot);
                if (c.Active == 0) continue;
                // Pending impulse from a finished hit-stop lands first (M3), then the action overrides (weight, gravity
                // scale, facing) and action motion, after the mode defaults of phase 7.
                ReactionSystem.ApplyPendingImpulse(ref c, in ctx);
                ActionMovement.Tick(ref c, ref world, inputs.Get(slot), in ctx, out Vector3 actionMotion);
                VelocityComposer.Tick(ref c, in tuning, dt, actionMotion);
            }
        }

        // 9. Motor: collision resolution through ICharacterMotor (KCC adapter / test motor).
        private static void PhaseMotor(ref WorldState world, in SimContext ctx)
        {
            ICharacterMotor motor = ctx.Motor;
            float dt = ctx.Dt;
            // Sim prop colliders follow WorldState.Props every tick (also after a rollback restore); optional capability.
            (motor as ISimPropColliders)?.SyncProps(in world);
            for (int slot = 0; slot < CharacterArray.Capacity; slot++)
            {
                ref CharacterState c = ref world.CharacterAtSlot(slot);
                if (c.Active == 0) continue;

                ref MotorState m = ref c.Motor;
                m.PreviousPosition = m.Position;
                m.PreviousRotation = m.Rotation;

                float scale = Fixed16.ToFloat(c.TimeScale.DeltaFx);
                Vector3 desired = (m.PlanarVelocity + Vector3.up * m.VerticalVelocity) * scale;
                c.MotorHits = default;
                motor.Move(c.EntityId, ref m, desired, c.Movement.DesiredRotation, dt, ref c.MotorHits);

                if (m.UngroundTicks > 0) m.UngroundTicks--;
            }
        }

        // 10. Soft separation: symmetric planar push of overlapping capsules, pairs in (lower id, higher id) order (Design/03).
        private static void PhaseSoftSeparation(ref WorldState world, in SimContext ctx) =>
            SoftSeparationSystem.Run(ref world, in ctx);

        // 11. Hit detection: swept hitboxes → registry → world queue (M3, Design/07).
        private static void PhaseHitDetection(ref WorldState world, in SimContext ctx)
        {
            HitDetectionSystem.Run(ref world, in ctx);
            PropSystem.RunDetonations(ref world, in ctx);
        }

        // 12. Projectiles: step / sweep / bounce / detonate (M5, Design/07).
        private static void PhaseProjectiles(ref WorldState world, in SimContext ctx) { }

        // 13. Reactions: apply the world queue in (target id, source id, source sequence) order (M3, Design/06).
        //     The queue is always emptied at the end of the tick.
        private static void PhaseReactions(ref WorldState world, in SimContext ctx)
        {
            ReactionSystem.Run(ref world, in ctx);
            PropSystem.Run(ref world, in ctx);
            WorldStateOps.ClearPending(ref world);
        }

        // 14. Events: this tick's SimEvent set is final - built in deterministic (phase, entity-id) order by
        // SimEvents.Emit with content-derived ids and dedup; it stays in WorldState.Events so the snapshot of tick+1
        // carries it to the presenter (SimEventPresenter diffs per-tick sets after replays). Snapshot + hash: caller
        // (SimRunner), because the rings live outside WorldState. Nothing to do here.
        private static void PhaseEvents(ref WorldState world, in SimContext ctx) { }
    }
}
