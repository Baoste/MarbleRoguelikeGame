using System.Collections.Generic;
using MarblesECS;
using MarblesECS.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class DiegeticMachineUI
{
    private static readonly Color ToolPanelColor = new Color(.065f, .086f, .086f, .96f);
    private static readonly Color ToolButtonColor = new Color(.16f, .21f, .21f);
    private static readonly Color ToolSelectedColor = new Color(.28f, .42f, .34f);
    private static readonly Color ToolInk = new Color(.96f, .92f, .83f);
    private static readonly Color ToolError = new Color(1f, .62f, .56f);
    private static readonly Vector2 ToolButtonSize = new Vector2(126, 52);
    private const float ToolSpacing = 8;
    private const float ToolPadding = 10;
    private const float ToolHeadingHeight = 29;

    private readonly Dictionary<string, UnityEngine.UI.Button> productionToolButtons =
        new Dictionary<string, UnityEngine.UI.Button>();
    private RectTransform productionToolbar, productionToolSlots, productionToolPointer;
    private RawImage productionToolIcon;
    private TMP_Text productionToolPreviewLabel;
    private DeviceAppearance productionToolTargetAppearance;

    private void UpdateProductionTools()
    {
        if (!Controller || !Controller.CanUseProductionTools || !Placement || !Placement.isActiveAndEnabled || !Overlay)
        {
            HideProductionTools();
            return;
        }
#if ENABLE_LEGACY_INPUT_MANAGER
        UpdateProductionToolPointer(Input.mousePosition, Input.GetMouseButtonDown(0), Input.GetKeyDown(KeyCode.Escape));
#endif
        RefreshProductionToolbar();
    }

    private void RefreshProductionToolbar()
    {
        int visibleCount = 0;
        foreach (var tool in Controller.ProductionTools)
        {
            bool unlocked = Controller.IsProductionToolUnlocked(tool.ToolId);
            if (!productionToolButtons.TryGetValue(tool.ToolId, out var button))
            {
                if (!unlocked) continue;
                if (!productionToolbar) BuildProductionToolbar();
                button = CreateProductionToolButton(tool);
                productionToolButtons.Add(tool.ToolId, button);
            }
            button.gameObject.SetActive(unlocked);
            if (!unlocked) continue;
            visibleCount++;
            button.targetGraphic.color = tool == Controller.SelectedProductionTool ? ToolSelectedColor : ToolButtonColor;
        }
        if (!productionToolbar) return;
        productionToolbar.gameObject.SetActive(visibleCount != 0);
        int columns = Mathf.Min(2, visibleCount);
        int rows = (visibleCount + 1) / 2;
        productionToolbar.sizeDelta = new Vector2(
            ToolPadding * 2 + columns * ToolButtonSize.x + Mathf.Max(0, columns - 1) * ToolSpacing,
            ToolPadding * 2 + ToolHeadingHeight + rows * ToolButtonSize.y + Mathf.Max(0, rows - 1) * ToolSpacing);
    }

    private void BuildProductionToolbar()
    {
        productionToolbar = Panel(Overlay, "生产工具栏", ToolPanelColor, Vector2.zero, Vector2.zero).rectTransform;
        productionToolbar.anchorMin = productionToolbar.anchorMax = productionToolbar.pivot = Vector2.zero;
        productionToolbar.anchoredPosition = new Vector2(26, 26);
        productionToolbar.gameObject.AddComponent<CanvasGroup>();
        var heading = Label(productionToolbar, "标题", "生产工具", 20, Vector2.zero, new Vector2(120, 24),
            TextAlignmentOptions.MidlineLeft, ToolInk).rectTransform;
        heading.anchorMin = heading.anchorMax = Vector2.up;
        heading.anchoredPosition = new Vector2(ToolPadding, -ToolPadding - 11);
        var slots = new GameObject("工具", typeof(RectTransform), typeof(GridLayoutGroup));
        productionToolSlots = (RectTransform)slots.transform;
        productionToolSlots.SetParent(productionToolbar, false);
        productionToolSlots.anchorMin = Vector2.zero;
        productionToolSlots.anchorMax = Vector2.one;
        productionToolSlots.offsetMin = Vector2.one * ToolPadding;
        productionToolSlots.offsetMax = new Vector2(-ToolPadding, -ToolPadding - ToolHeadingHeight);
        var grid = slots.GetComponent<GridLayoutGroup>();
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 2;
        grid.cellSize = ToolButtonSize;
        grid.spacing = Vector2.one * ToolSpacing;
    }

    private UnityEngine.UI.Button CreateProductionToolButton(ProductionToolDefinition tool)
    {
        var background = Panel(productionToolSlots, $"工具 {tool.ToolId}", ToolButtonColor, Vector2.zero, ToolButtonSize);
        var button = background.gameObject.AddComponent<UnityEngine.UI.Button>();
        button.targetGraphic = background;
        var colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1.28f, 1.28f, 1.28f, 1);
        colors.selectedColor = colors.highlightedColor;
        colors.pressedColor = new Color(.78f, .84f, .81f, 1);
        button.colors = colors;
        CreateProductionToolIcon(background.transform, new Vector2(-41, 0), 34).texture = tool.Icon;
        Label(background.transform, "名称", tool.Name, 19, new Vector2(-21, 0), new Vector2(80, 44),
            TextAlignmentOptions.MidlineLeft, ToolInk);
        button.onClick.AddListener(() =>
        {
            if (!Controller.TrySelectProductionTool(tool.ToolId)) return;
            Placement.CancelPlacement();
            ClearHover();
            ClearProductionToolPointer();
            RefreshProductionToolbar();
        });
        return button;
    }

    internal void UpdateProductionToolPointer(Vector2 pointer, bool clicked, bool cancel)
    {
        var tool = Controller.SelectedProductionTool;
        if (tool == null || cancel || !Controller.CanUseProductionTools)
        {
            Controller.CancelProductionTool();
            ClearProductionToolPointer();
            return;
        }

        Placement.TryPickProductionToolTarget(pointer, out int instanceId);
        ProductionToolPreview preview;
        if (clicked)
        {
            if (Controller.TryUseProductionTool(instanceId, out preview))
            {
                deviceFeedback = preview.Status == ProductionToolStatus.Remove
                    ? $"已拆除「{preview.TargetName}」{(preview.RemovesPack ? "整套装置" : "")}。"
                    : $"已将「{preview.TargetName}」修复至 {preview.MaxDurability} 耐久。";
                deviceFeedbackUntil = Time.unscaledTime + 3;
                ClearProductionToolPointer();
                return;
            }
        }
        else preview = Controller.PreviewProductionTool(instanceId);

        var appearance = instanceId == 0 ? null : Controller.GetDeviceView(instanceId)?.Appearance;
        if (productionToolTargetAppearance != appearance)
        {
            if (productionToolTargetAppearance) productionToolTargetAppearance.SetProductionToolOutline(null);
            productionToolTargetAppearance = appearance;
        }
        if (productionToolTargetAppearance)
            productionToolTargetAppearance.SetProductionToolOutline(preview.Status == ProductionToolStatus.Repair);
        ShowProductionToolPointer(pointer, tool, preview);
    }

    private void ShowProductionToolPointer(Vector2 pointer, ProductionToolDefinition tool, ProductionToolPreview preview)
    {
        if (!productionToolPointer)
        {
            var panel = Panel(Overlay, "工具预览", ToolPanelColor, Vector2.zero, new Vector2(344, 112));
            panel.raycastTarget = false;
            productionToolPointer = panel.rectTransform;
            productionToolPointer.pivot = new Vector2(0, 1);
            productionToolIcon = CreateProductionToolIcon(productionToolPointer, new Vector2(-140, 23), 46);
            productionToolPreviewLabel = Label(productionToolPointer, "操作预览", "", 20, new Vector2(-110, 0),
                new Vector2(268, 98), TextAlignmentOptions.MidlineLeft, ToolInk);
            productionToolPreviewLabel.enableAutoSizing = true;
            productionToolPreviewLabel.fontSizeMin = 17;
            productionToolPreviewLabel.fontSizeMax = 20;
        }

        productionToolIcon.texture = tool.Icon;
        productionToolPreviewLabel.color = preview.CanApply ? ToolInk : ToolError;
        productionToolPreviewLabel.text = ProductionToolPreviewText(tool, preview);
        var canvas = Overlay.GetComponent<Canvas>();
        Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(Overlay, pointer, camera, out var point);
        var bounds = Overlay.rect;
        var size = productionToolPointer.sizeDelta;
        float x = point.x + 18;
        float y = point.y - 14;
        if (x + size.x > bounds.xMax - 12) x = point.x - size.x - 18;
        if (y - size.y < bounds.yMin + 12) y = point.y + size.y + 14;
        productionToolPointer.anchoredPosition = new Vector2(
            Mathf.Clamp(x, bounds.xMin + 12, bounds.xMax - size.x - 12),
            Mathf.Clamp(y, bounds.yMin + size.y + 12, bounds.yMax - 12));
        productionToolPointer.gameObject.SetActive(true);
    }

    private string ProductionToolPreviewText(ProductionToolDefinition tool, ProductionToolPreview preview)
    {
        string detail = preview.Status switch
        {
            ProductionToolStatus.Remove => preview.RemovesPack ? "拆除整套装置 · 不返还残料" : "拆除装置 · 不返还残料",
            ProductionToolStatus.Repair or ProductionToolStatus.InsufficientScrap =>
                $"耐久 {preview.RemainingDurability} → {preview.MaxDurability} · {preview.ScrapCost} 血肉残料",
            ProductionToolStatus.FullDurability => $"耐久已满（{preview.MaxDurability}）",
            ProductionToolStatus.UnlimitedDurability => "无限耐久，无需修复",
            ProductionToolStatus.Exhausted => "装置已损毁，无法修复",
            ProductionToolStatus.InvalidTarget => "请选择盘面上已安装的装置",
            _ => "当前无法使用工具"
        };
        if (preview.Status == ProductionToolStatus.InsufficientScrap)
            detail += $"\n残料不足（现有 {Controller.Session.BiomassScrapBalance}）";
        return $"{preview.TargetName ?? tool.Name}\n{detail}\nEsc 取消";
    }

    private static RawImage CreateProductionToolIcon(Transform parent, Vector2 position, float size)
    {
        var icon = new GameObject("工具图标", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        icon.rectTransform.SetParent(parent, false);
        icon.rectTransform.sizeDelta = Vector2.one * size;
        icon.rectTransform.anchoredPosition = position;
        icon.raycastTarget = false;
        return icon;
    }

    private void ClearProductionToolPointer()
    {
        if (productionToolTargetAppearance) productionToolTargetAppearance.SetProductionToolOutline(null);
        productionToolTargetAppearance = null;
        if (productionToolPointer) productionToolPointer.gameObject.SetActive(false);
    }

    private void HideProductionTools()
    {
        if (Controller) Controller.CancelProductionTool();
        ClearProductionToolPointer();
        if (productionToolbar) productionToolbar.gameObject.SetActive(false);
    }
}
