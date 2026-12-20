using SS3D.Systems.Audio;
using SS3D.Systems.Examine;
using UnityEngine;

namespace SS3D.Systems.Inventory.Items
{
    /// <summary>
    /// The data an item is built from (contributor-scale debt M1, TECH_DEBT §1.44). One asset sits beside the item's prefab,
    /// named <c>&lt;Prefab&gt;.item.asset</c>, and is the only writer of the fields below: the editor's
    /// <c>ItemContentBuilder</c> makes the prefab a variant of <see cref="BasePrefab"/> and writes them, and the central
    /// tables (size and weight, collision sounds) leave a defined item alone. Everything else (pose, grip, icon, behaviour
    /// components) is the variant's own and is never rewritten. Editor data: nothing at runtime loads it.
    /// </summary>
    [CreateAssetMenu(menuName = "SS3D/Item Definition", fileName = "Item.item")]
    public sealed class ItemDefinition : ScriptableObject
    {
        /// <summary>The suffix that pairs a definition with its prefab: <c>Gauze.item.asset</c> builds <c>Gauze.prefab</c>.</summary>
        public const string Suffix = ".item.asset";

        [Tooltip("The prefab this item is a variant of; it brings the behaviour (a patch, a scanner).")]
        [SerializeField]
        private GameObject _basePrefab;

        [Tooltip("The FBX the visual comes from (Tools/export_item_meshes.py). Empty keeps the base's visual.")]
        [SerializeField]
        private GameObject _model;

        [Tooltip("The mesh in the model to draw; baked to <prefab name>Mesh.asset beside the model.")]
        [SerializeField]
        private string _meshName;

        [Tooltip("Shift the baked mesh onto its bounds centre.")]
        [SerializeField]
        private bool _centreMesh = true;

        [Tooltip("A child that draws the mesh instead of the root (a peel that squashes without moving the networked root). Empty draws on the root.")]
        [SerializeField]
        private string _visualChild;

        [Tooltip("Children of the base that survive the visual swap (the grip).")]
        [SerializeField]
        private string[] _keepChildren = { "Attachment" };

        [SerializeField]
        private string _displayName;

        [Tooltip("The examine card; its name and description strings live in the Examine table under the key below.")]
        [SerializeField]
        private ExamineData _examine;

        [Tooltip("The examine card's title. Empty uses the display name.")]
        [SerializeField]
        private string _examineName;

        [Tooltip("Examine table key prefix: <key>.name and <key>.desc.")]
        [SerializeField]
        private string _examineKey;

        [TextArea(2, 6)]
        [SerializeField]
        private string _examineDescription;

        [SerializeField]
        private SizeClass _size = SizeClass.Normal;

        [Tooltip("Roughly kilograms, a multiple of 0.1; per unit for a stack.")]
        [SerializeField]
        private float _weight = 0.1f;

        [Tooltip("Lands without a sound (cloth, soft food).")]
        [SerializeField]
        private bool _silent;

        [SerializeField]
        private ItemCollisionMaterial _collisionMaterial = ItemCollisionMaterial.Metal;

        [Tooltip("Map editor family: the folder under Assets/Content/Data/TileMap/Resources/ (e.g. Items/Consumables/Chemical).")]
        [SerializeField]
        private string _mapEditorFolder;

        public GameObject BasePrefab => _basePrefab;

        public GameObject Model => _model;

        public string MeshName => _meshName;

        public bool CentreMesh => _centreMesh;

        public string VisualChild => _visualChild;

        public string[] KeepChildren => _keepChildren;

        public string DisplayName => _displayName;

        public ExamineData Examine => _examine;

        public string ExamineName => string.IsNullOrEmpty(_examineName) ? _displayName : _examineName;

        public string ExamineKey => _examineKey;

        public string ExamineDescription => _examineDescription;

        public SizeClass Size => _size;

        public float Weight => _weight;

        public bool Silent => _silent;

        public ItemCollisionMaterial CollisionMaterial => _collisionMaterial;

        public string MapEditorFolder => _mapEditorFolder;

        /// <summary>The prefab a definition at <paramref name="definitionPath"/> builds.</summary>
        public static string PrefabPathFor(string definitionPath) =>
            definitionPath.EndsWith(Suffix) ? definitionPath.Substring(0, definitionPath.Length - Suffix.Length) + ".prefab" : null;

        /// <summary>The definition that would build the prefab at <paramref name="prefabPath"/>.</summary>
        public static string DefinitionPathFor(string prefabPath) =>
            prefabPath.EndsWith(".prefab") ? prefabPath.Substring(0, prefabPath.Length - ".prefab".Length) + Suffix : null;

#if UNITY_EDITOR
        /// <summary>Whether a definition builds the prefab at <paramref name="prefabPath"/>, so the central tables leave it alone.</summary>
        public static bool IsDefined(string prefabPath)
        {
            string path = DefinitionPathFor(prefabPath);
            return path != null && UnityEditor.AssetDatabase.LoadAssetAtPath<ItemDefinition>(path) != null;
        }
#endif
    }
}
