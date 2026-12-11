using System;
using System.Collections.Generic;
using System.Linq;
using MarblesECS;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class ShopUI
{
    private static readonly Color TerminalInk = new Color(.91f, .88f, .79f);
    private static readonly Color TerminalMuted = new Color(.64f, .69f, .66f);
    private static readonly Color TicketColor = new Color(.94f, .77f, .45f);
    private static readonly Color TerminalPanel = new Color(.095f, .12f, .12f);
    private static readonly Color TerminalButton = new Color(.16f, .21f, .21f);
    private static readonly Color TerminalSelected = new Color(.18f, .31f, .26f);
    private static readonly Color TerminalLocked = new Color(.19f, .2f, .2f);
    private static readonly Color TerminalLockedSelected = new Color(.32f, .33f, .33f);
    private RectTransform dailyRoot;
    private DailyCards backpackCards, availableCards, shopCards, permissionCards, productionToolCards;
    private TMP_Text dayTitle, ticketBalance, backpackTitle, shopTitle, dailyFeedback, refreshLabel;
    private TMP_Text permissionName, permissionDescription, permissionCondition, permissionActionLabel;
    private TMP_Text confirmLoadoutLabel;
    private Button confirmLoadout, refreshStock;
    private Button permissionActionButton;
    private Action permissionAction;
    private uint selectedPermissionId;
    private (long dayVersion, int loadoutRevision, int refresh, bool commands, uint permissionId, long scrip) lastDailyView;
    private bool dailyWasOpen;

    private void RefreshDailyView(bool open)
    {
        if (!open)
        {
            dailyWasOpen = false;
            return;
        }
        if (!ShopCanvasGroup) return;
        if (!dailyRoot) BuildDailyView();
        var day = Controller.Day;
        var loadout = Controller.DailyLoadout;
        var session = Controller.Session;
        bool training = session.Production.UsesTrainingStock;
        var current = (day.Version, loadout.Revision, session.ShopRefreshCount, Controller.ShopCommandsAvailable,
            selectedPermissionId, session.CompanyScripBalance);
        if (!dailyWasOpen || !lastDailyView.Equals(current))
        {
            if (!dailyWasOpen) dailyFeedback.text = string.Empty;
            lastDailyView = current;
            dailyWasOpen = true;
            dayTitle.text = $"DAY {Controller.CurrentDayDefinition.Order}   {(training ? "公司设备实训" : "装置选择")}";
            ticketBalance.text = $"公司工票  {session.CompanyScripBalance}";
            if (!Controller.UsesPermissionCatalog) ticketBalance.text += "\n用于抽取装置使用权限";
            backpackTitle.text = training ? "实训库存" : $"今日背包  {loadout.SelectedCount} / {loadout.Capacity}";
            confirmLoadoutLabel.text = training ? "确认实训物资 [Esc]" : "确认背包 [Esc]";
            confirmLoadout.interactable = loadout.CanConfirm;
            var config = Controller.CurrentDayDefinition.DailyLoadout.Shop;
            RefreshDailyCards(day.Version, loadout, session.CompanyScripBalance, config);
        }
        backpackCards.Resize(compact: training);
        availableCards?.Resize();
        shopCards?.Resize();
        permissionCards?.Resize();
        productionToolCards?.Resize(minHeight: 126);
    }

    private void RefreshDailyCards(long version, DailyLoadoutSnapshot loadout, long scrip, DailyShopDefinition shop)
    {
        int backpack = 0;
        int available = 0;
        var pegs = Controller.GetDailyPegs();
        foreach (var peg in pegs)
        {
            string durability = peg.Durability < 0 ? "无限耐久" : $"耐久 {peg.Durability}";
            if (peg.TrainingRemaining is int remaining)
            {
                backpackCards.Bind(backpack++, peg.DefinitionId, peg.Name, durability,
                    $"剩余 {remaining} 件", false, Controller.UsesPermissionCatalog ? () => SelectPermission(peg.DefinitionId) : (Action)null);
                continue;
            }
            string detail = $"安装 {peg.InstallPrice} 血肉残料 · {durability}\n{peg.Description}";
            if (peg.Selected)
                backpackCards.Bind(backpack++, peg.DefinitionId, peg.Name, detail, peg.Required ? "必选" : "点击移除",
                    true, peg.Required ? (Action)null : () => ToggleDailyPeg(version, peg.DefinitionId));
            if (availableCards != null && peg.Permitted)
            {
                bool canSelect = !peg.Required && (peg.Selected || loadout.SelectedCount < loadout.Capacity);
                availableCards.Bind(available++, peg.DefinitionId, peg.Name, detail,
                    peg.Required ? "必选" : peg.Selected ? "背包中" : canSelect ? "加入背包" : "背包已满",
                    peg.Selected, canSelect ? (Action)(() => ToggleDailyPeg(version, peg.DefinitionId)) : null);
            }
        }
        backpackCards.Trim(backpack);
        if (Controller.UsesPermissionCatalog)
        {
            RefreshPermissions(version, loadout, scrip, pegs);
            RefreshProductionToolCards(version, scrip);
            return;
        }
        availableCards.Trim(available);
        RefreshOffers(version, loadout, scrip, shop);
    }

    private void RefreshOffers(long version, DailyLoadoutSnapshot loadout, long scrip, DailyShopDefinition shop)
    {
        int count = 0;
        if (shop != null)
            foreach (var offer in Controller.GetShopOffers())
            {
                bool canDraw = !offer.Sold && loadout.Draws < shop.SelectionLimit && scrip >= offer.Price;
                bool canSelect = offer.Sold && (offer.Selected || loadout.SelectedCount < loadout.Capacity);
                string state = offer.Sold ? offer.Selected ? "已抽取 · 背包中" : "已抽取 · 可选"
                    : $"{offer.Price} 张工票 · {(canDraw ? "抽取" : scrip < offer.Price ? "工票不足" : "抽取已达上限")}";
                Action request = canDraw ? (Action)(() => DrawPermission(offer)) :
                    canSelect ? (Action)(() => ToggleDailyPeg(version, offer.DefinitionId)) : null;
                shopCards.Bind(count++, offer.DefinitionId, offer.Name, offer.Description, state, offer.Sold, request);
            }
        shopCards.Trim(count);
        shopTitle.text = shop == null ? "商店抽取 · 暂时关闭" : count == 0 ? "商店抽取 · 当前无可抽取权限"
            : $"商店抽取  {loadout.Draws} / {shop.SelectionLimit}";
        refreshStock.gameObject.SetActive(shop?.RefreshCost != null);
        refreshStock.interactable = Controller.CanRefreshDailyShop;
        refreshLabel.text = shop?.RefreshCost == null ? string.Empty : $"刷新 · {shop.RefreshCost.Value} 工票";
    }

    private void RefreshPermissions(long version, DailyLoadoutSnapshot loadout, long scrip, DailyPegSnapshot[] pegs)
    {
        var catalog = Controller.GetDevicePermissionCatalog()
            .OrderBy(entry => entry.Status != DevicePermissionStatus.Unlocked)
            .ThenBy(entry => entry.DeviceId)
            .ToArray();
        if (selectedPermissionId == 0 && catalog.Length > 0) selectedPermissionId = catalog[0].DeviceId;
        bool training = Controller.Session.Production.UsesTrainingStock;
        bool hasRoom = loadout.SelectedCount < loadout.Capacity;
        for (int i = 0; i < catalog.Length; i++)
        {
            var entry = catalog[i];
            bool unlocked = entry.Status == DevicePermissionStatus.Unlocked;
            var peg = unlocked && !training && entry.EligibleForLoadout
                ? Array.Find(pegs, item => item.DefinitionId == entry.DeviceId) : default;
            bool canToggle = peg.Permitted && !peg.Required && (peg.Selected || hasRoom);
            string status = entry.Status switch
            {
                DevicePermissionStatus.Unlocked when training => "已解锁",
                DevicePermissionStatus.Unlocked when !peg.Permitted => "今日不可携带",
                DevicePermissionStatus.Unlocked when peg.Required => "必选",
                DevicePermissionStatus.Unlocked when peg.Selected => "背包中 · 点击移除",
                DevicePermissionStatus.Unlocked => hasRoom ? "点击加入" : "背包已满",
                DevicePermissionStatus.CompanyScrip => training ? "实训期间停购" : $"工票购买 · {entry.CompanyScripPrice} 张",
                _ => "通关解锁"
            };
            bool highlighted = peg.Permitted ? peg.Selected : selectedPermissionId == entry.DeviceId;
            permissionCards.Bind(i, entry.DeviceId, entry.Name, entry.Description, status, highlighted, () =>
            {
                if (canToggle) Controller.TryToggleLoadoutPeg(version, entry.DeviceId);
                SelectPermission(entry.DeviceId);
            }, locked: !unlocked);
        }
        permissionCards.Trim(catalog.Length);
        RefreshPermissionDetails(version, scrip, pegs, catalog.FirstOrDefault(entry => entry.DeviceId == selectedPermissionId));
    }

    private void SelectPermission(uint id)
    {
        selectedPermissionId = id;
        dailyFeedback.text = string.Empty;
        RefreshDailyView(Controller.ShopOpen);
    }

    private void RefreshPermissionDetails(long version, long scrip, DailyPegSnapshot[] pegs,
        DevicePermissionSnapshot entry)
    {
        permissionName.text = entry.Name;
        permissionDescription.text = entry.Description;
        permissionCondition.text = string.Empty;
        permissionAction = null;
        permissionActionButton.gameObject.SetActive(false);
        if (entry.DeviceId == 0) return;

        if (Controller.Session.Production.UsesTrainingStock && entry.Status != DevicePermissionStatus.DayClear)
        {
            var stock = Array.Find(pegs, item => item.DefinitionId == entry.DeviceId);
            permissionCondition.text = stock.TrainingRemaining is int remaining
                ? $"实训免费安装\n剩余 {remaining} 件"
                : entry.Status == DevicePermissionStatus.Unlocked ? "已解锁 · 今日无实训库存" : "实训期间暂停采购";
            return;
        }

        string day = entry.ConditionDayOrder.HasValue ? $"Day {entry.ConditionDayOrder.Value}" : entry.ConditionDayId;
        switch (entry.Status)
        {
            case DevicePermissionStatus.DayClear:
                permissionCondition.text = $"通关 {day} 后自动解锁";
                break;
            case DevicePermissionStatus.CompanyScrip:
                permissionCondition.text = $"权限价格  {entry.CompanyScripPrice} 张工票";
                if (day != null) permissionCondition.text += $"\n{day} 起可购买";
                if (scrip < entry.CompanyScripPrice) permissionCondition.text += "\n工票不足";
                ShowPermissionAction("购买权限", entry.PurchaseDayReached && scrip >= entry.CompanyScripPrice
                    ? (Action)(() => BuyPermission(version, entry)) : null);
                break;
            case DevicePermissionStatus.Unlocked:
                if (!entry.EligibleForLoadout)
                {
                    permissionCondition.text = "已解锁 · 今日不可携带";
                    break;
                }
                var peg = pegs.First(item => item.DefinitionId == entry.DeviceId);
                permissionCondition.text = $"已解锁\n安装 {peg.InstallPrice} 血肉残料";
                if (peg.Required) permissionCondition.text += "\n今日必选";
                else if (peg.Selected) permissionCondition.text += "\n背包中";
                break;
        }
    }

    private void ShowPermissionAction(string label, Action action)
    {
        permissionAction = action;
        permissionActionLabel.text = label;
        permissionActionButton.gameObject.SetActive(true);
        permissionActionButton.interactable = action != null;
    }

    private void BuyPermission(long version, DevicePermissionSnapshot entry)
    {
        dailyFeedback.text = Controller.TryBuyDevicePermission(version, entry.DeviceId, out string error)
            ? $"已解锁「{entry.Name}」。" : error;
        RefreshDailyView(Controller.ShopOpen);
    }

    private void ToggleDailyPeg(long version, uint id)
    {
        if (Controller.TryToggleLoadoutPeg(version, id)) dailyFeedback.text = string.Empty;
        RefreshDailyView(Controller.ShopOpen);
    }

    private void DrawPermission(ShopOfferSnapshot offer)
    {
        dailyFeedback.text = Controller.BuyOffer(offer.Index, offer.DefinitionId)
            ? $"获得「{offer.Name}」使用权限。可在上方加入背包。"
            : "抽取未完成，请检查工票与剩余次数。";
        RefreshDailyView(Controller.ShopOpen);
    }

    internal void ConfirmLoadoutAndClose()
    {
        if (!Controller || !Controller.ShopCommandsAvailable) return;
        long version = Controller.Day.Version;
        bool confirmed = Controller.TryConfirmLoadout(version);
        if (confirmed) Controller.TryCloseShop(version);
        RefreshView();
        if (!confirmed && dailyFeedback)
            dailyFeedback.text = $"至少选择 {Controller.CurrentDayDefinition.DailyLoadout.MinLoadoutTypeCount} 种装置。";
    }

    private void BuildDailyView()
    {
        var group = ShopCanvasGroup.transform;
        dailyRoot = Panel("Daily Loadout", group, new Rect(.055f, .055f, .89f, .89f), new Color(.065f, .086f, .086f));
        dayTitle = Label(dailyRoot, "日期", new Rect(.027f, .883f, .59f, .09f), 44, TerminalInk);
        var ticket = Panel("工票图标", dailyRoot, new Rect(.653f, .924f, .025f, .026f), TicketColor);
        Panel("票面", ticket, new Rect(.18f, .24f, .64f, .52f), TerminalPanel);
        Panel("票面戳记", ticket, new Rect(.64f, .26f, .07f, .48f), TicketColor);
        ticketBalance = Label(dailyRoot, "公司工票", new Rect(.692f, .886f, .28f, .085f), 26, TicketColor);
        var backpack = Panel("今日背包", dailyRoot, new Rect(.023f, .107f, .295f, .754f), TerminalPanel);
        backpackTitle = Label(backpack, "容量", new Rect(.055f, .899f, .89f, .085f), 32, TerminalInk);
        backpackCards = new DailyCards(this, backpack, new Rect(.05f, .03f, .9f, .862f), 1);
        if (Controller.UsesPermissionCatalog) BuildPermissionCatalog();
        else BuildOfferShelves();

        dailyFeedback = Label(dailyRoot, "反馈", new Rect(.025f, .022f, .64f, .057f), 23, TicketColor);
        DailyButton(dailyRoot, "返回房间", new Rect(.671f, .022f, .128f, .056f), "返回房间", HandleCloseClicked, out _);
        confirmLoadout = DailyButton(dailyRoot, "确认背包", new Rect(.811f, .022f, .164f, .056f), "确认背包",
            ConfirmLoadoutAndClose, out confirmLoadoutLabel);
        confirmLoadout.targetGraphic.color = TerminalSelected;
    }

    private void BuildPermissionCatalog()
    {
        bool hasTools = Controller.ProductionTools.Count != 0;
        float bottom = hasTools ? .354f : .107f;
        float height = .861f - bottom;
        var catalog = Panel("装置目录", dailyRoot, new Rect(.334f, bottom, .394f, height), TerminalPanel);
        Label(catalog, "标题", new Rect(.045f, .899f, .91f, .085f), 32, TerminalInk).text = "装置目录";
        permissionCards = new DailyCards(this, catalog, new Rect(.043f, .03f, .914f, .862f), 2);
        var detail = Panel("装置详情", dailyRoot, new Rect(.744f, bottom, .232f, height), TerminalPanel);
        permissionName = Label(detail, "名称", new Rect(.07f, .833f, .86f, .13f), 32, TerminalInk);
        permissionDescription = Label(detail, "说明", new Rect(.07f, .49f, .86f, .31f), 26, TerminalMuted);
        permissionDescription.alignment = TextAlignmentOptions.TopLeft;
        permissionCondition = Label(detail, "权限条件", new Rect(.07f, .19f, .86f, .27f), 25, TicketColor);
        permissionActionButton = DailyButton(detail, "装置操作", new Rect(.07f, .055f, .86f, .098f), "",
            () => permissionAction?.Invoke(), out permissionActionLabel);
        if (hasTools)
        {
            var shelf = Panel("生产工具", dailyRoot, new Rect(.334f, .107f, .642f, .228f), TerminalPanel);
            Label(shelf, "标题", new Rect(.028f, .765f, .944f, .20f), 31, TerminalInk).text = "生产工具";
            productionToolCards = new DailyCards(this, shelf, new Rect(.028f, .08f, .944f, .67f), 2, "工具列表");
        }
    }

    private void RefreshProductionToolCards(long version, long scrip)
    {
        if (productionToolCards == null) return;
        int index = 0;
        foreach (var tool in Controller.ProductionTools)
        {
            bool unlocked = Controller.IsProductionToolUnlocked(tool.ToolId);
            bool affordable = scrip >= tool.UnlockCost;
            string state = unlocked ? "已解锁" : $"{tool.UnlockCost} 张工票 · {(affordable ? "购买" : "工票不足")}";
            Action buy = unlocked || !affordable ? null : () =>
            {
                dailyFeedback.text = Controller.TryBuyProductionTool(version, tool.ToolId, out var error)
                    ? $"已解锁「{tool.Name}」。生产时可在工具栏使用。" : error;
                RefreshDailyView(Controller.ShopOpen);
            };
            productionToolCards.Bind(index++, $"工具 {tool.ToolId}", tool.Icon, tool.Name, tool.Description,
                state, unlocked, buy, locked: !unlocked && !affordable);
        }
        productionToolCards.Trim(index);
    }

    private void BuildOfferShelves()
    {
        var options = Panel("可选装置", dailyRoot, new Rect(.334f, .49f, .642f, .371f), TerminalPanel);
        var shop = Panel("商店抽取", dailyRoot, new Rect(.334f, .107f, .642f, .368f), TerminalPanel);
        Label(options, "标题", new Rect(.025f, .83f, .94f, .14f), 30, TerminalInk).text = "可选装置";
        shopTitle = Label(shop, "标题", new Rect(.025f, .83f, .66f, .14f), 30, TerminalInk);
        availableCards = new DailyCards(this, options, new Rect(.024f, .045f, .952f, .772f), 2);
        shopCards = new DailyCards(this, shop, new Rect(.024f, .045f, .952f, .772f), 2);
        refreshStock = DailyButton(shop, "刷新", new Rect(.746f, .835f, .23f, .128f), "", () =>
        {
            if (Controller.RefreshShop()) dailyFeedback.text = "商品已刷新。";
            RefreshDailyView(Controller.ShopOpen);
        }, out refreshLabel);
    }

    private static RectTransform Area(string name, Transform parent, Rect anchors)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = anchors.min;
        rect.anchorMax = anchors.max;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    private static RectTransform Panel(string name, Transform parent, Rect anchors, Color color)
    {
        var rect = Area(name, parent, anchors);
        rect.gameObject.AddComponent<Image>().color = color;
        return rect;
    }

    private TMP_Text Label(Transform parent, string name, Rect anchors, float size, Color color)
    {
        var rect = Area(name, parent, anchors);
        var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
        if (TerminalFont) label.font = TerminalFont;
        label.fontSize = size;
        label.color = color;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.raycastTarget = false;
        label.enableAutoSizing = true;
        label.fontSizeMin = size * .65f;
        label.fontSizeMax = size;
        label.overflowMode = TextOverflowModes.Ellipsis;
        return label;
    }

    private Button DailyButton(Transform parent, string name, Rect anchors, string text, Action click, out TMP_Text label)
    {
        var rect = Panel(name, parent, anchors, TerminalButton);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = rect.GetComponent<Image>();
        button.onClick.AddListener(() => click());
        label = Label(rect, "文字", new Rect(.05f, .05f, .9f, .9f), 24, TerminalInk);
        label.text = text;
        label.alignment = TextAlignmentOptions.Center;
        return button;
    }

    private sealed class DailyCards
    {
        private readonly ShopUI owner;
        private readonly RectTransform viewport, content;
        private readonly GridLayoutGroup grid;
        private readonly List<Card> cards = new List<Card>();
        private readonly int columns;
        private int visibleCount;

        internal DailyCards(ShopUI owner, Transform parent, Rect area, int columns, string listName = "装置列表")
        {
            this.owner = owner;
            this.columns = columns;
            var scroll = Area(listName, parent, area).gameObject.AddComponent<ScrollRect>();
            viewport = Panel("视窗", scroll.transform, new Rect(0, 0, 1, 1), Color.clear);
            viewport.gameObject.AddComponent<RectMask2D>();
            content = Area("卡片", viewport, new Rect(0, 1, 1, 0));
            content.pivot = new Vector2(.5f, 1);
            grid = content.gameObject.AddComponent<GridLayoutGroup>();
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = columns;
            grid.spacing = new Vector2(9, 9);
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.scrollSensitivity = 28;
            scroll.movementType = ScrollRect.MovementType.Clamped;
        }

        internal void Resize(bool compact = false, float minHeight = 92)
        {
            float width = Mathf.Max(1, (viewport.rect.width - (columns - 1) * grid.spacing.x) / columns);
            float height = compact && visibleCount > 0
                ? Mathf.Clamp((viewport.rect.height + grid.spacing.y) / visibleCount - grid.spacing.y, 66, 100)
                : Mathf.Clamp(viewport.rect.height * .42f, minHeight, 136);
            var desired = new Vector2(width, height);
            if (grid.cellSize != desired) grid.cellSize = desired;
        }

        internal void Bind(int index, uint id, string title, string description, string state, bool selected, Action action,
            bool locked = false) =>
            Bind(index, $"装置 {id}", DeviceResourceCatalog.Current.Get(id).Icon, title, description, state, selected, action, locked);

        internal void Bind(int index, string objectName, Texture2D icon, string title, string description, string state,
            bool selected, Action action, bool locked)
        {
            while (cards.Count <= index) cards.Add(new Card(owner, content));
            var card = cards[index];
            card.Button.gameObject.name = objectName;
            card.Button.gameObject.SetActive(true);
            card.Click = action;
            card.Button.interactable = action != null;
            card.Button.targetGraphic.color = locked ? (selected ? TerminalLockedSelected : TerminalLocked)
                : selected ? TerminalSelected : TerminalButton;
            card.Title.text = title;
            card.Description.text = description;
            card.State.text = state;
            card.Icon.texture = icon;
            card.Icon.color = locked ? TerminalMuted : Color.white;
            card.Icon.enabled = icon;
            card.Fallback.enabled = !icon;
        }

        internal void Trim(int length)
        {
            visibleCount = length;
            for (int i = length; i < cards.Count; i++) cards[i].Button.gameObject.SetActive(false);
        }

        private sealed class Card
        {
            internal readonly Button Button;
            internal readonly TMP_Text Title, Description, State, Fallback;
            internal readonly RawImage Icon;
            internal Action Click;

            internal Card(ShopUI owner, Transform parent)
            {
                var panel = Panel("装置", parent, new Rect(), TerminalButton);
                Button = panel.gameObject.AddComponent<Button>();
                Button.targetGraphic = panel.GetComponent<Image>();
                Button.onClick.AddListener(() => Click?.Invoke());
                var iconArea = Area("图标区域", panel, new Rect(.026f, .51f, .114f, .39f));
                Icon = Area("图标", iconArea, new Rect(0, 0, 1, 1)).gameObject.AddComponent<RawImage>();
                Icon.raycastTarget = false;
                Icon.gameObject.AddComponent<AspectRatioFitter>().aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                Fallback = owner.Label(panel, "装置标识", new Rect(.044f, .49f, .1f, .38f), 28, TicketColor);
                Fallback.text = "◇";
                Title = owner.Label(panel, "名称", new Rect(.156f, .67f, .81f, .26f), 26, TerminalInk);
                Description = owner.Label(panel, "说明", new Rect(.156f, .253f, .81f, .41f), 21, TerminalMuted);
                State = owner.Label(panel, "状态", new Rect(.156f, .045f, .81f, .18f), 20, TicketColor);
            }
        }
    }
}
