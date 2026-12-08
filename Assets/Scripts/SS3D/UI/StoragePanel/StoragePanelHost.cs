using SS3D.Systems.Settings;
using System;
using System.Collections.Generic;
using SS3D.Core;
using SS3D.Core.Behaviours;
using SS3D.Data.Generated;
using SS3D.Systems.Inputs;
using SS3D.Systems.Interactions;
using SS3D.Systems.Inventory.Containers;
using SS3D.Systems.Inventory.Items;
using SS3D.Systems.Tile.MapEditor;
using SS3D.UI.MachineInterface;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace SS3D.UI.StoragePanel
{
    /// <summary>
    /// On-demand storage panel host (design doc: Documents/design/inventory-storage.md §6). Unlike
    /// MachineInterfaceHost (deliberately single-panel), this host manages any number of
    /// simultaneously open panels — backpack, a world locker, and a nested lockbox opened from that
    /// locker can all be visible side by side, per the imported "Looting Scene" mockup.
    /// <para>
    /// Self-bootstraps the same way MainHudSubSystem/ScreenEffectsSubSystem do rather than living on a
    /// scene/prefab GameObject — hand-editing scene/prefab YAML outside the Unity Editor isn't safe.
    /// </para>
    /// <para>
    /// Binds to the local player's ContainerViewer (replacing the old condemned ContainerView) so a
    /// panel opens/closes automatically whenever the server-authoritative open/close RPCs fire —
    /// whether that request came from this host (gear strip / world container click) or any other
    /// source.
    /// </para>
    /// <para>
    /// Observes <see cref="MachineInterfaceSubSystem"/> open/close like Main HUD and hides the panel
    /// layer while a machine UI is up (does not close panels — they return when MI closes).
    /// </para>
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class StoragePanelHost : SubSystem
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (SubSystems.TryGet(out StoragePanelHost _))
            {
                return;
            }

            GameObject host = new(nameof(StoragePanelHost));
            DontDestroyOnLoad(host);
            host.AddComponent<UIDocument>();
            host.AddComponent<StoragePanelHost>();
        }

        [SerializeField] private UIDocument _document;
        [SerializeField] private StyleSheet _storagePanelStyle;
        [SerializeField] private StyleSheet _inventorySlotStyle;

        private readonly Dictionary<AttachedContainer, StoragePanelView> _openPanels = new();
        private readonly Dictionary<AttachedContainer, Vector2> _pendingAnchors = new();
        private readonly Dictionary<AttachedContainer, string> _pendingBreadcrumbs = new();

        private VisualElement _root;
        private HumanInventory _localInventory;
        private int _cascadeIndex;

        // Panel and HUD drag-and-drop; created first thing in OnAwake.
        private StoragePanelDragDrop _drag;

        private MachineInterfaceSubSystem _machineUi;
        private bool _machineUiOpen;

        protected override void OnAwake()
        {
            base.OnAwake();
            _drag = new StoragePanelDragDrop(this);

            if (_document == null)
            {
                _document = GetComponent<UIDocument>();
            }

            if (!TryEnsureAssets())
            {
                enabled = false;
                return;
            }

            BuildRoot();
            InputInterface.RegisterDocument(_document);
            SceneManager.sceneUnloaded += HandleSceneUnloaded;
        }

        protected override void OnStart()
        {
            base.OnStart();
            EnsureMachineUiSubscription();
            EnsureMenuSubscription();
            EnsureMapEditorSubscription();
        }

        private void Update()
        {
            // MI and the map editor may bootstrap after this host — keep trying until subscribed (same as MainHudSubSystem).
            EnsureMachineUiSubscription();
            EnsureMenuSubscription();
            EnsureMapEditorSubscription();

            // Stack merges and spends change only an item's synced count, not container contents (no event).
            foreach (StoragePanelView panel in _openPanels.Values)
            {
                panel.RefreshStackCounts();
                panel.RefreshPending(_localInventory != null ? _localInventory.Pending : null);
            }
        }

        protected override void OnDestroyed()
        {
            SceneManager.sceneUnloaded -= HandleSceneUnloaded;
            UnsubscribeMachineUi();
            UnsubscribeMenu();
            UnsubscribeMapEditor();
            InputInterface.UnregisterDocument(_document);
            base.OnDestroyed();
        }

        private bool TryEnsureAssets()
        {
            StoragePanelAssetCatalog catalog =
                Resources.Load<StoragePanelAssetCatalog>(StoragePanelAssetPaths.ResourcesCatalogName);
            if (catalog == null)
            {
#if UNITY_EDITOR
                EnsureEditorAssets();
                if (_storagePanelStyle != null)
                {
                    ApplyDocumentPanelSettings(null);
                    return true;
                }
#endif
                Debug.LogError(
                    $"StoragePanelHost could not load Resources/{StoragePanelAssetPaths.ResourcesCatalogName}. "
                    + "Run SS3D → Data → Rebuild All UI Catalogs and commit the asset.",
                    this);
                return false;
            }

            if (!catalog.HasRequiredAssets(out string missingField))
            {
                Debug.LogError(
                    $"StoragePanelAssetCatalog is missing required assets ({missingField}). "
                    + "Run SS3D → Data → Rebuild All UI Catalogs.",
                    this);
                return false;
            }

            _storagePanelStyle = catalog.StoragePanelStyle;
            _inventorySlotStyle = catalog.InventorySlotStyle;
            ApplyDocumentPanelSettings(catalog.PanelSettings);
            return true;
        }

        private void ApplyDocumentPanelSettings(PanelSettings panelSettings)
        {
            if (_document == null)
            {
                return;
            }

            if (_document.panelSettings == null && panelSettings != null)
            {
                _document.panelSettings = panelSettings;
            }
            if (SubSystems.TryGet(out PlayerSettingsSubSystem playerSettings)) playerSettings.RegisterUiPanel(_document.panelSettings);

            // Above the persistent Main HUD (-10) so panels read as on top of it, same relative
            // ordering rule as the radial/armed overlays.
            _document.sortingOrder = 0;
        }

        private void BuildRoot()
        {
            _root = _document.rootVisualElement;
            _root.styleSheets.Add(_storagePanelStyle);
            _root.styleSheets.Add(_inventorySlotStyle);
            _root.style.position = UnityEngine.UIElements.Position.Absolute;
            _root.style.left = 0;
            _root.style.top = 0;
            _root.style.right = 0;
            _root.style.bottom = 0;
            _root.pickingMode = PickingMode.Ignore;
            ApplyMachineUiVisibility();
        }

        private InputSubSystem _menuInput;
        private bool _menuOpen;

        /// <summary>
        /// The in-round (Escape) menu hides this like a machine panel does. Its signal is the Menu input context
        /// being pushed, so typing in the menu's chat (TextEntry on top) keeps it hidden.
        /// </summary>
        private void EnsureMenuSubscription()
        {
            if (_menuInput != null || !SubSystems.TryGet(out InputSubSystem input))
            {
                return;
            }

            _menuInput = input;
            _menuInput.ContextsChanged += HandleInputContextsChanged;
            HandleInputContextsChanged();
        }

        private void UnsubscribeMenu()
        {
            if (_menuInput == null)
            {
                return;
            }

            _menuInput.ContextsChanged -= HandleInputContextsChanged;
            _menuInput = null;
        }

        private void HandleInputContextsChanged()
        {
            bool open = _menuInput != null && _menuInput.IsContextPushed(InputContext.Menu);
            if (open == _menuOpen)
            {
                return;
            }

            _menuOpen = open;
            ApplyMachineUiVisibility();
        }

        private MapEditorSubSystem _mapEditor;
        private bool _mapEditorOpen;

        /// <summary>
        /// The map editor hides storage panels like the Main HUD does (tech-debt P2.7; P7.2 replaces both copies with one
        /// visibility arbiter).
        /// </summary>
        private void EnsureMapEditorSubscription()
        {
            if (_mapEditor != null || !SubSystems.TryGet(out MapEditorSubSystem mapEditor))
            {
                return;
            }

            _mapEditor = mapEditor;
            _mapEditor.EditorOpened += HandleMapEditorOpened;
            _mapEditor.EditorClosed += HandleMapEditorClosed;
            _mapEditorOpen = _mapEditor.IsActive;
            ApplyMachineUiVisibility();
        }

        private void UnsubscribeMapEditor()
        {
            if (_mapEditor == null)
            {
                return;
            }

            _mapEditor.EditorOpened -= HandleMapEditorOpened;
            _mapEditor.EditorClosed -= HandleMapEditorClosed;
            _mapEditor = null;
        }

        private void HandleMapEditorOpened()
        {
            _mapEditorOpen = true;
            _drag.CleanupDrag();
            ApplyMachineUiVisibility();
        }

        private void HandleMapEditorClosed()
        {
            _mapEditorOpen = false;
            ApplyMachineUiVisibility();
        }

        private void EnsureMachineUiSubscription()
        {
            // The host outlives the session; each session brings a new machine UI, so follow it once the old one is destroyed.
            if (_machineUi != null)
            {
                return;
            }

            _machineUiOpen = false;
            if (!SubSystems.TryGet(out MachineInterfaceSubSystem machineUi))
            {
                return;
            }

            _machineUi = machineUi;
            _machineUi.InterfaceOpened += HandleMachineUiOpened;
            _machineUi.InterfaceClosed += HandleMachineUiClosed;
            _machineUiOpen = _machineUi.IsOpen;
            ApplyMachineUiVisibility();
        }

        private void UnsubscribeMachineUi()
        {
            if (_machineUi == null)
            {
                return;
            }

            _machineUi.InterfaceOpened -= HandleMachineUiOpened;
            _machineUi.InterfaceClosed -= HandleMachineUiClosed;
            _machineUi = null;
        }

        private void HandleMachineUiOpened()
        {
            _machineUiOpen = true;
            _drag.CleanupDrag();
            ApplyMachineUiVisibility();
        }

        private void HandleMachineUiClosed()
        {
            _machineUiOpen = false;
            ApplyMachineUiVisibility();
        }

        /// <summary>
        /// Hide open storage panels while machine UI, the Escape menu or the map editor is up (same suppress as Main HUD).
        /// Panels stay bound and return when it closes — do not tear them down here.
        /// </summary>
        private void ApplyMachineUiVisibility()
        {
            if (_root == null)
            {
                return;
            }

            _root.style.display = _machineUiOpen || _menuOpen || _mapEditorOpen ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private ContainerViewer _boundViewer;
        private ContainerViewer.ContainerEventHandler _boundOpenedHandler;

        /// <summary>
        /// Called by MainHudSubSystem once it resolves the local player's ContainerViewer (same
        /// binding moment as HumanInventory/Hands) — Systems-layer code must not depend on a UI
        /// assembly, so this host can't discover its own local player the way MainHudSubSystem does;
        /// it piggybacks on that already-correct lifecycle instead of duplicating it.
        /// </summary>
        public void BindContainerViewer(ContainerViewer viewer)
        {
            EnsureMachineUiSubscription();
            EnsureMenuSubscription();

            if (_boundViewer == viewer)
            {
                return;
            }

            UnbindContainerViewer();

            _boundViewer = viewer;
            _localInventory = viewer.inventory;
            _boundOpenedHandler = container => HandleContainerOpened(viewer, container);
            viewer.OnContainerOpened += _boundOpenedHandler;
            viewer.OnContainerClosed += HandleContainerClosed;
        }

        /// <summary>Called by MainHudSubSystem when the local player unbinds (respawn, disconnect).</summary>
        public void UnbindContainerViewer()
        {
            if (_boundViewer != null)
            {
                _boundViewer.OnContainerOpened -= _boundOpenedHandler;
                _boundViewer.OnContainerClosed -= HandleContainerClosed;
            }

            _boundViewer = null;
            _boundOpenedHandler = null;
            _localInventory = null;
            ClearHudDropTargets();

            foreach (AttachedContainer container in new List<AttachedContainer>(_openPanels.Keys))
            {
                ClosePanel(container);
            }
        }

        /// <summary>
        /// This host lives across scenes, and leaving to the main menu doesn't always reach
        /// <see cref="UnbindContainerViewer"/> (the local body's ownership is already gone when it
        /// despawns). Once Game unloads every container is gone, so drop whatever panels and drag
        /// state are left rather than leave them drawn over the launcher.
        /// </summary>
        private void HandleSceneUnloaded(Scene scene)
        {
            if (scene.name != Scenes.Game)
            {
                return;
            }

            _drag.CleanupDrag();
            UnbindContainerViewer();
            _pendingAnchors.Clear();
            _pendingBreadcrumbs.Clear();

            // Panels whose container was destroyed before the close could run.
            foreach (StoragePanelView view in new List<StoragePanelView>(_openPanels.Values))
            {
                view.RemoveFromHierarchy();
            }

            _openPanels.Clear();
            _cascadeIndex = 0;
        }

        /// <summary>
        /// Registers Main HUD slots (equipment / gear / hands) as peers for panel↔HUD drag-drop.
        /// Cleared on unbind; MainHudSubSystem re-registers after each equipment refresh.
        /// </summary>
        public void SetHudDropTargets(IEnumerable<HudDropTarget> targets)
        {
            _drag.SetHudDropTargets(targets);
        }

        public void ClearHudDropTargets()
        {
            _drag.ClearHudDropTargets();
        }

        /// <summary>
        /// Requests opening a container's panel anchored near a screen position (gear-strip icon,
        /// world-container click). The actual open still round-trips through ContainerViewer/the
        /// server, same as every other container-open path — this only supplies a positioning hint
        /// consumed once the OnContainerOpened callback fires.
        /// </summary>
        public void RequestOpenNear(ContainerViewer viewer, AttachedContainer container, Vector2 screenAnchor)
        {
            if (_openPanels.ContainsKey(container))
            {
                return;
            }

            _pendingAnchors[container] = screenAnchor;
            viewer.CmdShowContainerUI(container);
        }

        /// <summary>Glyph for the corner open button on container items; Main HUD hands over its catalog sprite.</summary>
        public Sprite OpenStorageIcon { get; set; }

        /// <summary>A panel opened or closed: open buttons (HUD and panels) re-read <see cref="IsOpen"/>.</summary>
        public event Action PanelsChanged;

        public bool IsOpen(AttachedContainer container) => container != null && _openPanels.ContainsKey(container);

        /// <summary>The host root the drag ghost is drawn on (<see cref="StoragePanelDragDrop"/>).</summary>
        internal VisualElement Root => _root;

        /// <summary>The bound local player's inventory, or null while unbound (<see cref="StoragePanelDragDrop"/>).</summary>
        internal HumanInventory LocalInventory => _localInventory;

        /// <summary>Open panels, hit-tested by <see cref="StoragePanelDragDrop"/>.</summary>
        internal Dictionary<AttachedContainer, StoragePanelView>.ValueCollection OpenPanelViews => _openPanels.Values;

        /// <summary>The open button: closes the container's panel if it is open, else opens it near the anchor.</summary>
        public void ToggleNear(ContainerViewer viewer, AttachedContainer container, Vector2 screenAnchor)
        {
            if (IsOpen(container))
            {
                RequestClose(viewer, container);
                return;
            }

            RequestOpenNear(viewer, container, screenAnchor);
        }

        /// <summary>Player-initiated close (× button) — tears the panel down locally and notifies the server.</summary>
        public void RequestClose(ContainerViewer viewer, AttachedContainer container)
        {
            ClosePanel(container);
            viewer.CmdContainerClose(container);
        }

        private void HandleContainerOpened(ContainerViewer viewer, AttachedContainer container)
        {
            if (_openPanels.ContainsKey(container))
            {
                return;
            }

            Vector2 anchor = _pendingAnchors.TryGetValue(container, out Vector2 pending)
                ? pending
                : NextCascadePosition();
            _pendingAnchors.Remove(container);

            _pendingBreadcrumbs.TryGetValue(container, out string breadcrumb);
            _pendingBreadcrumbs.Remove(container);

            StoragePanelView view = new(breadcrumb, OpenStorageIcon);
            view.CloseRequested += () => RequestClose(viewer, container);
            view.SlotDragStarted += _drag.HandleSlotDragStarted;
            view.SlotDragMoved += _drag.HandleSlotDragMoved;
            view.SlotDragEnded += _drag.HandleSlotDragEnded;
            view.SlotClicked += HandleSlotClicked;
            view.SlotOpenRequested += HandleSlotNestedOpenRequested;
            view.SlotContextRequested += HandleSlotContextRequested;
            view.Bind(container);

            _root.Add(view);
            PositionPanel(view, anchor);
            _openPanels[container] = view;
            container.OpenPanel = view;
            NotifyPanelsChanged();
        }

        private void NotifyPanelsChanged()
        {
            foreach (StoragePanelView panel in _openPanels.Values)
            {
                panel.RefreshOpenButtons(IsOpen);
            }

            PanelsChanged?.Invoke();
        }

        private void HandleContainerClosed(AttachedContainer container)
        {
            ClosePanel(container);
        }

        private void ClosePanel(AttachedContainer container)
        {
            if (!_openPanels.TryGetValue(container, out StoragePanelView view))
            {
                return;
            }

            // Closing the panel a drag started from takes the source slot and its pointer capture with it, so the
            // release never arrives and the ghost would stay on screen until the next drag or focus loss.
            if (_drag.IsDragSource(view))
            {
                _drag.CleanupDrag();
            }

            ((IContainerPanel)view).Close();
            _openPanels.Remove(container);

            if (ReferenceEquals(container.OpenPanel, view))
            {
                container.OpenPanel = null;
            }

            NotifyPanelsChanged();
        }

        private void PositionPanel(StoragePanelView view, Vector2 anchor)
        {
            // Tentative placement; GeometryChanged repositions once the panel has a real size so
            // bottom-of-screen gear anchors (belt etc.) open above the strip instead of off-screen.
            view.style.left = anchor.x;
            view.style.top = anchor.y;

            EventCallback<GeometryChangedEvent> onGeometry = null;
            onGeometry = _ =>
            {
                float width = view.resolvedStyle.width;
                float height = view.resolvedStyle.height;
                if (width <= 0f || height <= 0f || float.IsNaN(width) || float.IsNaN(height))
                {
                    return;
                }

                view.UnregisterCallback(onGeometry);
                Vector2 positioned = ChoosePanelPosition(anchor, width, height);
                view.style.left = positioned.x;
                view.style.top = positioned.y;
            };
            view.RegisterCallback(onGeometry);
        }

        /// <summary>
        /// Prefer opening above the anchor (Main HUD gear strip sits on the bottom edge), then clamp
        /// into the host root so the panel never hangs off-screen.
        /// </summary>
        private Vector2 ChoosePanelPosition(Vector2 anchor, float width, float height)
        {
            const float margin = 8f;

            float parentWidth = _root.resolvedStyle.width;
            float parentHeight = _root.resolvedStyle.height;
            if (parentWidth <= 0f || parentHeight <= 0f)
            {
                return anchor;
            }

            float top = anchor.y - height - margin;
            if (top < 0f)
            {
                top = anchor.y + margin;
            }

            float left = Mathf.Clamp(anchor.x, 0f, Mathf.Max(0f, parentWidth - width));
            top = Mathf.Clamp(top, 0f, Mathf.Max(0f, parentHeight - height));
            return new Vector2(left, top);
        }

        private Vector2 NextCascadePosition()
        {
            Vector2 basePosition = new(160f, 120f);
            Vector2 offset = new(_cascadeIndex * 40f, _cascadeIndex * 30f);
            _cascadeIndex = (_cascadeIndex + 1) % 6;
            return basePosition + offset;
        }

        // --- Nested containers -------------------------------------------------------------------

        /// <summary>
        /// Opens a nested container (e.g. a lockbox found inside an already-open locker) with an
        /// origin breadcrumb, per Documents/design/inventory-storage.md §7 (one level deep, sequential
        /// opening — this doesn't recurse further, matching the design doc's explicit limit).
        /// </summary>
        public void OpenNested(ContainerViewer viewer, AttachedContainer nestedContainer, AttachedContainer originContainer, Vector2Int originSlot, Vector2 screenAnchor)
        {
            _pendingBreadcrumbs[nestedContainer] = $"from {originContainer.ContainerName} — Slot {originSlot}";
            RequestOpenNear(viewer, nestedContainer, screenAnchor);
        }

        /// <summary>Starts a drag that originated on a Main HUD slot (equipment / gear / hand).</summary>
        public void BeginHudDrag(Item item, AttachedContainer sourceContainer, Vector2 position)
        {
            _drag.BeginHudDrag(item, sourceContainer, position);
        }

        /// <summary>Pointer moved during a HUD-originated drag.</summary>
        public void MoveHudDrag(Vector2 position)
        {
            _drag.HandleSlotDragMoved(position);
        }

        /// <summary>Pointer released during a HUD-originated drag.</summary>
        public void EndHudDrag(Vector2 releasePosition)
        {
            _drag.EndHudDrag(releasePosition);
        }

        /// <summary>
        /// A click on a panel slot does what a click on a HUD slot does: with the active hand empty it takes the item,
        /// with something held it stores that item in an empty slot it fits, or inside a container item in the slot,
        /// else nothing (<see cref="HumanInventory.ClientInteractWithContainerSlot"/>). Container items open from their
        /// corner button instead of the design's double-click (inventory-storage.md §6, §7), so a click acts at once.
        /// </summary>
        private void HandleSlotClicked(StoragePanelView panel, StorageSlot slot)
        {
            if (_localInventory == null || panel.Container == null)
            {
                return;
            }

            Hand selectedHand = _localInventory.Hands != null ? _localInventory.Hands.SelectedHand : null;
            Item held = _localInventory.HeldAfterPending(selectedHand);
            if (ItemStorage.TryFindStoreTarget(_localInventory, held, slot.BoundItem, out AttachedContainer storage, out Vector2Int position))
            {
                _localInventory.ClientTransferItem(held, position, storage);
                return;
            }

            _localInventory.ClientInteractWithContainerSlot(panel.Container, slot.Position);
        }

        /// <summary>Right press on a stored item: the radial menu of its interactions, as in the world.</summary>
        private void HandleSlotContextRequested(StoragePanelView panel, StorageSlot slot)
        {
            if (_localInventory != null && _localInventory.TryGetComponent(out InteractionController controller))
            {
                controller.ShowInventoryItemInteractions(slot.BoundItem);
            }
        }

        /// <summary>The slot's open button: toggles the container item's panel, opened beside the slot.</summary>
        private void HandleSlotNestedOpenRequested(StoragePanelView panel, StorageSlot slot)
        {
            if (_boundViewer == null || panel.Container == null || !ItemStorage.TryGetStorageOn(slot.BoundItem, out AttachedContainer nested))
            {
                return;
            }

            if (IsOpen(nested))
            {
                RequestClose(_boundViewer, nested);
                return;
            }

            Vector2 anchor = new(slot.worldBound.xMax + 16f, slot.worldBound.y);
            OpenNested(_boundViewer, nested, panel.Container, slot.Position, anchor);
        }

        /// <summary>See <see cref="StoragePanelDragDrop.HandleApplicationFocus"/>.</summary>
        private void OnApplicationFocus(bool hasFocus)
        {
            _drag.HandleApplicationFocus(hasFocus);
        }

#if UNITY_EDITOR
        /// <summary>
        /// Editor-only fallback when the Resources catalog is missing (pre-rebuild iteration).
        /// Player builds never hit this path.
        /// </summary>
        private void EnsureEditorAssets()
        {
            if (_storagePanelStyle == null)
            {
                _storagePanelStyle = UnityEditor.AssetDatabase.LoadAssetAtPath<StyleSheet>(
                    StoragePanelAssetPaths.StoragePanelStyle);
            }

            if (_inventorySlotStyle == null)
            {
                _inventorySlotStyle = UnityEditor.AssetDatabase.LoadAssetAtPath<StyleSheet>(
                    StoragePanelAssetPaths.InventorySlotStyle);
            }

            if (_document != null && _document.panelSettings == null)
            {
                _document.panelSettings = UnityEditor.AssetDatabase.LoadAssetAtPath<PanelSettings>(
                    StoragePanelAssetPaths.PanelSettings);
            }
        }
#endif
    }
}
