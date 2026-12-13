using UnityEngine;

namespace Game.Character.Data
{
    /// <summary>
    /// The project's single ID registry asset (Design/01, 14): asset GUID → stable id, retired ids and the allocation
    /// counter. Edited only through the ID registry tool (Tools/Character/ID Registry, or the buttons in this asset's
    /// inspector). At load, pass it to <see cref="SimTablesBaker.Bake(DefinitionRegistry)"/> to get the sim's tables.
    /// Commit it: it is the authority that keeps ids stable and retired ids unused across branches and builds.
    /// </summary>
    [CreateAssetMenu(menuName = "Game/Character/Definition Registry", fileName = "DefinitionRegistry")]
    public sealed class DefinitionRegistry : ScriptableObject
    {
        [SerializeField] private IdRegistryData _data = new IdRegistryData();

        public IdRegistryData Data => _data;
    }
}
