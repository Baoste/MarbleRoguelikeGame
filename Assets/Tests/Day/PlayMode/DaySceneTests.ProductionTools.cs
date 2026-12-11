using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using MarblesECS.PhysX;
using MarblesECS.Presentation;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace MarblesECS.Tests
{
    public sealed partial class DaySceneTests
    {
        [UnityTest]
        public IEnumerator ProductionToolToolbarPurchasesPreviewsAndOwnsBoardInput()
        {
            var campaign = GameDaysLoader.Load(GameBalanceLoader.Load());
            var store = new ChapterSaveStore(Path.Combine(NewChapterFixtureDirectory(), "chapter-campaign.json"));
            var morning = new ChapterSaveData
            {
                revision = 1, sequenceId = campaign.SequenceId, dayId = campaign.Days[0].DayId,
                companyScripBalance = 5, runSeed = 17, randomState = 17
            };
            Assert.That(store.TryCommit(new ChapterSaveData(), morning, out string error), Is.True, error);
            yield return LoadTestScene(controller => controller.ChapterSaveStoreOverride = store);
            var game = InTestScene<MarbleGameController>();
            var walker = InTestScene<RoomCameraMovement>();
            var rig = InTestScene<DiegeticMachineUI>();
            yield return Until(() => game.IsReady && walker.CanMove, "tool fixture morning");
            localScene = game.PhysicsRoot.gameObject.scene;
            Assert.That(game.TryOpenShop(game.Day.Version), Is.True);
            var shop = InTestScene<ShopUI>();
            yield return Until(() => shop.ShopCanvasGroup.interactable, "production tools are listed in the terminal");
            var daily = shop.ShopCanvasGroup.transform.Find("Daily Loadout");
            var cards = daily.Find("生产工具/工具列表/视窗/卡片");
            var shovelPurchase = cards.Find("工具 shovel").GetComponent<Button>();
            var repairPurchase = cards.Find("工具 repair").GetComponent<Button>();
            var shovelPrice = shovelPurchase.transform.Find("状态").GetComponent<TMP_Text>();
            var repairPrice = repairPurchase.transform.Find("状态").GetComponent<TMP_Text>();
            Assert.That(shovelPrice.text, Does.Contain("2 张工票"));
            Assert.That(repairPrice.text, Does.Contain("3 张工票"));
            Canvas.ForceUpdateCanvases();
            yield return null;
            shovelPrice.ForceMeshUpdate();
            repairPrice.ForceMeshUpdate();
            Assert.That(shovelPrice.isTextOverflowing || repairPrice.isTextOverflowing, Is.False);
            CapturePhaseFiveView("production-tools-shop");

            int selectedCount = game.DailyLoadout.SelectedCount;
            shovelPurchase.onClick.Invoke();
            Assert.That(shovelPurchase.IsInteractable(), Is.False);
            Assert.That(game.Session.CompanyScripBalance, Is.EqualTo(3));
            repairPurchase.onClick.Invoke();
            Assert.That(repairPurchase.IsInteractable(), Is.False);
            Assert.That(repairPrice.text, Is.EqualTo("已解锁"));
            Assert.That(game.Session.CompanyScripBalance, Is.Zero);
            Assert.That(game.DailyLoadout.SelectedCount, Is.EqualTo(selectedCount));
            Assert.That(store.TryLoad(campaign.SequenceId, out var purchased, out error), Is.True, error);
            Assert.That(purchased.unlockedProductionToolIds, Is.EquivalentTo(new[] { "shovel", "repair" }));

            daily.Find("确认背包").GetComponent<Button>().onClick.Invoke();
            foreach (var objective in game.CurrentDayDefinition.MorningPrep)
                Assert.That(game.TryCompleteMorningPrep(objective.ObjectiveId, game.Day.Version), Is.True);
            yield return Until(() => walker.CanMove, "return from terminal");
            WalkTo(walker, -14, -13);
            WalkTo(walker, -14, -2);
            Assert.That(InTestScene<MorningPrepController>().TryInteract(), Is.True);
            yield return Until(() => game.Day.Phase == DayPhase.Production && rig.IsBoardOpen, "machine tool bar");
            var toolbar = (RectTransform)rig.Overlay.Find("生产工具栏");
            var shovel = toolbar.Find("工具/工具 shovel").GetComponent<Button>();
            var repair = toolbar.Find("工具/工具 repair").GetComponent<Button>();
            Canvas.ForceUpdateCanvases();
            Assert.That(toolbar.rect.width, Is.GreaterThan(0));
            Assert.That(shovel.GetComponentInChildren<RawImage>().texture, Is.Not.Null);
            Assert.That(repair.GetComponentInChildren<RawImage>().texture, Is.Not.Null);
            Assert.That(game.GetOwnedDevices(), Is.Empty);

            const uint valuePeg = 9034;
            const float x = .40f, z = .68f;
            Assert.That(game.TryInstallDevice(valuePeg, x, z, 0, out int id), Is.True);
            var body = FindDeviceBody(id);
            Vector2 devicePoint = rig.ViewCamera.WorldToScreenPoint(body.PlacementCenter);
            Assert.That(rig.Placement.BeginInstallSelection(valuePeg, devicePoint, click: true), Is.True);
            repair.onClick.Invoke();
            Assert.That(rig.Placement.SelectedDefinitionId, Is.Zero);
            Assert.That(rig.Placement.HandleBoardPointerDown(devicePoint), Is.False);
            rig.UpdateProductionToolPointer(devicePoint, clicked: false, cancel: false);
            var preview = rig.Overlay.Find("工具预览");
            var previewText = preview.GetComponentInChildren<TMP_Text>();
            Assert.That(previewText.text, Does.Contain("耐久已满"));
            rig.UpdateProductionToolPointer(devicePoint, clicked: true, cancel: true);
            Assert.That(game.SelectedProductionTool, Is.Null);
            Assert.That(preview.gameObject.activeSelf, Is.False);
            Assert.That(game.GetOwnedDevices(), Has.Length.EqualTo(1));
            yield return null;

            Assert.That(game.BeginRound(), Is.True);
            const BindingFlags privateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
            var simulation = (MarbleSimulation)typeof(MarbleGameController).GetField("simulation", privateInstance).GetValue(game);
            var context = simulation.Context;
            Assert.That(context.TryGetDevice(id, out var entity, out _), Is.True);
            DeviceDurabilitySystem.SetLimit(context, entity, 4);
            Assert.That(DeviceDurabilitySystem.TryUse(context, id), Is.True);
            Assert.That(DeviceDurabilitySystem.TryUse(context, id), Is.True);

            game.SetFireHeld(true);
            repair.onClick.Invoke();
            game.FireOnce();
            game.SetFireHeld(true);
            yield return new WaitForSecondsRealtime(.15f);
            Assert.That(game.Session.OriginalMarblesLaunched, Is.Zero);
            Assert.That(game.CanInstallDevices, Is.False);
            Assert.That(game.Session.Phase, Is.EqualTo(RoundPhase.Playing));
            var statusHud = (RectTransform)InTestScene<ScoreListener>().StatusHud.transform;
            Assert.That(toolbar.TransformPoint(toolbar.rect.max).x, Is.LessThan(statusHud.TransformPoint(statusHud.rect.min).x));
            long scrap = game.Session.BiomassScrapBalance;
            CampaignWalletSystem.Set(context, GameCurrency.BiomassScrap, 0);
            rig.UpdateProductionToolPointer(devicePoint, clicked: true, cancel: false);
            Assert.That(previewText.text, Does.Contain("残料不足").And.Contain("耐久 2 → 4"));
            Assert.That(game.SelectedProductionTool.ToolId, Is.EqualTo("repair"));
            Assert.That(game.GetOwnedDevices().Single().RemainingDurability, Is.EqualTo(2));
            CapturePhaseFiveView("production-tools-insufficient");

            CampaignWalletSystem.Set(context, GameCurrency.BiomassScrap, scrap);
            rig.UpdateProductionToolPointer(devicePoint, clicked: false, cancel: false);
            var outline = ProductionToolOutline(game.GetDeviceModel(id));
            Assert.That(outline.g, Is.GreaterThan(outline.r));
            long quote = game.PreviewProductionTool(id).ScrapCost;
            Assert.That(previewText.text, Does.Contain($"{quote} 血肉残料"));
            CapturePhaseFiveView("production-tools-repair");

            rig.UpdateProductionToolPointer(devicePoint, clicked: true, cancel: false);
            Assert.That(game.GetOwnedDevices().Single().RemainingDurability, Is.EqualTo(4));
            Assert.That(game.Session.BiomassScrapBalance, Is.EqualTo(scrap - quote));
            Assert.That(game.SelectedProductionTool, Is.Null);
            Assert.That(game.CanInstallDevices, Is.False, "the committing frame still belongs to the tool");
            rig.UpdateProductionToolPointer(devicePoint, clicked: true, cancel: false);
            Assert.That(game.Session.BiomassScrapBalance, Is.EqualTo(scrap - quote));
            yield return null;

            shovel.onClick.Invoke();
            var bridge = (MarblePhysicsBridge)typeof(MarbleGameController).GetField("bridge", privateInstance).GetValue(game);
            var fixedPin = bridge.GeneratedBoardLayout.GetComponentInChildren<CapsuleCollider>();
            Assert.That(fixedPin, Is.Not.Null);
            Vector2 pinPoint = rig.ViewCamera.WorldToScreenPoint(fixedPin.bounds.center);
            rig.UpdateProductionToolPointer(pinPoint, clicked: true, cancel: false);
            Assert.That(previewText.text, Does.Contain("请选择盘面上已安装"));
            Assert.That(fixedPin.gameObject.activeInHierarchy, Is.True);
            Assert.That(game.SelectedProductionTool.ToolId, Is.EqualTo("shovel"));
            rig.UpdateProductionToolPointer(devicePoint, clicked: false, cancel: false);
            outline = ProductionToolOutline(game.GetDeviceModel(id));
            Assert.That(outline.r, Is.GreaterThan(outline.g));
            CapturePhaseFiveView("production-tools-shovel");
            rig.UpdateProductionToolPointer(devicePoint, clicked: true, cancel: false);
            Assert.That(game.GetOwnedDevices(), Is.Empty);
            Assert.That(body == null || !body.gameObject.activeInHierarchy, Is.True);
            Assert.That(game.Session.BiomassScrapBalance, Is.EqualTo(scrap - quote));
            Assert.That(game.SelectedProductionTool, Is.Null);
            yield return null;

            Assert.That(game.TryInstallDevice(valuePeg, x, z, 0, out _), Is.True);
            game.FireOnce();
            yield return Until(() => game.Session.OriginalMarblesLaunched == 1, "fresh fire input works after using a tool");
        }

        private static Color ProductionToolOutline(GameObject model)
        {
            var mesh = model.GetComponentsInChildren<MeshRenderer>()
                .First(renderer => renderer.enabled && renderer.name == QuickOutline.NodeName);
            var properties = new MaterialPropertyBlock();
            mesh.GetPropertyBlock(properties, 1);
            return properties.GetColor("_OutlineColor");
        }
    }
}
