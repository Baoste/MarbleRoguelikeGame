using System;
using MarblesECS.Presentation;
using UnityEngine;

namespace MarblesECS.PhysX
{
    public sealed partial class MarbleGameController
    {
        private void UpdateDevicePresentation()
        {
            if (EnsureDevicePresentation()) devicePresentation.Sync();
        }

        internal GameObject GetDeviceModel(int id) => GetDeviceView(id)?.Root;

        internal DeviceViewHandle GetDeviceView(int id)
        {
            if (!EnsureDevicePresentation()) return null;
            devicePresentation.SyncModels();
            return devicePresentation.GetView(id);
        }

        private bool EnsureDevicePresentation()
        {
            if (!IsReady || bridge == null || !ShowDevicePresentation)
            {
                devicePresentation?.Dispose();
                devicePresentation = null;
                return false;
            }
            devicePresentation ??= new DevicePresentation(bridge, simulation.Context, isActiveAndEnabled);
            return true;
        }

        private void Update()
        {
            if (!IsReady) return;
            stains.BeginFrame(bridge, PlacementSurface, BloodStains);
            if (simulation.HasDayFlow && !RequiresRestart)
            {
                try { simulation.PumpDayLifecycle(); PublishBloodIfChanged(); }
                catch (Exception error) { StopAfterSimulationError(error); return; }
            }
            if (SimulationUpdating != null && !RequiresRestart)
            {
                try { SimulationUpdating(this); PublishBloodIfChanged(); }
                catch (Exception error) { StopAfterSimulationError(error); return; }
            }
            if (SelectedProductionTool != null && !CanUseProductionTools) CancelProductionTool();
            UpdateFireInput();
            if (Paused) return;
            if (!IsSimulationRunning) return;
            EnsureDevicePresentation();
            accumulator += Math.Min(Time.deltaTime, 0.25f);
            var steps = 0;
            while (accumulator >= step && steps < maxSteps)
            {
                accumulator -= step;
                steps++;
                try
                {
                    if (LaunchPoint == null) throw new InvalidOperationException("LaunchPoint在运行中被销毁。");
                    StepLauncher(step);
                    simulation.BeforePhysics(step, bridge, LaunchWorldPosition, LaunchPoint.rotation);
                    PublishBloodIfChanged();
                    Physics.SyncTransforms();
                    bridge.Simulate(step);
                    simulation.AfterPhysics(bridge);
                    PublishBloodIfChanged();
                }
                catch (Exception error)
                {
                    StopAfterSimulationError(error);
                    break;
                }
                if (!IsSimulationRunning)
                {
                    accumulator = 0;
                    break;
                }
            }
            // 超载时丢弃额外积欠时间，整局模拟一起放慢，不用巨大dt追赶导致穿透。
            if (accumulator >= step) accumulator %= step;
            FlushScores();
        }

        private void StopAfterSimulationError(Exception error)
        {
            simulation.AbortPhysicsStep();
            RequiresRestart = true;
            SetPaused(true);
            Debug.LogException(error, this);
        }

    }
}
