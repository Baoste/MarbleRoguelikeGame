using System;
using System.Collections.Generic;
using System.Linq;

namespace MarblesECS
{
    public sealed partial class MarbleSimulation
    {
        internal IReadOnlyList<ProductionToolDefinition> ProductionTools =>
            dayFlow?.ProductionTools ?? Array.Empty<ProductionToolDefinition>();

        internal bool IsProductionToolUnlocked(string toolId) => dayFlow?.IsProductionToolUnlocked(toolId) == true;

        internal bool TryBuyProductionTool(long version, string toolId, out string error)
        {
            ThrowIfDisposed();
            if (!CanChangeShop) { error = "晨间终端尚未就绪。"; return false; }
            return dayFlow.TryBuyProductionTool(version, toolId, out error);
        }

        internal bool ProductionToolCommandsAvailable => IsAlive && started && !insidePhysicsStep &&
            dayFlow != null && ProductionCommandsAvailable && context.HasProductionFeature(ProductionFeature.DevicePlacement) &&
            ((RoundPhase)context.Round.Phase == RoundPhase.Build || context.IsRunning);

        internal ProductionToolDefinition GetUsableProductionTool(string toolId) =>
            ProductionToolCommandsAvailable && IsProductionToolUnlocked(toolId)
                ? ProductionTools.FirstOrDefault(item => item.ToolId == toolId) : null;

        internal ProductionToolPreview PreviewProductionTool(string toolId, int instanceId)
        {
            var tool = GetUsableProductionTool(toolId);
            return tool == null ? default : ProductionToolSystem.Preview(context, tool, instanceId);
        }

        internal bool TryUseProductionTool(string toolId, int instanceId, out ProductionToolPreview preview)
        {
            preview = default;
            var tool = GetUsableProductionTool(toolId);
            return tool != null && ProductionToolSystem.TryApply(context, tool, instanceId, out preview);
        }
    }
}
