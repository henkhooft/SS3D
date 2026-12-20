#if UNITY_EDITOR
using System;
using SS3D.Systems.Audio;
using SS3D.Systems.Examine;
using SS3D.Systems.Inventory.Items;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization.Tables;
using DB = UnityEditor.AssetDatabase;

namespace SS3D.Systems.Inventory.Containers.Editor.Content
{
    /// <summary>
    /// Moves an item from its old recipe onto a definition (Phase M): writes <c>&lt;Prefab&gt;.item.asset</c> from what the
    /// committed prefab holds today (name, weight, size, collision sound, examine card and text), so the first build changes
    /// nothing but the prefab's form (a variant of <paramref name="basePrefabPath"/>). The recipe is then deleted.
    /// </summary>
    public static class ItemDefinitionCapture
    {
        /// <summary>Writes the definition beside <paramref name="prefabPath"/>, replacing one that is there.</summary>
        public static ItemDefinition Capture(string prefabPath, string basePrefabPath, string modelPath, string meshName,
            string mapEditorFolder, bool centreMesh = true, string visualChild = "")
        {
            GameObject prefab = DB.LoadAssetAtPath<GameObject>(prefabPath);
            GameObject basePrefab = DB.LoadAssetAtPath<GameObject>(basePrefabPath);
            if (prefab == null || basePrefab == null)
            {
                throw new InvalidOperationException($"Missing {prefabPath} or {basePrefabPath}");
            }
            Item item = prefab.GetComponent<Item>();
            SimpleExaminable examinable = prefab.GetComponent<SimpleExaminable>();
            ExamineData examine = examinable != null ? new SerializedObject(examinable).FindProperty("key").objectReferenceValue as ExamineData : null;
            if (item == null || examine == null)
            {
                throw new InvalidOperationException(prefabPath + " needs an Item and an examine card to capture");
            }

            string nameKey = examine.Name.TableEntryReference.Key;
            string key = nameKey.EndsWith(".name", StringComparison.Ordinal) ? nameKey.Substring(0, nameKey.Length - ".name".Length) : nameKey;
            StringTable table = LocalizationEditorSettings.GetStringTableCollection("Examine").GetTable(new UnityEngine.Localization.LocaleIdentifier("en")) as StringTable;
            NoisyCollision noisy = prefab.GetComponent<NoisyCollision>();

            string path = ItemDefinition.DefinitionPathFor(prefabPath);
            ItemDefinition definition = DB.LoadAssetAtPath<ItemDefinition>(path);
            if (definition == null)
            {
                definition = ScriptableObject.CreateInstance<ItemDefinition>();
                DB.CreateAsset(definition, path);
            }

            SerializedObject serialized = new(definition);
            serialized.FindProperty("_basePrefab").objectReferenceValue = basePrefab;
            serialized.FindProperty("_model").objectReferenceValue = string.IsNullOrEmpty(modelPath) ? null : DB.LoadAssetAtPath<GameObject>(modelPath);
            serialized.FindProperty("_meshName").stringValue = meshName ?? "";
            serialized.FindProperty("_centreMesh").boolValue = centreMesh;
            serialized.FindProperty("_displayName").stringValue = item.Name;
            serialized.FindProperty("_examine").objectReferenceValue = examine;
            serialized.FindProperty("_examineKey").stringValue = key;
            string examineName = table != null ? table.GetEntry(key + ".name")?.Value ?? "" : "";
            serialized.FindProperty("_examineName").stringValue = examineName == item.Name ? "" : examineName;
            serialized.FindProperty("_visualChild").stringValue = visualChild ?? "";
            serialized.FindProperty("_examineDescription").stringValue = table != null ? table.GetEntry(key + ".desc")?.Value ?? "" : "";
            serialized.FindProperty("_size").enumValueIndex = (int)item.SizeClass;
            serialized.FindProperty("_weight").floatValue = new SerializedObject(item).FindProperty("_weight").floatValue;
            serialized.FindProperty("_silent").boolValue = noisy == null;
            serialized.FindProperty("_collisionMaterial").enumValueIndex = (int)(noisy != null ? noisy.Material : ItemCollisionMaterial.Metal);
            serialized.FindProperty("_mapEditorFolder").stringValue = mapEditorFolder;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(definition);
            return definition;
        }
    }
}
#endif
