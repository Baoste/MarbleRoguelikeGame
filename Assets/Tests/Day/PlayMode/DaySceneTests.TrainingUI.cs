using System;
using System.Collections;
using System.IO;
using System.Linq;
using Cinemachine;
using MarblesECS.PhysX;
using MarblesECS.Presentation;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MarblesECS.Tests
{
    public sealed partial class DaySceneTests
    {
        [UnityTest]
        public IEnumerator TrainingTerminalAndMachineShowAllAuthorizedQuotas()
        {
            var store = new ChapterSaveStore(Path.Combine(NewChapterFixtureDirectory(), "chapter-campaign.json"));
            SeedMachineMorning(GameDaysLoader.Load(GameBalanceLoader.Load()), store, 4, PhaseFiveSeed, true);
            yield return LoadTestScene(controller => controller.ChapterSaveStoreOverride = store);
            var game = InTestScene<MarbleGameController>();
            var walker = InTestScene<RoomCameraMovement>();
            yield return Until(() => game.IsReady && walker.CanMove, "Day 5 Morning");
            localScene = game.PhysicsRoot.gameObject.scene;
            long version = game.Day.Version;
            Assert.That(game.TryOpenShop(version), Is.True);
            var shop = InTestScene<ShopUI>();
            yield return Until(() => shop.ShopCanvasGroup.interactable, "Day 5 training terminal");
            var daily = shop.ShopCanvasGroup.transform.Find("Daily Loadout");
            var stock = daily.Find("今日背包/装置列表/视窗/卡片");
            Assert.That(stock.GetComponentsInChildren<Button>(), Has.Length.EqualTo(7));
            foreach (var peg in game.GetDailyPegs())
            {
                var status = stock.Find($"装置 {peg.DefinitionId}/状态").GetComponent<TMP_Text>();
                Assert.That(status.text, Is.EqualTo($"剩余 {peg.TrainingRemaining} 件"));
            }
            PermissionCard(daily, 9018).onClick.Invoke();
            Assert.That(PermissionDetail(daily, "权限条件"), Does.Contain("剩余 1 件"));
            Assert.That(daily.Find("装置详情/装置操作").gameObject.activeSelf, Is.False);
            Assert.That(game.DailyLoadout.SelectedCount, Is.Zero);
            stock.GetComponentInParent<ScrollRect>().verticalNormalizedPosition = 0;
            yield return null;
            CapturePhaseFiveView("Day5-terminal");

            shop.ConfirmLoadoutAndClose();
            Assert.That(game.LoadoutConfirmed, Is.True);
            Assert.That(game.ShopOpen, Is.False);
            Assert.That(game.TryCompleteMorningPrep(game.CurrentDayDefinition.MorningPrep.Single().ObjectiveId, version), Is.True);
            yield return Until(() => walker.CanMove, "return from training terminal");
            var prep = InTestScene<MorningPrepController>();
            WalkTo(walker, -14, -13);
            WalkTo(walker, -14, -2);
            Assert.That(prep.TryInteract(), Is.True);
            var rig = InTestScene<DiegeticMachineUI>();
            yield return Until(() => game.Day.Phase == DayPhase.Production && rig.IsBoardOpen, "Day 5 machine");
            rig.RefreshInventory();
            Assert.That(rig.VisibleDeviceCount, Is.EqualTo(6));
            Assert.That(rig.DevicePager.activeSelf, Is.True);
            Assert.That(rig.DeviceDescriptions[0].text, Does.Contain("剩余 2 件"));
            Assert.That(rig.BeginDeviceDrag(0, Vector2.zero), Is.True);
            rig.EndDeviceDrag(new Vector2(-2000, -2000), rig.ItemGroup.gameObject);
            Assert.That(game.GetOwnedDevices(), Is.Empty);
            Assert.That(game.GetDailyPegs().Single(peg => peg.DefinitionId == 9033).TrainingRemaining, Is.EqualTo(2));
            Assert.That(game.TryInstallDevice(9033, .6f, -1.73f, 0, out int instance), Is.True);
            Assert.That(game.RemoveDevicePlacement(instance) || game.SellDevice(instance), Is.False);
            rig.RefreshInventory();
            Assert.That(rig.DeviceDescriptions[0].text, Does.Contain("剩余 1 件"));
            yield return null;
            CapturePhaseFiveView("Day5-machine-page1");
            rig.ChangeDevicePage(1);
            Assert.That(rig.VisibleDeviceCount, Is.EqualTo(1));
            Assert.That(rig.DeviceNames[0].text, Is.EqualTo("复制体"));
            Assert.That(rig.DeviceDescriptions[0].text, Does.Contain("剩余 1 件"));
            Assert.That(rig.DevicePageLabel.text, Is.EqualTo("2 / 2"));
            CapturePhaseFiveView("Day5-machine-page2");
        }

        [UnityTest]
        public IEnumerator HardenedBriefingPrecedesTheFiveTypeTerminalSelection()
        {
            var store = new ChapterSaveStore(Path.Combine(NewChapterFixtureDirectory(), "chapter-campaign.json"));
            SeedMachineMorning(GameDaysLoader.Load(GameBalanceLoader.Load()), store, 5, PhaseFiveSeed, false);
            yield return LoadTestScene(controller => controller.ChapterSaveStoreOverride = store);
            var game = InTestScene<MarbleGameController>();
            var walker = InTestScene<RoomCameraMovement>();
            yield return Until(() => game.IsReady && walker.CanMove, "Day 6 Morning");
            localScene = game.PhysicsRoot.gameObject.scene;
            long version = game.Day.Version;
            Assert.That(game.TryOpenShop(version), Is.False);
            var prep = InTestScene<MorningPrepController>();
            var notePoint = prep.transform.Find("Platform Note Anchor/Platform Note Interaction").position;
            WalkTo(walker, -14, -13);
            WalkTo(walker, notePoint.x - 5, -13);
            WalkTo(walker, notePoint.x - 5, notePoint.z);
            Assert.That(prep.TryInteract(), Is.True);
            Assert.That(prep.IsReading, Is.True);
            var note = prep.GetComponentsInChildren<TextMeshProUGUI>().Single(label => label.name == "Note Text");
            Assert.That(note.text, Does.Contain("普通珠 45 颗").And.Contain("凝血珠 20 颗")
                .And.Contain("污染珠 15 颗").And.Contain("硬化珠 20 颗").And.Contain($"{game.CurrentDayDefinition.TargetScore} 分"));
            Canvas.ForceUpdateCanvases();
            note.ForceMeshUpdate();
            Assert.That(note.isTextOverflowing, Is.False);
            CapturePhaseFiveView("Day6-briefing");
            Assert.That(prep.TryInteract(), Is.True);

            Assert.That(game.TryOpenShop(version), Is.True);
            var shop = InTestScene<ShopUI>();
            yield return Until(() => shop.ShopCanvasGroup.interactable, "Day 6 loadout terminal");
            var daily = shop.ShopCanvasGroup.transform.Find("Daily Loadout");
            foreach (uint id in new[] { 9033u, 9034u, 9040u, 9035u, 9038u })
                PermissionCard(daily, id).onClick.Invoke();
            PermissionCard(daily, 9036).onClick.Invoke();
            Assert.That(PermissionCardState(daily, 9036), Is.EqualTo("背包已满"));
            Assert.That(game.GetDailyPegs().Single(peg => peg.DefinitionId == 9036).Selected, Is.False);
            Assert.That(game.DailyLoadout.SelectedCount, Is.EqualTo(5));
            CapturePhaseFiveView("Day6-five-types");

            PermissionCard(daily, 9033).onClick.Invoke();
            Assert.That(game.DailyLoadout.SelectedCount, Is.EqualTo(4));
            PermissionCard(daily, 9036).onClick.Invoke();
            Assert.That(game.GetDailyPegs().Single(peg => peg.DefinitionId == 9036).Selected, Is.True);
        }

        private void CapturePhaseFiveView(string title)
        {
            string folder = Environment.GetEnvironmentVariable("MARBLES_PHASE5_REPORTS");
            if (string.IsNullOrEmpty(folder)) return;
            var camera = InTestScene<CinemachineBrain>().GetComponent<Camera>();
            const int width = 1600, height = 900;
            var target = new RenderTexture(width, height, 24);
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            var previousTarget = RenderTexture.active;
            var overlays = testScene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Canvas>())
                .Where(canvas => canvas.isRootCanvas && canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                .Select(canvas => (canvas, canvas.worldCamera, canvas.planeDistance)).ToArray();
            try
            {
                camera.targetTexture = target;
                foreach (var overlay in overlays)
                {
                    overlay.canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    overlay.canvas.worldCamera = camera;
                    overlay.canvas.planeDistance = camera.nearClipPlane + .15f;
                }
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                File.WriteAllBytes(Path.Combine(folder, $"{Environment.GetEnvironmentVariable("MARBLES_PHASE5_TAG")}-{title}.png"), image.EncodeToPNG());
            }
            finally
            {
                foreach (var overlay in overlays)
                {
                    overlay.canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    overlay.canvas.worldCamera = overlay.worldCamera;
                    overlay.canvas.planeDistance = overlay.planeDistance;
                }
                camera.targetTexture = null;
                RenderTexture.active = previousTarget;
                Object.Destroy(target);
                Object.Destroy(image);
            }
        }
    }
}
