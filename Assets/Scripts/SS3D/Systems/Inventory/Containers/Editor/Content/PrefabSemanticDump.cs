#if UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SS3D.Systems.Inventory.Containers.Editor.Content
{
    /// <summary>
    /// What a prefab resolves to, as text with no file ids: each GameObject by its path, each component by type and index,
    /// each serialized value, and each reference either to an asset (GUID) or to an object inside the prefab (its path).
    /// Two prefabs with the same dump behave the same, whether one is a copy and the other a variant (Phase M's prefab
    /// diff). Prefab bookkeeping (instance links, override lists) is left out.
    /// </summary>
    public static class PrefabSemanticDump
    {
        private static readonly HashSet<string> Ignored = new()
        {
            "m_ObjectHideFlags", "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset", "m_GameObject",
            "m_Father", "m_Children", "m_Component", "m_EditorHideFlags", "m_EditorClassIdentifier", "m_Script",
        };

        /// <summary>The dump of the prefab asset at <paramref name="path"/>.</summary>
        public static string Of(string path)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                return Of(root);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>The dump of a loaded hierarchy.</summary>
        public static string Of(GameObject root)
        {
            Dictionary<Object, string> local = new();
            List<(string Path, Object Target)> objects = new();
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                string path = PathOf(root.transform, transform);
                local[transform.gameObject] = path;
                objects.Add((path, transform.gameObject));
                Dictionary<System.Type, int> seen = new();
                foreach (Component component in transform.GetComponents<Component>())
                {
                    if (component == null)
                    {
                        objects.Add((path + "#missing", null));
                        continue;
                    }

                    seen.TryGetValue(component.GetType(), out int index);
                    seen[component.GetType()] = index + 1;
                    string id = $"{path}#{component.GetType().FullName}[{index}]";
                    local[component] = id;
                    objects.Add((id, component));
                }
            }

            StringBuilder text = new();
            foreach ((string id, Object target) in objects.OrderBy(o => o.Path, System.StringComparer.Ordinal))
            {
                text.Append(id).Append('\n');
                if (target == null)
                {
                    continue;
                }

                SerializedProperty property = new SerializedObject(target).GetIterator();
                bool enterChildren = true;
                while (property.Next(enterChildren))
                {
                    enterChildren = property.propertyType == SerializedPropertyType.Generic;
                    if (property.depth == 0 && Ignored.Contains(property.name))
                    {
                        enterChildren = false;
                        continue;
                    }

                    if (property.name == "m_RootOrder" || property.name == "m_LocalEulerAnglesHint")
                    {
                        continue;
                    }

                    string value = ValueOf(property, local);
                    if (value != null)
                    {
                        text.Append("  ").Append(property.propertyPath).Append(" = ").Append(value).Append('\n');
                    }
                }
            }

            return text.ToString();
        }

        /// <summary>Lines in one dump and not the other, prefixed - and +, or empty when they match.</summary>
        public static List<string> Diff(string before, string after)
        {
            string[] a = before.Split('\n');
            string[] b = after.Split('\n');
            HashSet<string> inB = new(b);
            HashSet<string> inA = new(a);
            List<string> diff = a.Where(line => !inB.Contains(line)).Select(line => "- " + line).ToList();
            diff.AddRange(b.Where(line => !inA.Contains(line)).Select(line => "+ " + line));
            return diff;
        }

        private static string PathOf(Transform root, Transform transform)
        {
            if (transform == root)
            {
                return "/";
            }

            List<string> names = new();
            for (Transform current = transform; current != root; current = current.parent)
            {
                names.Add(current.name + "@" + current.GetSiblingIndex().ToString(CultureInfo.InvariantCulture));
            }

            names.Reverse();
            return "/" + string.Join("/", names);
        }

        private static string ValueOf(SerializedProperty property, Dictionary<Object, string> local)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Generic:
                    return property.isArray ? "size " + property.arraySize.ToString(CultureInfo.InvariantCulture) : null;
                case SerializedPropertyType.ObjectReference:
                case SerializedPropertyType.ExposedReference:
                    Object reference = property.propertyType == SerializedPropertyType.ObjectReference
                        ? property.objectReferenceValue
                        : property.exposedReferenceValue;
                    return Reference(reference, local);
                case SerializedPropertyType.ManagedReference:
                    return property.managedReferenceFullTypename;
                case SerializedPropertyType.Float:
                    return property.doubleValue.ToString("R", CultureInfo.InvariantCulture);
                case SerializedPropertyType.String:
                    return "\"" + property.stringValue + "\"";
                default:
                    return property.boxedValue is System.IFormattable formattable
                        ? formattable.ToString(null, CultureInfo.InvariantCulture)
                        : property.boxedValue?.ToString() ?? "null";
            }
        }

        private static string Reference(Object reference, Dictionary<Object, string> local)
        {
            if (reference == null)
            {
                return "null";
            }

            if (local.TryGetValue(reference, out string id))
            {
                return "local " + id;
            }

            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(reference, out string guid, out long fileId))
            {
                return $"asset {guid}:{fileId}";
            }

            return "object " + reference.GetType().Name + " " + reference.name;
        }
    }
}
#endif
