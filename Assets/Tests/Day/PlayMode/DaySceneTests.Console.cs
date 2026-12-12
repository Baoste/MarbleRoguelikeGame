using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IngameDebugConsole;
using MarblesECS.PhysX;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace MarblesECS.Tests
{
    public sealed partial class DaySceneTests
    {
        [UnityTest]
        public IEnumerator ConsoleTeardownReleasesInputAndCancelsPendingWritesBeforeReload()
        {
            var store = new ChapterSaveStore(Path.Combine(NewChapterFixtureDirectory(), "chapter-campaign.json"));
            yield return LoadTestScene(c => c.ChapterSaveStoreOverride = store);
            var game = InTestScene<MarbleGameController>();
            yield return Until(() => game.IsReady, "controller");
            localScene = game.PhysicsRoot.gameObject.scene;
            var console = DebugLogManager.Instance;
            float initialSpeed = Time.timeScale;
            int Registrations()
            {
                var methods = new List<ConsoleMethodInfo>();
                DebugLogConsole.FindCommands("day.set", false, methods);
                return methods.Count;
            }

            try
            {
                console.ShowLogWindow();
                DebugLogConsole.ExecuteCommand("game.speed 2");
                DebugLogConsole.ExecuteCommand("blood.infinite true");
                yield return Until(() => game.QuoteShot(0).Cost == 0, "free shots");
                DebugLogConsole.ExecuteCommand("day.set day3");
                console.gameObject.SetActive(false);
                Assert.That(MarbleGameController.GameplayInputBlocked, Is.False);
                Assert.That(Registrations(), Is.Zero);
                Assert.That(Time.timeScale, Is.EqualTo(initialSpeed));
                yield return Until(() => game.QuoteShot(0).Cost > 0, "restore shot cost");
                Assert.That(File.Exists(store.FilePath), Is.False, "a cancelled command must not write a save");
                console.gameObject.SetActive(true);
                Assert.That(Registrations(), Is.EqualTo(1));
                console.enabled = false;
                yield return Until(() => Registrations() == 0, "unregister when manager stops");
                console.enabled = true;
                yield return Until(() => Registrations() == 1, "register after re-enable");
                console.ShowLogWindow();
                Object.Destroy(console.gameObject);
                yield return null;
                Assert.That(MarbleGameController.GameplayInputBlocked, Is.False);
                Assert.That(Registrations(), Is.Zero);
                yield return SceneManager.UnloadSceneAsync(testScene);
                yield return LoadTestScene(c => c.ChapterSaveStoreOverride = store);
                var next = InTestScene<MarbleGameController>();
                yield return Until(() => next.IsReady, "recreated console");
                localScene = next.PhysicsRoot.gameObject.scene;
                Assert.That(next.Day.DayId, Is.EqualTo("day0"));
                Assert.That(Registrations(), Is.EqualTo(1));
                Assert.That(Object.FindObjectsByType<DebugLogManager>(FindObjectsSortMode.None), Has.Length.EqualTo(1));
            }
            finally
            {
                if (console)
                {
                    console.gameObject.SetActive(true);
                    console.enabled = true;
                    if (console.IsLogWindowVisible) console.HideLogWindow();
                }
                Time.timeScale = initialSpeed;
            }
        }

        [UnityTest]
        public IEnumerator ConsoleCommandsUseTheActiveSimulationAndKeepRunningBehindTheWindow()
        {
            var console = DebugLogManager.Instance;
            Assert.That(console, Is.Not.Null);
            Assert.That(console.GetComponentInChildren<EventSystem>(), Is.Null,
                "The persistent console must leave event registration to the incoming scene.");
            var store = new ChapterSaveStore(Path.Combine(NewChapterFixtureDirectory(), "chapter-campaign.json"));
            yield return LoadTestScene(c => c.ChapterSaveStoreOverride = store);
            var game = InTestScene<MarbleGameController>();
            yield return Until(() => game.IsReady, "controller");
            localScene = game.PhysicsRoot.gameObject.scene;
            var events = InTestScene<EventSystem>();
            Assert.That(EventSystem.current, Is.SameAs(events));
            Assert.That(console.IsLogWindowVisible || console.PopupEnabled, Is.False);
            Assert.That(Object.FindObjectsByType<DebugLogManager>(FindObjectsSortMode.None), Has.Length.EqualTo(1));
            string[] names = { "game.speed", "game.state", "day.set", "day.restart", "day.info", "blood.set", "blood.infinite",
                "ball.spawn", "ball.clear", "store.unlock_all", "device.repair_all", "device.infinite",
                "economy.residue.add", "economy.score.set", "ecs.info" };
            foreach (var name in names)
            {
                var methods = new List<ConsoleMethodInfo>();
                DebugLogConsole.FindCommands(name, false, methods);
                Assert.That(methods, Has.Count.EqualTo(1), name);
            }
            var logs = new List<string>();
            void Record(string message, string trace, LogType type) { if (message.StartsWith("[#")) logs.Add(message); }
            Application.logMessageReceived += Record;
            float speed = Time.timeScale;
            try
            {
                console.ShowLogWindow();
                Assert.That(MarbleGameController.GameplayInputBlocked, Is.True);
                Assert.That(events.sendNavigationEvents, Is.False);
                var commandInput = console.GetComponentInChildren<CommandInputField>(true);
                yield return Until(() => commandInput.isFocused, "console command input focus");
                Assert.That(events.currentSelectedGameObject, Is.SameAs(commandInput.gameObject));
                Assert.That(game.Paused, Is.False);
                DebugLogConsole.ExecuteCommand("game.state");
                DebugLogConsole.ExecuteCommand("day.info");
                DebugLogConsole.ExecuteCommand("game.speed 2");
                Assert.That(Time.timeScale, Is.EqualTo(2));
                DebugLogConsole.ExecuteCommand("game.speed 1");
                DebugLogConsole.ExecuteCommand("store.unlock_all");
                yield return Until(() => File.Exists(store.FilePath), "device grants written");
                Assert.That(game.GetDevicePermissionCatalog().All(p => p.Status == DevicePermissionStatus.Unlocked), Is.True);
                long version = game.Day.Version;
                Assert.That(game.TryOpenShop(version), Is.True);
                Assert.That(game.TryConfirmLoadout(version), Is.True);
                Assert.That(game.TryCloseShop(version), Is.True);
                foreach (var objective in game.CurrentDayDefinition.MorningPrep)
                    Assert.That(game.TryCompleteMorningPrep(objective.ObjectiveId, version), Is.True);
                Assert.That(game.TryCompleteWakeUp(version, out _), Is.True);
                Assert.That(game.BeginRound(), Is.True);
                long initial = game.Session.BiomassScrapBalance;
                DebugLogConsole.ExecuteCommand("blood.set 80");
                DebugLogConsole.ExecuteCommand("blood.infinite true");
                DebugLogConsole.ExecuteCommand("economy.score.set 120");
                DebugLogConsole.ExecuteCommand("economy.residue.add 20");
                DebugLogConsole.ExecuteCommand("device.infinite true");
                DebugLogConsole.ExecuteCommand("device.repair_all");
                DebugLogConsole.ExecuteCommand("ecs.info");
                game.SetFireHeld(true);
                game.FireOnce();
                long tick = game.Snapshot.Tick;
                yield return Until(() => game.Snapshot.Tick > tick && game.Snapshot.Score == 120, "live production");
                Assert.That(game.Snapshot.OriginalMarblesLaunched, Is.Zero);
                Assert.That(game.Snapshot.Blood, Is.EqualTo(80));
                Assert.That(game.Session.BiomassScrapBalance, Is.EqualTo(initial + 20));
                Assert.That(game.QuoteShot(0).Cost, Is.Zero);
                DebugLogConsole.ExecuteCommand("ball.spawn clotted 2");
                Assert.That(logs.Last(), Does.Contain("已提交"));
                yield return Until(() => logs.Any(s => s.Contains("ball.spawn] 已完成")), "two real PhysX spawns");
                Assert.That(game.Snapshot.OriginalMarblesLaunched, Is.Zero);
                Assert.That(game.Snapshot.Blood, Is.EqualTo(80));
                DebugLogConsole.ExecuteCommand("ball.clear");
                DebugLogConsole.ExecuteCommand("device.infinite false");
                DebugLogConsole.ExecuteCommand("blood.infinite false");
                yield return Until(() => game.Snapshot.ActiveMarbles == 0 && game.QuoteShot(0).Cost > 0, "clear");
                Assert.That(game.GetEntityCounts().Marbles, Is.Zero);
                DebugLogConsole.ExecuteCommand("day.restart");
                yield return Until(() => game.Day.Attempt == 2, "checkpoint restore");
                Assert.That(game.Snapshot.Score, Is.Zero);
                Assert.That(game.Snapshot.Blood, Is.EqualTo(game.Snapshot.BloodCapacity));
                DebugLogConsole.ExecuteCommand("day.set day3");
                yield return Until(() => game.Day.DayId == "day3" && !game.Day.LifecyclePending, "day change");
                Assert.That(store.TryLoad(game.Day.SequenceId, out var saved, out var error), Is.True, error);
                Assert.That(saved.dayId, Is.EqualTo("day3"));
                Assert.That(saved.clears, Is.Empty);
                Assert.That(logs.Any(s => s.Contains("执行失败")), Is.False, string.Join("\n", logs));
                console.HideLogWindow();
                yield return Until(() => !MarbleGameController.GameplayInputBlocked, "input restored");
                Assert.That(events.sendNavigationEvents, Is.True);
                Assert.That(game.Paused, Is.False);
                yield return SceneManager.UnloadSceneAsync(testScene);
                Assert.That(DebugLogManager.Instance, Is.SameAs(console));
                yield return LoadTestScene(c => c.ChapterSaveStoreOverride = store);
                var next = InTestScene<MarbleGameController>();
                yield return Until(() => next.IsReady, "second scene");
                localScene = next.PhysicsRoot.gameObject.scene;
                Assert.That(EventSystem.current, Is.SameAs(InTestScene<EventSystem>()));
                Assert.That(next.Day.DayId, Is.EqualTo("day3"));
                DebugLogConsole.ExecuteCommand("day.set day0");
                yield return Until(() => next.Day.DayId == "day0", "new command target");
                Assert.That(DebugLogManager.Instance, Is.SameAs(console));
            }
            finally
            {
                Application.logMessageReceived -= Record;
                if (console && console.IsLogWindowVisible) console.HideLogWindow();
                Time.timeScale = speed;
            }
        }
    }
}
