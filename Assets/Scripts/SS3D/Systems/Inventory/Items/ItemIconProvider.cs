using System;
using System.Collections.Generic;
using Coimbra;
using SS3D.Logging;
using SS3D.Systems.Inventory.Containers;
using SS3D.Utils;
using UnityEngine;

namespace SS3D.Systems.Inventory.Items
{
    /// <summary>
    /// Owns an <see cref="Item"/>'s inventory icon: the cached slot sprite, the HUD sprite choice, and rendering the icon
    /// from a preview clone without stored items or interaction outlines. <see cref="Item.ItemSprite"/>,
    /// <see cref="Item.GetHudSprite"/>, <see cref="Item.GenerateIcon"/> and <see cref="Item.PrepareIconClone"/>
    /// delegate to it.
    /// </summary>
    internal sealed class ItemIconProvider
    {
        private readonly Item _item;

        private Sprite _sprite;

        internal ItemIconProvider(Item item)
        {
            _item = item;
        }

        /// <summary>
        /// The sprite that is shown in the container slot, generated on first use. Setting null makes the next read
        /// generate it again.
        /// </summary>
        internal Sprite SlotSprite
        {
            get
            {
                if (_sprite == null)
                {
                    _sprite = Generate();
                }
                return _sprite;
            }
            set => _sprite = value;
        }

        /// <summary>
        /// Sprite for Main HUD / storage slots. Hands and world use the default (folded for clothing).
        /// Equipment-doll worn slots pass <paramref name="preferWornShape"/>.
        /// </summary>
        [ServerOrClient]
        internal Sprite GetHudSprite(bool preferWornShape)
        {
            if (preferWornShape && _item.TryGetComponent(out ClothingItemPresentation clothingPresentation))
            {
                Sprite worn = clothingPresentation.GetWornHudSprite(_item);
                if (worn != null)
                {
                    return worn;
                }
            }

            return SlotSprite;
        }

        // Generate preview of the same object, but without stored items. The game uses 128 px; the icon baker asks for more.
        [ServerOrClient]
        internal Sprite Generate(bool useWornShapedForm = false, int size = 128)
        {
#if UNITY_SERVER
            // Icon generation renders a camera to produce a preview texture, which is unavailable and
            // unnecessary on a dedicated server (no shaders are included in the build for it to use).
            return null;
#else
            Item item = _item;

            // Same for headless / -nographics clients (multiplayer harness): NullGfxDevice cannot
            // run RuntimePreviewGenerator without URP GraphicsBuffer/Blitter exceptions.
            if (UnityEngine.Application.isBatchMode
                || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                return null;
            }

            Quaternion previousPreviewRotation = RuntimePreviewGenerator.PreviewRotation;
            RuntimePreviewGenerator.PreviewRotation = useWornShapedForm ? item.WorldRestRotation : item.IconRotation; // worn: the camera frames the folded form only

            // Find stored items
            AttachedContainer[] containers = item.GetComponentsInChildren<AttachedContainer>();
            // If stored items are found, temporarily set their parents to null,
            // so IconPreviewGenerator won't generate stored items
            Dictionary<Transform, Transform> storedItemsWithParents = new Dictionary<Transform, Transform>();
            Transform previewObject = null;
            Sprite icon = null;
            try
            {
                foreach (AttachedContainer attachedContainer in containers)
                {
                    IEnumerable<Item> storedItems = attachedContainer.Items;
                    foreach (Item storedItem in storedItems)
                    {
                        Transform itemTransform = storedItem.transform;
                        storedItemsWithParents.Add(itemTransform, itemTransform.parent);
                    }
                }
                foreach (Transform storedItem in storedItemsWithParents.Keys)
                {
                    storedItem.parent = null;
                }

                // Stay in a loaded scene until bake finishes. HideAndDontSave makes
                // scene.IsValid() false, so RuntimePreviewGenerator re-clones; ClothingItemPresentation.Awake
                // then ApplyWorldForm and a worn bake becomes the folded pile again.
                previewObject = UnityEngine.Object.Instantiate(item.transform, null, false);
                previewObject.GetComponent<Item>().PrepareIconClone(useWornShapedForm);

                try
                {
                    // Bright full-toon ObjectIcon — not live half-toon world mats.
                    Texture2D texture = IconPreviewGenerator.Generate(previewObject, size, size);
                    if (texture == null)
                    {
                        Log.Warning(item, "Can't generate icon for " + item.name + ".");
                        icon = null;
                    }
                    else
                    {
                        icon = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                            new Vector2(0.5f, 0.5f), 100);
                        icon.name = item.transform.name;
                    }
                }
                catch (NullReferenceException)
                {
                    Log.Warning(item, "Can't generate icon for " + item.name + ".");
                    icon = null;
                }
            }
            finally
            {
                RuntimePreviewGenerator.PreviewRotation = previousPreviewRotation;
                if (previewObject != null)
                {
                    previewObject.gameObject.Dispose(false);
                }
                foreach (KeyValuePair<Transform, Transform> storedItemWithParent in storedItemsWithParents)
                {
                    storedItemWithParent.Key.parent = storedItemWithParent.Value;
                }
            }

            return icon;
#endif
        }

        /// <summary>
        /// Sets up the item, a throwaway clone, to render as its icon; see <see cref="Item.PrepareIconClone"/>.
        /// </summary>
        [ServerOrClient]
        internal void PrepareClone(bool useWornShapedForm)
        {
            Item clone = _item;
            RemoveInteractionOutlines(clone.transform);
            ClothingItemPresentation presentation = clone.GetComponent<ClothingItemPresentation>();
            if (presentation != null)
            {
                presentation.PrepareIconPreview(useWornShapedForm);
            }

            if (!useWornShapedForm || presentation == null)
            {
                clone.SetVisibility(true);
                return;
            }

            // Not SetVisibility (it re-applies the folded form): worn children start disabled, a stored item's clone hidden.
            presentation.ApplyWornShapedForm();
            foreach (Renderer childRenderer in clone.GetComponentsInChildren<Renderer>(true))
            {
                if (!SS3D.Systems.Interactions.InteractionOutlineView.IsOutlineRenderer(childRenderer))
                {
                    childRenderer.enabled = true;
                    childRenderer.forceRenderingOff = false;
                }
            }
        }

        /// <summary>
        /// Removes any interaction outline shells (added by <see cref="SS3D.Systems.Interactions.InteractionOutlineView"/>)
        /// from a preview clone, so they can't leak into generated icons.
        /// Must DestroyImmediate: Coimbra Dispose → Destroy is end-of-frame, but the preview camera
        /// renders in this frame while hover shells are still enabled.
        /// </summary>
        private static void RemoveInteractionOutlines(Transform root)
        {
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                Transform child = root.GetChild(i);
                if (child.name == SS3D.Systems.Interactions.InteractionOutlineView.OutlineObjectName)
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                    continue;
                }

                RemoveInteractionOutlines(child);
            }
        }
    }
}
