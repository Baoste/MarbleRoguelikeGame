using MarblesECS;
using MarblesECS.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;

public sealed partial class DevicePlacementUI
{
    public bool IsMovingPlacedDevice { get; private set; }
    public bool CanEdit => !MarblesECS.PhysX.MarbleGameController.GameplayInputBlocked &&
        isActiveAndEnabled && Controller != null && Controller.IsReady &&
        BoardRoot != null && !Controller.ProductionToolCapturesInput && (CanMovePlaced || Controller.CanInstallDevices);
    private bool CanMovePlaced => !Controller.Paused && Controller.ProductionCommandsAvailable &&
        Controller.HasProductionFeature(ProductionFeature.DevicePlacement) && Controller.Session.Phase == RoundPhase.Build;
    internal CanvasGroup BackpackDropArea { get; set; }
    private GameObject hiddenPlacedObject;
    private Vector2 boardPressPosition, placementPointer;
    private float PlacementGridSize => SnapToGrid ? Controller.GridSize : 0;
    private float previewAngle;
    private int selectionRound;
    private bool installByClick;
    private int lastInstallClick = -1;
    internal bool BlocksDeviceActivation => IsDraggingDevice || lastInstallClick == Time.frameCount;

    internal bool BeginInstallSelection(uint id, Vector2 pointer, bool click)
    {
        if (!CanEdit || (IsDraggingDevice && !installByClick) || !Controller.CanSelectInstallation(id)) return false;
        var definition = Controller.InstallableDefinition(id);
        if (definition == null) return false;
        CancelPlacement();
        BeginDrag(new OwnedDeviceSnapshot
        {
            DefinitionId = id, Name = definition.Name, RotationLocked = definition.RotationLocked,
            Durability = definition.Durability, RemainingDurability = definition.Durability
        });
        SelectedDefinitionId = id;
        installByClick = click;
        UpdateInventoryDrag(pointer);
        return true;
    }

    private void BeginDrag(OwnedDeviceSnapshot device)
    {
        ClearPlacedDeviceHover();
        SyncPlacedObjects();
        try { preview = DeviceView.CreatePreview(device, BoardRoot); }
        catch (System.Exception error) { Debug.LogException(error, this); }
        SelectedInstanceId = device.InstanceId;
        selectionRound = Controller.Snapshot.RoundId;
        previewAngle = device.Angle;
        IsMovingPlacedDevice = device.Placed;
        HideSelectedView();
        LastFeedback = string.Empty;
    }

    public bool TryGetSelectedDevice(out OwnedDeviceSnapshot device)
    {
        device = default;
        return CanEdit && SelectedInstanceId != 0 && selectionRound == Controller.Snapshot.RoundId &&
            TryGetDevice(SelectedInstanceId, out device) && device.Placed == IsMovingPlacedDevice;
    }

    private void ValidateSelection()
    {
        if (SelectedInstanceId != 0 && !TryGetSelectedDevice(out _)) CancelPlacement();
        if (SelectedDefinitionId != 0 && (!Controller.CanInstallDevices || selectionRound != Controller.Snapshot.RoundId))
            CancelPlacement();
    }

    private void HideSelectedView()
    {
        if (!IsMovingPlacedDevice || SelectedInstanceId == 0) return;
        hiddenPlacedObject = GetPlacedDeviceRoot(SelectedInstanceId);
        if (!hiddenPlacedObject) return;
        // Keep the committed placement and hide its view while dragging.
        hiddenPlacedObject.SetActive(false);
    }

    private void RestoreSelectedView()
    {
        if (hiddenPlacedObject) hiddenPlacedObject.SetActive(true);
        hiddenPlacedObject = null;
    }

    public void RotateSelected(float degrees)
    {
        if (!MarbleRules.IsFinite(degrees)) return;
        if (SelectedDefinitionId != 0)
        {
            var definition = Controller.InstallableDefinition(SelectedDefinitionId);
            if (definition == null || definition.RotationLocked) return;
        }
        else if (!TryGetSelectedDevice(out var device) || device.RotationLocked) return;
        previewAngle = (previewAngle + degrees) % 360;
    }

    public void UpdatePlacementPointer(Vector2 pointer)
    {
        ValidateSelection();
        if (!IsDraggingDevice) return;
        placementPointer = pointer;
        if (!ViewCamera) ViewCamera = Camera.main;
        var drop = FindDropTarget(pointer, null, out var receiver);
        if (drop == DropTarget.Sale || drop == DropTarget.Backpack)
        {
            if (drop == DropTarget.Sale && TryGetSelectedDevice(out var device))
                LastFeedback = $"松开出售{DeviceDisplayText.SaleTarget(device)}，获得 {device.SellPrice} 血肉残料。";
            else
                LastFeedback = IsMovingPlacedDevice ? "松开收回背包" : "松开放回背包";
            if (previewObject) previewObject.SetActive(false);
            return;
        }

        LastFeedback = drop == DropTarget.Offer && TryGetSelectedDevice(out var offered)
            ? $"松开投入「{receiver.Name}」，会消耗{(offered.PairId != 0 ? "整对装置" : "这件装置")}。"
            : string.Empty;
        if (!TryProjectOntoPlacementPlane(pointer, out var worldPoint))
        {
            if (previewObject) previewObject.SetActive(false);
            return;
        }
        var point = BoardRoot.InverseTransformPoint(worldPoint);
        if (!TrySetPreviewPose(ref point, out var position))
        {
            if (previewObject) previewObject.SetActive(false);
            return;
        }
        bool canPlace = drop == DropTarget.Board && IsInsidePlacementPlane(worldPoint) && IsInsidePlacementPlane(position) &&
            (SelectedDefinitionId != 0
                ? Controller.CanInstallDevice(SelectedDefinitionId, point.x, point.z, previewAngle)
                : Controller.CanPlaceDevice(SelectedInstanceId, point.x, point.z, previewAngle));
        if (SelectedDefinitionId != 0 && drop == DropTarget.Board && !canPlace)
            LastFeedback = InstallFailure;
        if (previewObject)
        {
            if (preview.Appearance != null) preview.Appearance.SetPlacementOutline(canPlace || drop == DropTarget.Offer);
            previewObject.SetActive(true);
        }
    }

    private bool TrySetPreviewPose(ref Vector3 point, out Vector3 position)
    {
        DevicePlacementBounds.Snap(ref point, PlacementGridSize);
        if (!Controller.TryGetDevicePlacementPose(point.x, point.z, previewAngle, out position, out var rotation)) return false;
        if (previewObject) previewObject.transform.SetPositionAndRotation(position, rotation);
        return true;
    }

    internal bool HandleBoardPointerDown(Vector2 pointer)
    {
        if (!CanEdit || (SellArea && SellArea.ContainsPointer(pointer)) ||
            PointerOnBackpack(pointer) || PointerOnControl(pointer)) return false;
        if (installByClick)
        {
            lastInstallClick = Time.frameCount;
            return FinishInstall(pointer, null);
        }
        if (!CanMovePlaced || IsDraggingDevice) return false;
        if (!ViewCamera) ViewCamera = Camera.main;
        if (!ViewCamera) return false;
        SyncPlacedObjects();
        if (!TryPickPlaced(pointer, out var view) || !TryGetDevice(view.Device.InstanceId, out var device) || !device.Placed)
            return false;
        boardPressPosition = placementPointer = pointer;
        BeginDrag(device);
        return true;
    }

    internal bool HandleBoardPointerUp(Vector2 pointer)
    {
        if (!IsMovingPlacedDevice) return false;
        if (BoardPointerMoved(pointer)) return FinishDrag(pointer, null);
        CancelPlacement();
        return false;
    }

    private bool BoardPointerMoved(Vector2 pointer)
    {
        var events = EventSystem.current;
        float threshold = events ? Mathf.Max(1, events.pixelDragThreshold) : 5;
        return (pointer - boardPressPosition).sqrMagnitude >= threshold * threshold;
    }

    private bool PointerOnBackpack(Vector2 pointer)
    {
        if (!BackpackDropArea || !BackpackDropArea.isActiveAndEnabled || !BackpackDropArea.interactable ||
            !BackpackDropArea.blocksRaycasts || BackpackDropArea.alpha <= 0f ||
            !(BackpackDropArea.transform is RectTransform rect)) return false;
        var canvas = BackpackDropArea.GetComponentInParent<Canvas>();
        if (!canvas || !canvas.isActiveAndEnabled) return false;
        Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        return RectTransformUtility.RectangleContainsScreenPoint(rect, pointer, camera);
    }

    private bool CommitSelected(Vector3 point)
    {
        return TryGetSelectedDevice(out _) && TrySetPreviewPose(ref point, out var position) &&
            IsInsidePlacementPlane(position) && Controller.PlaceDevice(SelectedInstanceId, point.x, point.z, previewAngle);
    }

    private bool FinishInstall(Vector2 pointer, GameObject pointerTarget)
    {
        bool installed = false;
        if (FindDropTarget(pointer, pointerTarget, out _) == DropTarget.Board && TryGetBoardPoint(pointer, out var point) &&
            TrySetPreviewPose(ref point, out var position) && IsInsidePlacementPlane(position))
            installed = Controller.TryInstallDevice(SelectedDefinitionId, point.x, point.z, previewAngle, out _);
        LastFeedback = installed ? "装置已安装。" : InstallFailure;
        if (installed || !installByClick) CancelPlacement();
        DeviceDropFinished?.Invoke();
        return installed;
    }

    private string InstallFailure => Controller.Session.Production.UsesTrainingStock
        ? "此处不可安装，或同型实训库存不足。" : "此处不可安装，或血肉残料不足。";

}
