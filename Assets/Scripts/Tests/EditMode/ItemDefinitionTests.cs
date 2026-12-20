using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SS3D.Systems.Audio;
using SS3D.Systems.Audio.Editor;
using SS3D.Systems.Examine;
using SS3D.Systems.Inventory.Containers.Editor;
using SS3D.Systems.Inventory.Containers.Editor.Content;
using SS3D.Systems.Inventory.Items;
using SS3D.Systems.Tile;
using UnityEditor;
using UnityEngine;

namespace EditorTests
{
    /// <summary>
    /// Items built from an <see cref="ItemDefinition"/> (contributor-scale debt Phase M): each prefab is a variant of the
    /// definition's base and holds the values its definition owns, the old central tables leave it out, and it is
    /// registered where the game and the map editor find it. A mismatch means the definition was edited and the items not
    /// rebuilt: run <c>ItemContentBuilder.BuildAll</c> (SS3D → Inventory → Run Content Prefab Recipes).
    /// </summary>
    public sealed class ItemDefinitionTests
    {
        private const string MapEditorRoot = "Assets/Content/Data/TileMap/Resources/";

        private static List<(string Path, ItemDefinition Definition)> Definitions => ItemContentBuilder.AllDefinitions().ToList();

        [Test]
        public void SomeItemsAreDefined()
        {
            Assert.That(Definitions, Is.Not.Empty, "No item definitions found; check the asset search.");
        }

        [Test]
        public void EachDefinedPrefabIsAVariantOfItsBase()
        {
            List<string> failures = new();
            foreach ((string path, ItemDefinition definition) in Definitions)
            {
                string prefabPath = ItemDefinition.PrefabPathFor(path);
                if (!PrefabRebase.IsVariantOf(prefabPath, definition.BasePrefab))
                {
                    failures.Add($"{prefabPath} is not a variant of {AssetDatabase.GetAssetPath(definition.BasePrefab)}");
                }
            }

            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        [Test]
        public void EachDefinedPrefabHoldsItsDefinitionsValues()
        {
            List<string> failures = new();
            foreach ((string path, ItemDefinition definition) in Definitions)
            {
                string prefabPath = ItemDefinition.PrefabPathFor(path);
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Item item = prefab != null ? prefab.GetComponent<Item>() : null;
                if (item == null)
                {
                    failures.Add($"{prefabPath} is missing or has no Item");
                    continue;
                }

                NoisyCollision noisy = prefab.GetComponent<NoisyCollision>();
                SimpleExaminable examinable = prefab.GetComponent<SimpleExaminable>();
                Object card = examinable != null ? new SerializedObject(examinable).FindProperty("key").objectReferenceValue : null;
                Check(failures, prefabPath, "name", definition.DisplayName, item.Name);
                Check(failures, prefabPath, "size", definition.Size, item.SizeClass);
                Check(failures, prefabPath, "weight", definition.Weight, new SerializedObject(item).FindProperty("_weight").floatValue);
                Check(failures, prefabPath, "collision sound", definition.Silent ? "silent" : definition.CollisionMaterial.ToString(),
                    noisy == null ? "silent" : noisy.Material.ToString());
                Check(failures, prefabPath, "examine card", definition.Examine, card);
            }

            Assert.That(failures, Is.Empty, "Rebuild the defined items:\n" + string.Join("\n", failures));
        }

        [Test]
        public void TheOldTablesDoNotListADefinedItem()
        {
            HashSet<string> defined = new(Definitions.Select(d => ItemDefinition.PrefabPathFor(d.Path)));
            List<string> listed = ItemSizeWeightTable.Entries.Select(e => e.PrefabPath).Where(defined.Contains).ToList();
            listed.AddRange(AudioContentPrefabRecipes.FindDrift().Where(line => line.Contains("item definition")));
            Assert.That(listed, Is.Empty, "A definition owns these; remove the table entries:\n" + string.Join("\n", listed));
        }

        [Test]
        public void EachDefinitionIsComplete()
        {
            List<string> failures = new();
            foreach ((string path, ItemDefinition definition) in Definitions)
            {
                if (definition.BasePrefab == null || definition.BasePrefab.GetComponent<Item>() == null)
                {
                    failures.Add(path + ": the base prefab must be an item");
                }

                if (string.IsNullOrEmpty(definition.DisplayName) || string.IsNullOrEmpty(definition.ExamineKey) || definition.Examine == null)
                {
                    failures.Add(path + ": needs a display name, an examine card and an examine key");
                }

                if (definition.Model != null && string.IsNullOrEmpty(definition.MeshName))
                {
                    failures.Add(path + ": names a model but no mesh");
                }

                float tenths = definition.Weight * 10f;
                if (definition.Weight <= 0f || Mathf.Abs(tenths - Mathf.Round(tenths)) > 0.001f)
                {
                    failures.Add(path + ": weight must be a positive multiple of 0.1");
                }
            }

            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        [Test]
        public void EachDefinedItemIsRegistered()
        {
            SS3D.Data.AssetDatabases.AssetDatabase items =
                AssetDatabase.LoadAssetAtPath<SS3D.Data.AssetDatabases.AssetDatabase>("Assets/Content/Data/Databases/Items.asset");
            List<string> failures = new();
            foreach ((string path, ItemDefinition definition) in Definitions)
            {
                string prefabPath = ItemDefinition.PrefabPathFor(path);
                string name = System.IO.Path.GetFileNameWithoutExtension(prefabPath);
                string guid = AssetDatabase.AssetPathToGUID(prefabPath);
                if (!items.Assets.TryGetValue(guid, out Object listed) || listed != AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath))
                {
                    failures.Add(name + " is not in the Items database");
                }

                ItemObjectSo mapItem = AssetDatabase.LoadAssetAtPath<ItemObjectSo>(MapEditorRoot + definition.MapEditorFolder.Trim('/') + "/" + name + ".asset");
                if (mapItem == null || mapItem.PrefabAsset == null || mapItem.PrefabAsset.Id != guid)
                {
                    failures.Add(name + " has no map editor entry in " + definition.MapEditorFolder);
                }
            }

            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        private static void Check<T>(List<string> failures, string prefab, string field, T expected, T actual)
        {
            if (!Equals(expected, actual))
            {
                failures.Add($"{prefab}: {field} is {actual}, its definition says {expected}");
            }
        }
    }
}
