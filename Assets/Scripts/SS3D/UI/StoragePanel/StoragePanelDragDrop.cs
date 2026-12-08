using System.Collections.Generic;
using SS3D.Core;
using SS3D.Systems.Combat;
using SS3D.Systems.Inputs;
using SS3D.Systems.Inventory.Containers;
using SS3D.Systems.Inventory.Items;
using SS3D.Systems.Screens;
using UnityEngine;
using UnityEngine.UIElements;

namespace SS3D.UI.StoragePanel
{
    // --- Drag and drop -------------------------------------------------------------------------
    // Screen-space slot-to-slot dragging is a new UITK pointer-capture implementation, not the
    // world-space InteractionTier.Combine grammar — see the architecture effort doc's "Scope
    // decisions" for why. UITK doesn't support CSS @keyframes, so drop-state highlighting is a
    // static class toggle rather than the mockup's pulsing border animation.
    /// <summary>
    /// Panel↔panel and panel↔HUD drag-and-drop for <see cref="StoragePanelHost"/>: owns the active drag state, the drag
    /// ghost, drop highlighting, the registered Main HUD drop targets and the drop resolution (panel slot, HUD slot or
    /// world). The host owns the open panels and the local inventory and delegates every drag call here.
    /// </summary>
    internal sealed class StoragePanelDragDrop
    {
        private readonly StoragePanelHost _host;
        private readonly List<HudDropTarget> _hudDropTargets = new();

        // Active drag state (panel slot and/or HUD-origin drag).
        private StoragePanelView _dragSourcePanel;
        private StorageSlot _dragSourceSlot;
        private Item _dragItem;
        private AttachedContainer _dragSourceContainer;
        private VisualElement _dragGhost;
        private Image _dragGhostIcon;
        private StorageSlot _highlightedSlot;
        private VisualElement _highlightedHudElement;

        public StoragePanelDragDrop(StoragePanelHost host)
        {
            _host = host;
        }

        /// <summary>True when the drag in progress started from a slot of <paramref name="panel"/>.</summary>
        public bool IsDragSource(StoragePanelView panel) => ReferenceEquals(_dragSourcePanel, panel);

        /// <summary>See <see cref="StoragePanelHost.SetHudDropTargets"/>.</summary>
        public void SetHudDropTargets(IEnumerable<HudDropTarget> targets)
        {
            _hudDropTargets.Clear();
            if (targets != null)
            {
                _hudDropTargets.AddRange(targets);
            }
        }

        public void ClearHudDropTargets()
        {
            _hudDropTargets.Clear();
        }

        public void HandleSlotDragStarted(StoragePanelView panel, StorageSlot slot, Vector2 position)
        {
            BeginDrag(slot.BoundItem, panel.Container, panel, slot, position);
        }

        /// <summary>Starts a drag that originated on a Main HUD slot (equipment / gear / hand).</summary>
        public void BeginHudDrag(Item item, AttachedContainer sourceContainer, Vector2 position)
        {
            BeginDrag(item, sourceContainer, null, null, position);
        }

        /// <summary>Pointer released during a HUD-originated drag.</summary>
        public void EndHudDrag(Vector2 releasePosition)
        {
            TryCompleteTransfer(releasePosition);
            CleanupDrag();
        }

        private void BeginDrag(
            Item item,
            AttachedContainer sourceContainer,
            StoragePanelView sourcePanel,
            StorageSlot sourceSlot,
            Vector2 position)
        {
            if (item == null || sourceContainer == null)
            {
                return;
            }

            // A drag whose release never arrived (released while the window was unfocused) would
            // otherwise leave its ghost drawn with nothing referencing it, across scenes too.
            CleanupDrag();

            _dragItem = item;
            _dragSourceContainer = sourceContainer;
            _dragSourcePanel = sourcePanel;
            _dragSourceSlot = sourceSlot;

            _dragGhost = new VisualElement();
            _dragGhost.AddToClassList("storage-drag-ghost");
            _dragGhost.pickingMode = PickingMode.Ignore;

            _dragGhostIcon = new Image { sprite = item.ItemSprite };
            _dragGhostIcon.style.width = new Length(100, LengthUnit.Percent);
            _dragGhostIcon.style.height = new Length(100, LengthUnit.Percent);
            _dragGhostIcon.pickingMode = PickingMode.Ignore;
            _dragGhost.Add(_dragGhostIcon);

            _host.Root.Add(_dragGhost);
            PositionGhost(position);
        }

        public void HandleSlotDragMoved(Vector2 position)
        {
            if (_dragGhost == null)
            {
                return;
            }

            PositionGhost(position);
            UpdateDropHighlight(position);
        }

        public void HandleSlotDragEnded(StoragePanelView sourcePanel, StorageSlot sourceSlot, Vector2 releasePosition)
        {
            TryCompleteTransfer(releasePosition);
            CleanupDrag();
        }

        private void TryCompleteTransfer(Vector2 releasePosition)
        {
            ClearDropHighlight();

            HumanInventory localInventory = _host.LocalInventory;
            if (_dragItem == null || localInventory == null)
            {
                return;
            }

            (StoragePanelView targetPanel, StorageSlot targetSlot) = HitTestPanels(releasePosition);
            if (targetPanel != null && targetSlot != null)
            {
                // Panel slot under the pointer owns the drop — including the source slot (cancel) and
                // invalid targets. Never fall through to HUD or world.
                if (targetSlot != _dragSourceSlot
                    && targetPanel.Container.CanContainItemAtPosition(_dragItem, targetSlot.Position))
                {
                    localInventory.ClientTransferItem(_dragItem, targetSlot.Position, targetPanel.Container);
                }

                return;
            }

            HudDropTarget hudTarget = HitTestHud(releasePosition);
            if (hudTarget?.Element != null)
            {
                if (hudTarget.Container != null
                    && hudTarget.Container != _dragSourceContainer
                    && TryResolveHudDrop(_dragItem, hudTarget, out AttachedContainer dropContainer, out Vector2Int dropPosition))
                {
                    localInventory.ClientTransferItem(_dragItem, dropPosition, dropContainer);
                }

                return;
            }

            // Over a storage panel but not a slot (header/body) — cancel. Do not use
            // InputInterface.IsPointerOverInterface(): leftover uGUI canvases often keep it true
            // and would block every world drop.
            if (IsOverOpenPanel(releasePosition))
            {
                return;
            }

            TryPlaceDraggedItemInWorld();
        }

        /// <summary>
        /// Camera-raycasts the current pointer into the world and requests a DropInteraction-equivalent
        /// placement via <see cref="HumanInventory.ClientPlaceItemInWorld"/>.
        /// </summary>
        private void TryPlaceDraggedItemInWorld()
        {
            HumanInventory localInventory = _host.LocalInventory;
            if (_dragItem == null || localInventory == null)
            {
                return;
            }

            Camera camera = ResolveGameplayCamera();
            if (camera == null)
            {
                return;
            }

            Ray ray = camera.ScreenPointToRay(InputInterface.GetPointerScreenPosition());
            // Match gameplay interaction rays: hit whatever the camera sees (tiles are often not on Default).
            if (!Physics.Raycast(ray, out RaycastHit hit, 100f, StationBounds.WithoutCeiling(Physics.DefaultRaycastLayers), QueryTriggerInteraction.Ignore))
            {
                return;
            }

            localInventory.ClientPlaceItemInWorld(_dragItem, hit.point, hit.normal);
        }

        private static Camera ResolveGameplayCamera()
        {
            if (SubSystems.TryGet(out CameraSubSystem cameras)
                && cameras.PlayerCamera != null
                && cameras.PlayerCamera.TryGetComponent(out Camera playerCamera))
            {
                return playerCamera;
            }

            return Camera.main;
        }

        private bool IsOverOpenPanel(Vector2 panelPosition)
        {
            foreach (StoragePanelView panel in _host.OpenPanelViews)
            {
                if (panel != null && panel.worldBound.Contains(panelPosition))
                {
                    return true;
                }
            }

            return false;
        }

        private void PositionGhost(Vector2 position)
        {
            _dragGhost.style.left = position.x - 26f;
            _dragGhost.style.top = position.y - 26f;
        }

        private void UpdateDropHighlight(Vector2 position)
        {
            ClearDropHighlight();

            if (_dragItem == null)
            {
                return;
            }

            (StoragePanelView targetPanel, StorageSlot targetSlot) = HitTestPanels(position);
            if (targetSlot != null && targetPanel != null && targetSlot != _dragSourceSlot)
            {
                bool valid = targetPanel.Container.CanContainItemAtPosition(_dragItem, targetSlot.Position);
                targetSlot.SetDropState(valid ? SlotDropState.Valid : SlotDropState.Invalid);
                _highlightedSlot = targetSlot;
                return;
            }

            HudDropTarget hudTarget = HitTestHud(position);
            if (hudTarget?.Element == null)
            {
                return;
            }

            // Same-container drag (reordering within one HUD well) — skip. Null container (missing
            // body slot during bind) is not "same as source"; it still needs a reject highlight.
            if (hudTarget.Container != null && hudTarget.Container == _dragSourceContainer)
            {
                return;
            }

            // Prefer the registered cell; for multi-slot wells (pockets) scan for a free/merge cell.
            bool hudValid = TryResolveHudDrop(_dragItem, hudTarget, out _, out _);
            hudTarget.Element.EnableInClassList("inventory-slot--valid-drop", hudValid);
            hudTarget.Element.EnableInClassList("inventory-slot--invalid-drop", !hudValid);
            _highlightedHudElement = hudTarget.Element;
        }

        private bool TryResolveHudDrop(
            Item item,
            HudDropTarget target,
            out AttachedContainer dropContainer,
            out Vector2Int position)
        {
            dropContainer = null;
            position = default;
            if (target?.Container == null || item == null)
            {
                return false;
            }

            dropContainer = target.Container;
            HumanInventory localInventory = _host.LocalInventory;
            Hands hands = localInventory != null ? localInventory.Hands : null;
            if (hands != null
                && target.Container.Type == ContainerType.Hand
                && TwoHandedWeaponRules.TryResolveHandContainerForItem(hands, item, target.Container, out AttachedContainer routed)
                && routed != null)
            {
                dropContainer = routed;
            }

            if (dropContainer.CanContainItemAtPosition(item, target.Position))
            {
                position = target.Position;
                return true;
            }

            return dropContainer.TryFindPositionFor(item, out position);
        }

        private void ClearDropHighlight()
        {
            _highlightedSlot?.SetDropState(SlotDropState.None);
            _highlightedSlot = null;

            if (_highlightedHudElement != null)
            {
                _highlightedHudElement.EnableInClassList("inventory-slot--valid-drop", false);
                _highlightedHudElement.EnableInClassList("inventory-slot--invalid-drop", false);
                _highlightedHudElement = null;
            }
        }

        private (StoragePanelView panel, StorageSlot slot) HitTestPanels(Vector2 position)
        {
            foreach (StoragePanelView panel in _host.OpenPanelViews)
            {
                StorageSlot slot = panel.HitTestSlot(position);
                if (slot != null)
                {
                    return (panel, slot);
                }
            }

            return (null, null);
        }

        private HudDropTarget HitTestHud(Vector2 position)
        {
            foreach (HudDropTarget target in _hudDropTargets)
            {
                if (target?.Element != null && target.Element.worldBound.Contains(position))
                {
                    return target;
                }
            }

            return null;
        }

        /// <summary>
        /// Tabbing out mid-drag means the mouse release happens outside the game and never reaches
        /// UI Toolkit, so drop the drag and the capture its source slot still holds.
        /// </summary>
        public void HandleApplicationFocus(bool hasFocus)
        {
            if (hasFocus || _dragGhost == null)
            {
                return;
            }

            ReleaseMouseCapture(_host.Root?.panel);
            foreach (HudDropTarget target in _hudDropTargets)
            {
                ReleaseMouseCapture(target.Element?.panel);
            }

            CleanupDrag();
        }

        private static void ReleaseMouseCapture(IPanel panel)
        {
            panel?.GetCapturingElement(PointerId.mousePointerId)?.ReleasePointer(PointerId.mousePointerId);
        }

        public void CleanupDrag()
        {
            ClearDropHighlight();
            _dragGhost?.RemoveFromHierarchy();
            _dragGhost = null;
            _dragGhostIcon = null;
            _dragSourcePanel = null;
            _dragSourceSlot = null;
            _dragItem = null;
            _dragSourceContainer = null;
        }
    }
}
