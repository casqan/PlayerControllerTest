using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Motor.KCC
{
    /// <summary>
    /// Keeps the physics colliders of sim props in step with <see cref="WorldState.Props"/> (Design/01, 03). The collider
    /// state is a pure function of the world (enabled = <see cref="PropState.IsSolid"/>, pose = Position / Rotation), so it
    /// is correct again after a rollback restore. Remembers what it last applied and only touches what differs; calls
    /// <c>Physics.SyncTransforms</c> only if something changed. Plumbing only, holds no gameplay state.
    /// </summary>
    public sealed class SimPropColliderSync
    {
        private readonly Collider[] _colliders = new Collider[SimConstants.MaxProps + 1];
        // 0 = unknown (apply), 1 = applied disabled, 2 = applied enabled.
        private readonly byte[] _applied = new byte[SimConstants.MaxProps + 1];
        private readonly Vector3[] _pos = new Vector3[SimConstants.MaxProps + 1];
        private readonly Quaternion[] _rot = new Quaternion[SimConstants.MaxProps + 1];

        public void Register(int propId, Collider collider)
        {
            if (propId <= 0 || propId >= _colliders.Length) throw new System.ArgumentOutOfRangeException(nameof(propId));
            _colliders[propId] = collider;
            _applied[propId] = 0;
        }

        public void Unregister(int propId)
        {
            if (propId <= 0 || propId >= _colliders.Length) return;
            _colliders[propId] = null;
            _applied[propId] = 0;
        }

        public void Sync(in WorldState world)
        {
            bool changed = false;
            for (int id = 1; id < _colliders.Length; id++)
            {
                Collider col = _colliders[id];
                if (col == null) continue;
                PropState p = PropSystem.Read(in world, id);
                byte want = (byte)(p.IsSolid ? 2 : 1);
                if (_applied[id] != want)
                {
                    col.enabled = want == 2;
                    _applied[id] = want;
                    changed = true;
                }
                if (want == 2 && (p.Position != _pos[id] || p.Rotation != _rot[id] || changed))
                {
                    if (col.transform.position != p.Position || col.transform.rotation != p.Rotation)
                    {
                        col.transform.SetPositionAndRotation(p.Position, p.Rotation);
                        changed = true;
                    }
                    _pos[id] = p.Position;
                    _rot[id] = p.Rotation;
                }
            }
            if (changed) Physics.SyncTransforms();
        }
    }
}
