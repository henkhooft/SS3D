#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using SS3D.Data.AssetDatabases;
using SS3D.Systems.Inventory.Items;
using SS3D.Systems.Tile;
using SS3D.Systems.Tile.MapEditor;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Tables;
using DB = UnityEditor.AssetDatabase;

namespace SS3D.Systems.Inventory.Containers.Editor.Content
{
    /// <summary>
    /// Registers built items where the game finds them (contributor-scale debt M2): the Items database and its Addressables
    /// entry (address = prefab name), the map editor's item asset in the definition's folder, the English examine strings,
    /// and one regeneration of the map editor catalog for the lot. The network prefab list fills itself on import.
    /// </summary>
    public static class ContentRegistrySync
    {
        private const string ItemsDatabasePath = "Assets/Content/Data/Databases/Items.asset";
        private const string ItemsDatabaseId = "c2644d7b34e956743a0bc485e7ca5e37";
        private const string ReferenceFolder = "Assets/Content/Data/ObjectAssetReferences/";
        private const string MapEditorRoot = "Assets/Content/Data/TileMap/Resources/";

        /// <summary>The item's asset reference, named after its prefab and pointed at it.</summary>
        public static ObjectAssetReference EnsureItemReference(string prefabPath)
        {
            string name = System.IO.Path.GetFileNameWithoutExtension(prefabPath);
            ObjectAssetReference reference = ImportedItemPrefab.EnsureAsset<ObjectAssetReference>(ReferenceFolder + name + ".asset");
            string id = DB.AssetPathToGUID(prefabPath);
            if (reference.Id != id || reference.Database != ItemsDatabaseId)
            {
                reference.Id = id;
                reference.Database = ItemsDatabaseId;
                EditorUtility.SetDirty(reference);
            }

            return reference;
        }

        /// <summary>The English examine name and description, and the examine card pointed at them.</summary>
        public static void WriteExamineText(ItemDefinition definition)
        {
            StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection("Examine");
            if (collection == null || collection.GetTable(new LocaleIdentifier("en")) is not StringTable table)
            {
                throw new InvalidOperationException("Missing Examine English table");
            }

            string nameKey = definition.ExamineKey + ".name";
            string descriptionKey = definition.ExamineKey + ".desc";
            if (table.GetEntry(nameKey)?.Value != definition.ExamineName || table.GetEntry(descriptionKey)?.Value != definition.ExamineDescription)
            {
                table.AddEntry(nameKey, definition.ExamineName);
                table.AddEntry(descriptionKey, definition.ExamineDescription);
                EditorUtility.SetDirty(table);
                EditorUtility.SetDirty(table.SharedData);
            }

            if (definition.Examine.Name?.TableEntryReference.Key != nameKey || definition.Examine.Description?.TableEntryReference.Key != descriptionKey)
            {
                definition.Examine.Name = new LocalizedString("Examine", nameKey);
                definition.Examine.Description = new LocalizedString("Examine", descriptionKey);
                EditorUtility.SetDirty(definition.Examine);
            }
        }

        /// <summary>Registers every built item, then regenerates the map editor catalog once.</summary>
        public static void Sync(IReadOnlyList<(string Path, ItemDefinition Definition)> definitions)
        {
            SS3D.Data.AssetDatabases.AssetDatabase items = DB.LoadAssetAtPath<SS3D.Data.AssetDatabases.AssetDatabase>(ItemsDatabasePath);
            foreach ((string path, ItemDefinition definition) in definitions)
            {
                string prefabPath = ItemDefinition.PrefabPathFor(path);
                string name = System.IO.Path.GetFileNameWithoutExtension(prefabPath);
                ObjectAssetReference reference = EnsureItemReference(prefabPath);
                AddressableAssetEntryFor(reference.Id, items, name);
                GameObject prefab = DB.LoadAssetAtPath<GameObject>(prefabPath);
                if (!items.Assets.TryGetValue(reference.Id, out UnityEngine.Object listed) || listed != prefab)
                {
                    items.Assets[reference.Id] = prefab;
                    EditorUtility.SetDirty(items);
                }

                ItemObjectSo mapItem = ImportedItemPrefab.EnsureAsset<ItemObjectSo>(MapEditorRoot + definition.MapEditorFolder.Trim('/') + "/" + name + ".asset");
                if (mapItem.PrefabAsset != reference)
                {
                    mapItem.PrefabAsset = reference;
                    EditorUtility.SetDirty(mapItem);
                }
            }

            MapEditorCatalogSo catalog = DB.LoadAssetAtPath<MapEditorCatalogSo>(MapEditorCatalogGeneration.CatalogPath);
            if (catalog != null)
            {
                catalog.Entries = MapEditorCatalogGeneration.BuildEntries();
                EditorUtility.SetDirty(catalog);
            }
        }

        private static void AddressableAssetEntryFor(string guid, SS3D.Data.AssetDatabases.AssetDatabase database, string address)
        {
            UnityEditor.AddressableAssets.Settings.AddressableAssetEntry entry =
                UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings.FindAssetEntry(guid);
            if (entry == null || entry.parentGroup != database.AssetGroup || entry.address != address)
            {
                UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings
                    .CreateOrMoveEntry(guid, database.AssetGroup).address = address;
            }
        }
    }
}
#endif
