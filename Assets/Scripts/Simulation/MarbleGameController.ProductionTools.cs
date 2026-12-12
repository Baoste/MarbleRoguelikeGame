using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarblesECS.PhysX
{
    public sealed partial class MarbleGameController
    {
        private int productionToolInputFrame = -1;
        private bool waitForToolFireRelease;

        internal ProductionToolDefinition SelectedProductionTool { get; private set; }
        internal bool ProductionToolCapturesInput => SelectedProductionTool != null || productionToolInputFrame == Time.frameCount;
        private bool ProductionToolBlocksFiring => ProductionToolCapturesInput || (waitForToolFireRelease && SpaceHeld());
        internal bool CanUseProductionTools => !GameplayInputBlocked && isActiveAndEnabled && IsReady && !Paused && !RequiresRestart &&
            simulation.ProductionToolCommandsAvailable;

        internal IReadOnlyList<ProductionToolDefinition> ProductionTools =>
            IsReady ? simulation.ProductionTools : Array.Empty<ProductionToolDefinition>();

        internal bool IsProductionToolUnlocked(string toolId) => IsReady && simulation.IsProductionToolUnlocked(toolId);

        internal bool TryBuyProductionTool(long version, string toolId, out string error)
        {
            if (!DayCommandsReady(out error)) return false;
            return simulation.TryBuyProductionTool(version, toolId, out error);
        }

        internal bool TrySelectProductionTool(string toolId)
        {
            if (!CanUseProductionTools) return false;
            var tool = simulation.GetUsableProductionTool(toolId);
            if (tool == null) return false;
            SelectedProductionTool = tool;
            ConsumeProductionToolInput();
            return true;
        }

        internal ProductionToolPreview PreviewProductionTool(int instanceId) =>
            SelectedProductionTool != null && CanUseProductionTools
                ? simulation.PreviewProductionTool(SelectedProductionTool.ToolId, instanceId) : default;

        internal bool TryUseProductionTool(int instanceId, out ProductionToolPreview preview)
        {
            preview = default;
            if (SelectedProductionTool == null || !CanUseProductionTools ||
                !simulation.TryUseProductionTool(SelectedProductionTool.ToolId, instanceId, out preview)) return false;
            CancelProductionTool();
            return true;
        }

        internal void CancelProductionTool()
        {
            if (SelectedProductionTool == null) return;
            SelectedProductionTool = null;
            ConsumeProductionToolInput();
        }

        private void ConsumeProductionToolInput()
        {
            // Keep the finishing click exclusive for the rest of this frame and require a fresh Space press.
            productionToolInputFrame = Time.frameCount;
            waitForToolFireRelease = SpaceHeld();
            externalFireHeld = submittedFireHeld = false;
            if (IsReady) simulation.ClearFireInput();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) CancelProductionTool();
        }
    }
}
