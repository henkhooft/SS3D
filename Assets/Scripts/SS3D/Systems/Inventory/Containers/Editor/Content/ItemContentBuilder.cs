#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using SS3D.Data.AssetDatabases;
using SS3D.Systems.Audio;
using SS3D.Systems.Examine;
using SS3D.Systems.Inventory.Items;
using UnityEditor;
using UnityEngine;
using DB = UnityEditor.AssetDatabase;
using Object = UnityEngine.Object;

namespace SS3D.Systems.Inventory.Containers.Editor.Content
{
    /// <summary>
    /// Builds each item from its <see cref="ItemDefinition"/> (contributor-scale debt M2, TECH_DEBT §1.44): the prefab is a
    /// variant of the definition's base, and only the fields the definition owns are written, each in place, so a rerun on
    /// committed content changes nothing and hand tuning on the variant (pose, grip, icon, extra behaviour) survives.
    /// <see cref="ContentRegistrySync"/> then registers what was built.
    /// </summary>
    public static class ItemContentBuilder
    {
        /// <summary>Every definition under Assets, by path.</summary>
        public static IEnumerable<(string Path, ItemDefinition Definition)> AllDefinitions() =>
            DB.FindAssets("t:" + nameof(ItemDefinition))
                .Select(DB.GUIDToAssetPath)
                .Where(path => path.EndsWith(ItemDefinition.Suffix, StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => (path, DB.LoadAssetAtPath<ItemDefinition>(path)));

        /// <summary>Builds every definition, then syncs the registries once. Returns how many prefabs were built.</summary>
        public static int BuildAll()
        {
            List<(string Path, ItemDefinition Definition)> all = AllDefinitions().ToList();
            foreach ((string path, ItemDefinition definition) in all)
            {
                Build(path, definition);
            }

            ContentRegistrySync.Sync(all);
            DB.SaveAssets();
            return all.Count;
        }

        /// <summary>Creates or updates the prefab of one definition.</summary>
        public static void Build(string definitionPath, ItemDefinition definition)
        {
            string prefabPath = ItemDefinition.PrefabPathFor(definitionPath);
            Validate(definitionPath, definition);
            EnsureVariant(prefabPath, definition.BasePrefab);

            Mesh mesh = null;
            Material[] materials = null;
            if (definition.Model != null)
            {
                string modelPath = DB.GetAssetPath(definition.Model);
                string meshPath = System.IO.Path.GetDirectoryName(modelPath).Replace('\\', '/') + "/"
                    + System.IO.Path.GetFileNameWithoutExtension(prefabPath) + "Mesh.asset";
                mesh = ImportedItemPrefab.BakeMesh(modelPath, definition.MeshName, meshPath, definition.CentreMesh, out _,
                    out Material[] sourceMaterials);
                materials = ImportedItemPrefab.PaletteMaterials(sourceMaterials);
            }

            ObjectAssetReference reference = ContentRegistrySync.EnsureItemReference(prefabPath);
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                if (mesh != null)
                {
                    ApplyVisual(root, mesh, materials, definition.KeepChildren, definition.VisualChild);
                }

                ApplyItem(root, reference, definition);
                ApplyCollisionSound(root, definition);
                ApplyExamine(root, definition);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void Validate(string path, ItemDefinition definition)
        {
            string problem = definition.BasePrefab == null ? "has no base prefab"
                : string.IsNullOrEmpty(definition.DisplayName) ? "has no display name"
                : definition.Examine == null || string.IsNullOrEmpty(definition.ExamineKey) ? "has no examine card and key"
                : string.IsNullOrEmpty(definition.MapEditorFolder) ? "has no map editor folder"
                : definition.Model != null && string.IsNullOrEmpty(definition.MeshName) ? "names a model but no mesh"
                : null;
            if (problem != null)
            {
                throw new InvalidOperationException(path + " " + problem);
            }
        }

        /// <summary>A new item becomes a variant of its base; an existing one built another way is converted once.</summary>
        private static void EnsureVariant(string prefabPath, GameObject basePrefab)
        {
            if (DB.LoadAssetAtPath<GameObject>(prefabPath) == null)
            {
                GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab);
                try
                {
                    instance.name = System.IO.Path.GetFileNameWithoutExtension(prefabPath);
                    PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
                }
                finally
                {
                    Object.DestroyImmediate(instance);
                }

                return;
            }

            if (!PrefabRebase.IsVariantOf(prefabPath, basePrefab))
            {
                List<string> diff = PrefabRebase.ToVariant(prefabPath, basePrefab);
                if (diff.Count > 0)
                {
                    Debug.LogWarning($"[ItemContentBuilder] {prefabPath} as a variant differs from the copy it was:\n" + string.Join("\n", diff.Take(40)));
                }
            }
        }

        /// <summary>
        /// The definition's mesh on the root, drawn with the palette, in a box collider fitted to it. The base's own visual
        /// children (all but the kept ones) and its other colliders go; children and colliders the variant added are the
        /// variant's and stay. Everything is updated in place, so a rerun writes nothing new.
        /// </summary>
        private static void ApplyVisual(GameObject root, Mesh mesh, Material[] materials, string[] keep, string visualChild)
        {
            foreach (Transform child in root.transform.Cast<Transform>().ToArray())
            {
                if (!keep.Contains(child.name) && child.name != visualChild && FromBase(child.gameObject))
                {
                    Object.DestroyImmediate(child.gameObject);
                }
            }

            GameObject drawer = root;
            if (!string.IsNullOrEmpty(visualChild))
            {
                drawer = ImportedItemPrefab.EnsureChild(root, visualChild).gameObject;
                if (root.TryGetComponent(out MeshRenderer rootRenderer))
                {
                    Object.DestroyImmediate(rootRenderer);
                }

                if (root.TryGetComponent(out MeshFilter rootFilter))
                {
                    Object.DestroyImmediate(rootFilter);
                }
            }

            if (!drawer.TryGetComponent(out MeshFilter filter))
            {
                filter = drawer.AddComponent<MeshFilter>();
            }

            filter.sharedMesh = mesh;
            if (!drawer.TryGetComponent(out MeshRenderer renderer))
            {
                renderer = drawer.AddComponent<MeshRenderer>();
            }

            renderer.sharedMaterials = materials;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            BoxCollider box = root.GetComponent<BoxCollider>();
            foreach (Collider collider in root.GetComponents<Collider>())
            {
                if (collider != box && FromBase(collider))
                {
                    Object.DestroyImmediate(collider);
                }
            }

            if (box == null)
            {
                box = root.AddComponent<BoxCollider>();
            }

            box.center = mesh.bounds.center;
            box.size = mesh.bounds.size;
        }

        /// <summary>Whether the variant inherits this from its base, rather than adding it itself.</summary>
        private static bool FromBase(Object part) => PrefabUtility.GetCorrespondingObjectFromSource(part) != null;

        private static void ApplyItem(GameObject root, ObjectAssetReference reference, ItemDefinition definition)
        {
            Item item = root.GetComponent<Item>();
            if (item == null)
            {
                throw new InvalidOperationException(root.name + "'s base has no Item");
            }

            SerializedObject serialized = new(item);
            serialized.FindProperty("_asset").objectReferenceValue = reference;
            serialized.FindProperty("_name").stringValue = definition.DisplayName;
            serialized.FindProperty("_weight").floatValue = definition.Weight;
            serialized.FindProperty("_sizeClass").enumValueIndex = (int)definition.Size;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ApplyCollisionSound(GameObject root, ItemDefinition definition)
        {
            root.TryGetComponent(out NoisyCollision noisy);
            if (definition.Silent)
            {
                if (noisy != null)
                {
                    Object.DestroyImmediate(noisy);
                }

                return;
            }

            if (noisy == null)
            {
                noisy = root.AddComponent<NoisyCollision>();
            }

            SerializedObject serialized = new(noisy);
            serialized.FindProperty("_material").enumValueIndex = (int)definition.CollisionMaterial;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ApplyExamine(GameObject root, ItemDefinition definition)
        {
            ContentRegistrySync.WriteExamineText(definition);
            if (!root.TryGetComponent(out SimpleExaminable examinable))
            {
                examinable = root.AddComponent<SimpleExaminable>();
            }

            SerializedObject serialized = new(examinable);
            serialized.FindProperty("key").objectReferenceValue = definition.Examine;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
#endif
