using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MarblesECS.PhysX
{
    /// <summary>唯一固定步驱动：玩法前处理 → 本地 PhysX → 玩法后处理。</summary>
    [DisallowMultipleComponent]
    public sealed partial class MarbleGameController : MonoBehaviour
    {
        [HideInInspector] public MarbleTuning Tuning = new MarbleTuning();
        [Header("Gameplay")]
        [Min(0f)] public float StartingBlood = 100f;
        [Tooltip("独立模式长按的最高发射频率；战役使用 GameBalance.Marble.FireIntervalSeconds 的倒数。点按由 MaxFireIntervalSeconds 单独限速。")]
        [Min(0.01f)] public float BallsPerSecond = 6.666667f;
        public Transform LaunchPoint;
        [Tooltip("发射位置相对于 LaunchPoint 的局部 XYZ 偏移，跟随发射点的移动、旋转和缩放。")]
        public Vector3 LaunchOffset = Vector3.zero;
        [Tooltip("显示原始发射点到实际发射位置的连线、位置标记和发射方向。")]
        public bool ShowLaunchGizmos = true;
        [Tooltip("独立根对象；所有参与弹珠模拟的台面/区域/装置放在它下面。")]
        public Transform PhysicsRoot;
        [Tooltip("可留空，自动生成球。自定义时为直径1的球，根上唯一SphereCollider。")]
        public GameObject MarblePrefab;
        public PhysicMaterial MarbleMaterial;
        [Range(0.002f, 0.03f)] public float FixedStep = 1f / 60f;
        [Range(1, 16)] public int MaxStepsPerFrame = 4;
        public bool AutoStart = true;
        public bool AutoMoveLauncher = true;
        [Min(0f)] public float LauncherMoveHalfWidth = 5.2f;
        [Min(0f)] public float LauncherMoveSpeed = 2.5f;

        [Header("Device Placement")]
        [Min(0f)] public float GridSize = 0.5f;
        [Min(0f)] public float PlacementClearance = 0.15f;
        public bool ShowDevicePresentation = true;
        [Tooltip("固定钉等障碍物的根对象，检测其子对象的实际非 Trigger Collider。不要包含底板或运行时装置的父对象。")]
        public Transform[] PlacementObstacleRoots = Array.Empty<Transform>();

        public bool Paused { get; private set; }
        // Input capture by an overlay is independent of simulation time and pause ownership.
        public static bool GameplayInputBlocked { get; set; }
        private bool inputSuppressed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetInputCapture() => GameplayInputBlocked = false;
        public bool RequiresRestart { get; private set; }
        public bool IsReady => simulation != null && simulation.IsAlive;
        public GamblingWheelSnapshot GamblingWheel => !IsReady ? default : simulation.GamblingWheel;
        public MarbleSnapshot Snapshot => !IsReady ? default : simulation.Snapshot;
        public event Action<MarbleScoreEvent> Scored;
        public event Action<float> BloodChanged;

        private MarbleSimulation simulation;
        internal DeviceLuaScript DeviceScript(OwnedDeviceSnapshot device) => simulation.Context.DeviceScripts.Get(device.InstanceId, device.DefinitionId);
        private MarblePhysicsBridge bridge;
        private PhysicsScene localPhysics;
        private Scene localScene;
        private Scene originalScene;
        private PhysicMaterial ownedMaterial;
        private double accumulator;
        private bool externalFireHeld;
        private bool submittedFireHeld;
        private float step;
        private int maxSteps;
        private bool quitting;
        private float publishedBlood = float.NaN;
        private MarblesECS.Presentation.DevicePresentation devicePresentation;


        public void SetFireHeld(bool held)
        {
            externalFireHeld = held && !GameplayInputBlocked && !ProductionToolBlocksFiring;
            UpdateFireInput();
        }

        public void FireOnce() { if (simulation != null && !GameplayInputBlocked && !Paused && !ProductionToolBlocksFiring) simulation.FireOnce(); }
        public bool TryActivateDevice(int instanceId) => IsReady && !Paused && !ProductionToolCapturesInput &&
            simulation.TryActivateDevice(instanceId);
        public bool TryActivateDevice(Ray ray) => IsReady && !Paused && !ProductionToolCapturesInput && bridge != null &&
            bridge.TryPickDevice(ray, out int instanceId) && simulation.TryActivateDevice(instanceId);
        public string GetDeviceStatus(int instanceId) => IsReady ? simulation.GetDeviceStatus(instanceId) : string.Empty;
        public void SetFlow(float normalized) { simulation?.SetFlow(normalized); }
        public void EndFiring() { if (simulation != null && !Paused && !ProductionToolCapturesInput) simulation.EndFiring(); }



        public void SetPaused(bool paused)
        {
            if (!paused && RequiresRestart) return;
            if (paused) CancelProductionTool();
            Paused = paused;
            accumulator = 0;
            externalFireHeld = false;
            if (IsReady) simulation.ClearFireInput();
            submittedFireHeld = false;
        }

        public void RestartRound()
        {
            if (simulation == null || bridge == null || simulation.HasDayFlow) return;
            bridge.RestorePins();
            StartSimulationSession();
            ClearStains();
            BeginRoundWhenInventoryIsEmpty();
            PublishBloodIfChanged();
            externalFireHeld = submittedFireHeld = false;
            SyncLauncherTransform();
            accumulator = 0;
            RequiresRestart = false;
            Paused = false;
        }

        private void UpdateFireInput()
        {
            if (!IsReady)
                return;

            if (GameplayInputBlocked)
            {
                if (!inputSuppressed)
                {
                    CancelProductionTool();
                    externalFireHeld = submittedFireHeld = false;
                    simulation.ClearFireInput();
                    inputSuppressed = true;
                }
                return;
            }
            inputSuppressed = false;
            if (waitForToolFireRelease && !SpaceHeld()) waitForToolFireRelease = false;
            bool canFire = !Paused && !ProductionToolBlocksFiring &&
                simulation.ProductionCommandsAvailable && simulation.Snapshot.Phase == RoundPhase.Playing;
            bool held = canFire && (externalFireHeld || SpaceHeld());
            if (held == submittedFireHeld)
                return;

            simulation.SetFireHeld(held);
            submittedFireHeld = held;
        }


        private void FlushScores()
        {
            while (simulation != null && simulation.TryDequeueScore(out var score))
            {
                // 表现层异常不撤销已经提交的玩法结算。
                try { Scored?.Invoke(score); }
                catch (Exception error) { Debug.LogException(error, this); }
            }
        }


        private void PublishBloodIfChanged()
        {
            if (!IsReady) return;

            float blood = simulation.Context.Player.Blood;
            if (!float.IsNaN(publishedBlood) && Mathf.Approximately(publishedBlood, blood)) return;

            publishedBlood = blood;
            try { BloodChanged?.Invoke(blood); }
            catch (Exception error) { Debug.LogException(error, this); }
        }

        private void OnDisable()
        {
            stains.Dispose();
            simulation?.CancelMarbleRequest("控制器已停用。");
            CancelProductionTool();
            devicePresentation?.SetImpactFeedbackActive(false);
            SuspendFloatingText();
            accumulator = 0;
            externalFireHeld = false;
            submittedFireHeld = false;
            if (IsReady) simulation.ClearFireInput();
        }
        // private void OnApplicationPause(bool paused) { if (paused) SetPaused(true); }
        private void OnApplicationQuit() { quitting = true; Cleanup(); }
        private void OnDestroy() { UnregisterQuitHandler(); Cleanup(); }

    }
}
