#if UNITY_EDITOR
namespace SS3D.Systems.Inventory.Containers.Editor
{
    /// <summary>
    /// Prefabs the remaining item recipes copy as templates. Each goes once its last recipe moves onto an
    /// <see cref="SS3D.Systems.Inventory.Items.ItemDefinition"/> (Phase M), whose base prefab names the template instead.
    /// </summary>
    public static class ItemTemplatePaths
    {
        public const string HealthScanner = MedicalTools + "HealthScanner.prefab";

        private const string MedicalTools = "Assets/Content/WorldObjects/Items/Functional/Tools/Medical/";
    }
}
#endif
