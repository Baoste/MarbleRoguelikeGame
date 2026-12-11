using System;

namespace MarblesECS
{
    public sealed partial class MarbleSimulation
    {
        /// <summary>Restart the entire run, including wallet, score, inventory and placements.</summary>
        public void StartSession(IMarblePhysics physics, uint? randomSeed = null)
        {
            if (dayFlow != null || startingDay) throw new InvalidOperationException("The Day campaign owns this production session.");
            StartSessionCore(physics, randomSeed, ProductionFeature.All & ~ProductionFeature.Shop, ProductionSettings.Inventory, 0);
        }

        private void StartSessionCore(IMarblePhysics physics, uint? randomSeed, ProductionFeature features,
            ProductionSettings production, long startingCompanyScrip)
        {
            ThrowIfDisposed();
            if (context.Balance == null) throw new InvalidOperationException("Construct with GameBalance to start a campaign.");
            ResetRound(physics, randomSeed: randomSeed);
            context.OriginalMarbleSupply = Array.Empty<OriginalMarble>();
            CampaignStateUtility.ClearDevices(context);
            if (AttributeRuntime.Enabled(context))
            {
                context.Manager.GetBuffer<AttributeModifierData>(context.PlayerEntity).Clear();
                AttributeRuntime.Initialize(context, context.PlayerEntity);
            }
            context.Campaign = new CampaignData
            {
                Production = production,
                CompanyScripBalance = startingCompanyScrip,
                RepeatRounds = true,
                DisabledFeatures = ProductionFeature.All & ~features
            };
            context.Manager.GetBuffer<ShopOfferData>(context.RoundEntity).Clear();
            if (production.Supply == DeviceSupply.OwnedInventory && context.HasProductionFeature(ProductionFeature.DevicePlacement))
                foreach (var device in context.Balance.Devices)
                    for (int i = 0; i < device.StartingCount; i++)
                        CampaignStateUtility.CreateDevice(context, device, 0);
            var round = context.Round;
            round.Phase = (byte)RoundPhase.Build;
            context.Round = round;
            FillBlood();
        }

        public bool BeginRound()
        {
            if (!CanCampaignAct(RoundPhase.Build)) return false;
            var before = context.Round;
            long scrap = context.Player.BiomassScrapBalance;
            ResetRound(context.Physics, resetRandom: false);
            CampaignWalletSystem.Set(context, GameCurrency.BiomassScrap, scrap);
            var round = context.Round;
            round.TargetScore = before.TargetScore;
            context.Round = round;
            FillBlood();
            if (context.HasProductionFeature(ProductionFeature.DevicePlacement)) DeviceScriptSystem.RoundStart(context);
            dayFlow?.ObserveRound(before, context.Round, context.Campaign.TotalScore, stepped: false);
            return true;
        }

        public bool CashOut()
        {
            if (!CanCampaignAct(RoundPhase.Playing) || !CampaignStateUtility.CanCashOut(context)) return false;
            var before = context.Round;
            long previousTotalScore = context.Campaign.TotalScore;
            var player = context.Player;
            player.Blood = 0;
            context.Player = player;
            context.BeginDraining();
            var cashoutRound = context.Round; cashoutRound.CashoutRequested = true; context.Round = cashoutRound;
            if (!AttributeRuntime.Enabled(context)) context.RemoveAllMarbles();
            RoundFlowSystem.Execute(context);
            dayFlow?.ObserveRound(before, context.Round, previousTotalScore, stepped: false, cashout: true);
            return true;
        }

        private bool CanCampaignAct(RoundPhase phase)
        {
            ThrowIfDisposed();
            return started && !insidePhysicsStep && context.Balance != null && ProductionCommandsAvailable &&
                context.Round.Phase == (byte)phase;
        }

        private void FillBlood()
        {
            var player = context.Player;
            player.Blood = context.BloodCapacity;
            context.Player = player;
        }
    }
}
