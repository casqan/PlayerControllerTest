using System;
using System.Collections.Generic;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Data
{
    /// <summary>One registered asset: asset GUID → stable id (Design/01, 14).</summary>
    [Serializable]
    public sealed class RegistryEntry
    {
        public string Guid;
        public int Id;
        public DefinitionKind Kind;

        /// <summary>Direct reference so runtime builds include the asset and can bake it at load (GUIDs are editor-only).</summary>
        public IdentifiedDefinition Asset;
    }

    /// <summary>A definition asset as found in the project (input to <see cref="IdRegistryData.Validate"/>).</summary>
    public readonly struct LiveDefinition
    {
        public readonly string Guid;
        public readonly int AuthoredId;
        public readonly DefinitionKind Kind;
        public readonly string Name;

        public LiveDefinition(string guid, int authoredId, DefinitionKind kind, string name)
        {
            Guid = guid;
            AuthoredId = authoredId;
            Kind = kind;
            Name = name;
        }
    }

    public enum RegistryIssueType
    {
        /// <summary>A live asset has no stable id (0).</summary>
        MissingId,

        /// <summary>Two live assets carry the same stable id (typically a duplicated asset).</summary>
        DuplicateId,

        /// <summary>A live asset carries an id that was retired (ids are never reused).</summary>
        RetiredIdInUse,

        /// <summary>A live asset with an id is not in the registry.</summary>
        Unregistered,

        /// <summary>The asset's authored id differs from the registry's id for its GUID.</summary>
        IdMismatch,

        /// <summary>The asset's kind differs from the registry's kind for its GUID.</summary>
        KindMismatch,

        /// <summary>A registry entry whose asset no longer exists (deleted while registered): retire it.</summary>
        OrphanEntry,

        /// <summary>Two registry entries share an id, or an entry's id is also in the retired list.</summary>
        CorruptRegistry,

        /// <summary>The allocation counter is not ahead of every used / retired id.</summary>
        NextIdNotAhead,

        /// <summary>A registry entry has no asset reference (runtime bake would skip it).</summary>
        MissingAssetReference,
    }

    public readonly struct RegistryIssue
    {
        public readonly RegistryIssueType Type;
        public readonly int Id;
        public readonly string Guid;
        public readonly string Message;

        public RegistryIssue(RegistryIssueType type, int id, string guid, string message)
        {
            Type = type;
            Id = id;
            Guid = guid;
            Message = message;
        }

        public override string ToString() => $"[{Type}] {Message}";
    }

    /// <summary>
    /// Serializable ID registry model (pure logic, testable without AssetDatabase): GUID → stable id, the retired-id
    /// set, and a monotonic allocation counter. IDs come only from <see cref="AllocateId"/> (or adoption of an
    /// already-authored free id) — never from asset or build order — and a retired id is never handed out again.
    /// </summary>
    [Serializable]
    public sealed class IdRegistryData
    {
        [SerializeField] private int _nextId = 1;
        [SerializeField] private List<RegistryEntry> _entries = new List<RegistryEntry>();
        [SerializeField] private List<int> _retiredIds = new List<int>();

        public int NextId => _nextId;
        public IReadOnlyList<RegistryEntry> Entries => _entries;
        public IReadOnlyList<int> RetiredIds => _retiredIds;

        public RegistryEntry FindByGuid(string guid)
        {
            foreach (RegistryEntry e in _entries)
                if (e.Guid == guid)
                    return e;
            return null;
        }

        public RegistryEntry FindById(int id)
        {
            foreach (RegistryEntry e in _entries)
                if (e.Id == id)
                    return e;
            return null;
        }

        public bool IsRetired(int id) => _retiredIds.Contains(id);

        /// <summary>True if <paramref name="id"/> is taken by an entry or retired.</summary>
        public bool IsUsedOrRetired(int id) => FindById(id) != null || IsRetired(id);

        /// <summary>Next fresh id: skips anything used or retired, and the counter only ever moves forward.</summary>
        public int AllocateId()
        {
            while (IsUsedOrRetired(_nextId)) _nextId++;
            return _nextId++;
        }

        /// <summary>
        /// Register <paramref name="guid"/> (idempotent). If it is already registered, returns its id (and refreshes the
        /// asset reference). Otherwise adopts <paramref name="authoredId"/> when it is &gt; 0, unused and not retired
        /// (e.g. the registry was merged / rebuilt), else allocates a fresh id. A duplicated asset (copy carrying the
        /// original's id) therefore gets a new id.
        /// </summary>
        public int Register(string guid, DefinitionKind kind, IdentifiedDefinition asset, int authoredId = 0)
        {
            if (string.IsNullOrEmpty(guid)) throw new ArgumentException("GUID required.", nameof(guid));
            if (kind == DefinitionKind.None) throw new ArgumentException("Kind must not be None.", nameof(kind));

            RegistryEntry existing = FindByGuid(guid);
            if (existing != null)
            {
                if (asset != null) existing.Asset = asset;
                return existing.Id;
            }

            int id = authoredId > 0 && !IsUsedOrRetired(authoredId) ? authoredId : AllocateId();
            if (id >= _nextId) _nextId = id + 1;
            _entries.Add(new RegistryEntry { Guid = guid, Id = id, Kind = kind, Asset = asset });
            _entries.Sort((a, b) => a.Id.CompareTo(b.Id));
            return id;
        }

        /// <summary>Remove the entry for <paramref name="guid"/> and retire its id forever. Returns the id or 0.</summary>
        public int Retire(string guid)
        {
            RegistryEntry e = FindByGuid(guid);
            if (e == null) return 0;
            _entries.Remove(e);
            if (!_retiredIds.Contains(e.Id))
            {
                _retiredIds.Add(e.Id);
                _retiredIds.Sort();
            }

            return e.Id;
        }

        /// <summary>
        /// Check the registry against the definition assets that exist in the project. Returns every issue found, in a
        /// deterministic order (registry checks first, then per live asset in input order, then orphans).
        /// </summary>
        public List<RegistryIssue> Validate(IReadOnlyList<LiveDefinition> live)
        {
            var issues = new List<RegistryIssue>();

            // Registry self-consistency.
            int maxId = 0;
            var seen = new HashSet<int>();
            var seenGuids = new HashSet<string>();
            foreach (RegistryEntry e in _entries)
            {
                maxId = Math.Max(maxId, e.Id);
                if (!seenGuids.Add(e.Guid ?? string.Empty))
                    issues.Add(new RegistryIssue(RegistryIssueType.CorruptRegistry, e.Id, e.Guid,
                        $"GUID {e.Guid} is registered twice."));
                if (e.Id <= 0)
                    issues.Add(new RegistryIssue(RegistryIssueType.CorruptRegistry, e.Id, e.Guid,
                        $"Entry {e.Guid} has invalid id {e.Id}."));
                if (!seen.Add(e.Id))
                    issues.Add(new RegistryIssue(RegistryIssueType.CorruptRegistry, e.Id, e.Guid,
                        $"Id {e.Id} is registered twice."));
                if (IsRetired(e.Id))
                    issues.Add(new RegistryIssue(RegistryIssueType.CorruptRegistry, e.Id, e.Guid,
                        $"Id {e.Id} is registered but also retired."));
                if (e.Asset == null)
                    issues.Add(new RegistryIssue(RegistryIssueType.MissingAssetReference, e.Id, e.Guid,
                        $"Entry {e.Id} ({e.Guid}) has no asset reference."));
            }

            foreach (int r in _retiredIds) maxId = Math.Max(maxId, r);
            if (_nextId <= maxId)
                issues.Add(new RegistryIssue(RegistryIssueType.NextIdNotAhead, _nextId, null,
                    $"NextId {_nextId} is not ahead of the highest used/retired id {maxId}."));

            // Live assets.
            var liveGuids = new HashSet<string>();
            var firstOwner = new Dictionary<int, LiveDefinition>();
            for (int i = 0; i < live.Count; i++)
            {
                LiveDefinition d = live[i];
                liveGuids.Add(d.Guid);

                if (d.AuthoredId <= 0)
                {
                    issues.Add(new RegistryIssue(RegistryIssueType.MissingId, 0, d.Guid,
                        $"'{d.Name}' has no stable id."));
                    continue;
                }

                if (firstOwner.TryGetValue(d.AuthoredId, out LiveDefinition other))
                    issues.Add(new RegistryIssue(RegistryIssueType.DuplicateId, d.AuthoredId, d.Guid,
                        $"'{d.Name}' and '{other.Name}' both use id {d.AuthoredId}."));
                else firstOwner.Add(d.AuthoredId, d);

                if (IsRetired(d.AuthoredId))
                    issues.Add(new RegistryIssue(RegistryIssueType.RetiredIdInUse, d.AuthoredId, d.Guid,
                        $"'{d.Name}' uses retired id {d.AuthoredId}; retired ids are never reused."));

                RegistryEntry e = FindByGuid(d.Guid);
                if (e == null)
                {
                    issues.Add(new RegistryIssue(RegistryIssueType.Unregistered, d.AuthoredId, d.Guid,
                        $"'{d.Name}' (id {d.AuthoredId}) is not in the registry."));
                    continue;
                }

                if (e.Id != d.AuthoredId)
                    issues.Add(new RegistryIssue(RegistryIssueType.IdMismatch, d.AuthoredId, d.Guid,
                        $"'{d.Name}' has id {d.AuthoredId}, registry says {e.Id}."));
                if (e.Kind != d.Kind)
                    issues.Add(new RegistryIssue(RegistryIssueType.KindMismatch, e.Id, d.Guid,
                        $"'{d.Name}' is {d.Kind}, registry says {e.Kind}."));
            }

            // Entries whose asset is gone.
            foreach (RegistryEntry e in _entries)
                if (!liveGuids.Contains(e.Guid))
                    issues.Add(new RegistryIssue(RegistryIssueType.OrphanEntry, e.Id, e.Guid,
                        $"Entry {e.Id} ({e.Kind}, {e.Guid}) has no asset — deleted while registered; retire it."));

            return issues;
        }
    }
}