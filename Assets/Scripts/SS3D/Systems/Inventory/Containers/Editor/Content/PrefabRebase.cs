#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SS3D.Systems.Inventory.Containers.Editor.Content
{
    /// <summary>
    /// Turns a prefab that was copied from a template into a variant of that template (Phase M), keeping its GUID so every
    /// reference to it holds. Each GameObject and component is matched by path, name and type; what the copy lacks is removed
    /// from the variant, what it adds is added, and every serialized value is copied across with references inside the
    /// prefab pointed at their counterparts. The caller checks the result with <see cref="PrefabSemanticDump"/>.
    /// </summary>
    public static class PrefabRebase
    {
        private static readonly HashSet<string> Skipped = new()
        {
            "m_ObjectHideFlags", "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset", "m_GameObject",
            "m_Father", "m_Children", "m_Component", "m_Script",
        };

        /// <summary>Whether the prefab at <paramref name="path"/> is already a variant of <paramref name="basePrefab"/>.</summary>
        public static bool IsVariantOf(string path, GameObject basePrefab)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            return prefab != null
                && PrefabUtility.GetPrefabAssetType(prefab) == PrefabAssetType.Variant
                && PrefabUtility.GetCorrespondingObjectFromSource(prefab) == basePrefab;
        }

        /// <summary>
        /// Rewrites the prefab at <paramref name="path"/> as a variant of <paramref name="basePrefab"/>. Returns the dump
        /// lines that differ from before (empty when the variant resolves to the same prefab).
        /// </summary>
        public static List<string> ToVariant(string path, GameObject basePrefab)
        {
            string before = PrefabSemanticDump.Of(path);
            int networkSlot = NetworkPrefabSlot(path);
            GameObject copy = PrefabUtility.LoadPrefabContents(path);
            Scene scene = EditorSceneManager.NewPreviewScene();
            string temp = Path.GetDirectoryName(path).Replace('\\', '/') + "/" + Path.GetFileNameWithoutExtension(path) + ".rebase.prefab";
            try
            {
                GameObject variant = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab, scene);
                Dictionary<Object, Object> counterparts = new();
                Match(copy, variant, counterparts);
                foreach ((Object from, Object to) in counterparts)
                {
                    CopyValues(from, to, counterparts);
                }

                variant.name = copy.name;
                if (PrefabUtility.SaveAsPrefabAsset(variant, temp) == null)
                {
                    throw new InvalidOperationException("Cannot save the variant of " + path);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(copy);
                EditorSceneManager.ClosePreviewScene(scene);
            }

            // Keep the original .meta (its GUID); take the variant's YAML.
            File.Copy(temp, path, true);
            AssetDatabase.DeleteAsset(temp);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            KeepNetworkPrefabSlot(path, networkSlot);
            return PrefabSemanticDump.Diff(before, PrefabSemanticDump.Of(path));
        }

        private const string NetworkPrefabList = "Assets/DefaultPrefabObjects.asset";

        /// <summary>The line of FishNet's spawnable list (<c>DefaultPrefabObjects</c>) that names this prefab, or -1.</summary>
        private static int NetworkPrefabSlot(string path)
        {
            string guid = ", guid: " + AssetDatabase.AssetPathToGUID(path) + ",";
            return File.ReadAllLines(NetworkPrefabList).ToList().FindIndex(line => line.StartsWith("  - {fileID:", StringComparison.Ordinal) && line.Contains(guid));
        }

        /// <summary>
        /// FishNet's spawnable list names each prefab by its root NetworkObject's file id, which the rewrite changes. FishNet then
        /// drops the stale entry and appends the prefab at the end, shifting every later prefab's id. Instead the prefab goes back
        /// to the line it held, pointed at its new root.
        /// </summary>
        private static void KeepNetworkPrefabSlot(string path, int slot)
        {
            long fileId = RootNetworkObjectFileId(path);
            if (slot < 0 || fileId == 0)
            {
                return;
            }

            string guid = AssetDatabase.AssetPathToGUID(path);
            List<string> lines = File.ReadAllLines(NetworkPrefabList).ToList();
            lines.RemoveAll(line => line.StartsWith("  - {fileID:", StringComparison.Ordinal) && line.Contains(", guid: " + guid + ","));
            lines.Insert(Math.Min(slot, lines.Count), $"  - {{fileID: {fileId}, guid: {guid}, type: 3}}");
            File.WriteAllText(NetworkPrefabList, string.Join("\n", lines) + "\n");
            AssetDatabase.ImportAsset(NetworkPrefabList, ImportAssetOptions.ForceUpdate);
        }

        private static long RootNetworkObjectFileId(string path)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Component networkObject = prefab != null ? prefab.GetComponent("NetworkObject") : null;
            return networkObject != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(networkObject, out _, out long fileId) ? fileId : 0;
        }

        private static void Match(GameObject from, GameObject to, Dictionary<Object, Object> counterparts)
        {
            counterparts[from] = to;
            MatchComponents(from, to, counterparts);

            List<Transform> unmatched = to.transform.Cast<Transform>().ToList();
            for (int i = 0; i < from.transform.childCount; i++)
            {
                Transform child = from.transform.GetChild(i);
                Transform twin = unmatched.FirstOrDefault(t => t.name == child.name);
                if (twin == null)
                {
                    // Added by the copy: clone it under the variant, then match the clone so its references remap.
                    twin = Object.Instantiate(child.gameObject, to.transform, false).transform;
                    twin.name = child.name;
                }
                else
                {
                    unmatched.Remove(twin);
                }

                twin.SetSiblingIndex(i);
                Match(child.gameObject, twin.gameObject, counterparts);
            }

            foreach (Transform extra in unmatched)
            {
                Object.DestroyImmediate(extra.gameObject);
            }
        }

        private static void MatchComponents(GameObject from, GameObject to, Dictionary<Object, Object> counterparts)
        {
            Component[] theirs = from.GetComponents<Component>().Where(c => c != null).ToArray();
            List<Component> ours = to.GetComponents<Component>().Where(c => c != null).ToList();
            foreach (Component component in theirs)
            {
                Component twin = ours.FirstOrDefault(c => c.GetType() == component.GetType());
                if (twin == null)
                {
                    twin = component is Transform ? to.transform : to.AddComponent(component.GetType());
                }
                else
                {
                    ours.Remove(twin);
                }

                counterparts[component] = twin;
            }

            // Dependants first, so a component another requires goes last.
            foreach (Component extra in ours.Where(c => c is not Transform).Reverse())
            {
                Object.DestroyImmediate(extra);
            }
        }

        private static void CopyValues(Object from, Object to, Dictionary<Object, Object> counterparts)
        {
            SerializedObject source = new(from);
            SerializedObject target = new(to);
            SerializedProperty property = source.GetIterator();
            bool enterChildren = true;
            while (property.Next(enterChildren))
            {
                enterChildren = false;
                if (!Skipped.Contains(property.name))
                {
                    target.CopyFromSerializedProperty(property);
                }
            }

            target.ApplyModifiedPropertiesWithoutUndo();

            SerializedProperty reference = target.GetIterator();
            bool changed = false;
            while (reference.Next(true))
            {
                if (reference.propertyType == SerializedPropertyType.ObjectReference
                    && reference.objectReferenceValue != null
                    && counterparts.TryGetValue(reference.objectReferenceValue, out Object twin))
                {
                    reference.objectReferenceValue = twin;
                    changed = true;
                }
            }

            if (changed)
            {
                target.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
#endif
