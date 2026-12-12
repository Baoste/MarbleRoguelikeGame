using System;
using System.Collections.Generic;
using IngameDebugConsole;
using MarblesECS.PhysX;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Scripting;

[assembly: AlwaysLinkAssembly]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MarblesECS.Day.EditMode.Tests")]

namespace MarblesECS.DebugTools
{
    [DisallowMultipleComponent]
    internal sealed class DebugBootstrap : MonoBehaviour
    {
        private static DebugBootstrap instance;
        private static bool enabledForSession;
        private static bool configured;
        private static int sequence;
        private readonly List<Delegate> registered = new();
        private readonly List<Request> pending = new();
        private readonly HashSet<MarbleGameController> overrides = new();
        private MarbleGameController controller;
        private Scene submittedScene;
        private DebugLogManager console;
        private DebugConsoleInput input;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            SceneManager.sceneLoaded -= SceneLoaded;
            instance = null;
            sequence = 0;
            configured = false;
            enabledForSession = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void StartSession()
        {
            if (configured) return;
            configured = true;
            if (!DebugConfig.Enabled()) return;
            enabledForSession = true;
            SceneManager.sceneLoaded += SceneLoaded;
            EnsureInstance();
        }

        private static void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureInstance();
            if (instance) instance.overrides.RemoveWhere(game => !game);
        }

        private static void EnsureInstance()
        {
            if (!enabledForSession || instance) return;
            var manager = DebugLogManager.Instance;
            if (!manager)
            {
                var prefab = Resources.Load<DebugLogManager>("DebugTools/DebugConsole");
                if (!prefab) { Debug.LogError("控制台预制体缺失。"); return; }
                manager = Instantiate(prefab);
            }
            if (!manager.TryGetComponent<DebugBootstrap>(out _)) manager.gameObject.AddComponent<DebugBootstrap>();
        }

        private void OnEnable()
        {
            if (!enabledForSession || (instance && instance != this)) { enabled = false; return; }
            instance = this;
            console = GetComponent<DebugLogManager>();
            if (console && console.enabled) Register();
        }

        private void Register()
        {
            if (!TryGetComponent(out input)) input = gameObject.AddComponent<DebugConsoleInput>();
            input.enabled = true;
            GameCommands.Register();
            DayCommands.Register();
            BloodCommands.Register();
            BallCommands.Register();
            DeviceCommands.Register();
            EconomyCommands.Register();
            ECSCommands.Register();
        }

        internal static void Add(string name, string description, Delegate handler)
        {
            DebugLogConsole.AddCommand(name, description, handler);
            instance.registered.Add(handler);
        }

        private void OnDisable()
        {
            if (instance != this) return;
            Unregister();
            instance = null;
        }

        private void Unregister()
        {
            if (registered.Count == 0) return;
            if (console && console.IsLogWindowVisible) console.HideLogWindow();
            if (input) input.enabled = false;
            Detach();
            foreach (var handler in registered) DebugLogConsole.RemoveCommand(handler);
            registered.Clear();
            GameCommands.RestoreSpeed();
            // A console can be destroyed in a UI callback. Restore simulation options at its next boundary.
            foreach (var game in overrides)
                if (game) game.SimulationUpdating += RestoreOptions;
            overrides.Clear();
        }

        internal static void TrackOptions(MarbleGameController game) => instance.overrides.Add(game);

        private static void RestoreOptions(MarbleGameController game)
        {
            if (game.Day.LifecyclePending) return;
            game.SimulationUpdating -= RestoreOptions;
            game.TrySetFreeShots(false);
            game.TrySetUnlimitedDurability(false);
        }

        private void Update()
        {
            if (!console) { enabled = false; return; }
            if (!console.enabled) { Unregister(); return; }
            if (registered.Count == 0) Register();
            if (pending.Count > 0 && (!controller || !controller.isActiveAndEnabled || !controller.IsReady ||
                controller.RequiresRestart)) Detach();
        }

        private void Detach()
        {
            if (controller) controller.SimulationUpdating -= Process;
            controller = null;
            foreach (var item in pending)
            {
                item.Cancel?.Invoke();
                Debug.LogWarning($"{item.Label} 已取消，游戏实例已切换或停用。");
            }
            pending.Clear();
        }

        // Resolve at submission time. Local PhysX scenes and additive preview scenes can coexist.
        internal static MarbleGameController Current()
        {
            var scene = SceneManager.GetActiveScene();
            MarbleGameController found = null;
            MarbleGameController fallback = null;
            int candidates = 0;
            foreach (var game in FindObjectsByType<MarbleGameController>(FindObjectsSortMode.None))
            {
                if (!game.isActiveAndEnabled || !game.IsReady) continue;
                candidates++;
                fallback = game;
                if (game.gameObject.scene != scene) continue;
                if (found) { Debug.LogWarning("当前场景存在多个游戏控制器。"); return null; }
                found = game;
            }
            if (!found && candidates == 1) return fallback;
            if (!found) Debug.LogWarning("当前场景没有唯一且就绪的游戏控制器。");
            return found;
        }

        private sealed class Request
        {
            internal string Label;
            internal long Version;
            internal int Round;
            internal bool Started;
            internal Func<MarbleGameController, string> Execute;
            internal Action Cancel;
        }

        // A null result keeps an accepted asynchronous operation pending until the next safe update.
        internal static void Submit(string name, Func<MarbleGameController, string> execute, Action cancel = null)
        {
            var game = Current();
            if (!game) return;
            if (game.RequiresRestart) { Debug.LogWarning("模拟异常，请重新进入场景。"); return; }
            var owner = instance;
            var scene = SceneManager.GetActiveScene();
            if (owner.controller != game || owner.submittedScene != scene)
            {
                owner.Detach();
                owner.controller = game;
                owner.submittedScene = scene;
                game.SimulationUpdating += owner.Process;
            }
            var label = $"[#{++sequence} {name}]";
            owner.pending.Add(new Request { Label = label, Execute = execute, Cancel = cancel,
                Version = game.Day.Version, Round = game.Snapshot.RoundId });
            Debug.Log($"{label} 已提交。");
        }

        private void Process(MarbleGameController game)
        {
            if (submittedScene != SceneManager.GetActiveScene()) { Detach(); return; }
            for (int i = 0, count = pending.Count; i < count;)
            {
                var item = pending[i];
                try
                {
                    if (!item.Started && (item.Version != game.Day.Version || item.Round != game.Snapshot.RoundId))
                        throw new InvalidOperationException("日期阶段或回合已改变。");
                    item.Started = true;
                    string result = item.Execute(game);
                    if (result == null) { i++; continue; }
                    Debug.Log($"{item.Label} 已完成。{result}");
                }
                catch (Exception error)
                {
                    item.Cancel?.Invoke();
                    Debug.LogWarning($"{item.Label} 执行失败。{error.Message}");
                    if (error is not InvalidOperationException && error is not ArgumentException) Debug.LogException(error);
                }
                pending.RemoveAt(i);
                count--;
            }
            if (pending.Count == 0) Detach();
        }
    }
}
