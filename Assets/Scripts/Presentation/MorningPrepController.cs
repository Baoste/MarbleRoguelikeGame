using System;
using System.Collections.Generic;
using System.Linq;
using Cinemachine;
using MarblesECS.PhysX;
using TMPro;
using UnityEngine;

namespace MarblesECS.Presentation
{
    /// <summary>Projects the current Day's room objectives and hands off to the existing production controller.</summary>
    [DisallowMultipleComponent]
    public sealed class MorningPrepController : MonoBehaviour
    {
        [Serializable]
        internal struct Anchor
        {
            public string Id;
            public Transform Surface;
            public Transform Interaction;
        }

        private enum RoomInteraction { None, Note, Shop, Machine }

        [SerializeField] private MarbleGameController controller;
        [SerializeField] private RoomCameraMovement roomCamera;
        [SerializeField] private CinemachineVirtualCamera machineCamera;
        [SerializeField] private CinemachineBrain brain;
        [SerializeField] private Transform machineInteraction;
        [SerializeField] private GameObject shopTerminalPrefab;
        [SerializeField] private Transform shopTerminalAnchor;
        [SerializeField] private Transform shopInteraction;
        [SerializeField] private TMP_FontAsset font;
        [SerializeField] private Anchor[] roomAnchors;
        [SerializeField, Min(.01f)] private float fadeSeconds = .85f;
        [SerializeField, Min(.1f)] private float interactionRange = 7f;

        private readonly List<(MorningPrepDefinition definition, Transform paper, Transform interaction)> notes =
            new List<(MorningPrepDefinition definition, Transform paper, Transform interaction)>();
        private GameObject shopTerminal;
        private MorningPrepView view;
        private MorningPrepDefinition reading;
        private long wakeVersion = -1;
        private int authoredRoomPriority, authoredMachinePriority, roomPriority;
        private bool enteringMachine;

        internal bool IsReading => reading != null;
        internal float FadeAlpha => view != null ? view.FadeAlpha : 1;
        internal bool CanUseMachine => controller && CanUseMachineFrom(controller.Day);

        private void PrepareView(DayPhase phase)
        {
            if (view != null) return;
            if (!roomCamera || !machineCamera || !brain || !machineInteraction || !font)
                throw new InvalidOperationException("Morning Prep needs both cameras, their Cinemachine Brain, a machine interaction point and a font.");
            var free = roomCamera.GetComponent<CinemachineVirtualCamera>();
            authoredRoomPriority = free.Priority;
            authoredMachinePriority = machineCamera.Priority;
            roomPriority = Mathf.Max(authoredRoomPriority, authoredMachinePriority) + 1;
            free.Priority = roomPriority;
            view = new MorningPrepView(transform, font);
            if (phase != DayPhase.WakeUp) view.Fade(0);
        }

        private void Update()
        {
            if (!controller || !controller.IsReady) return;
            var day = controller.Day;
            if (day.Status == DayCampaignStatus.NotStarted) return;
            PrepareView(day.Phase);

            if (day.Status == DayCampaignStatus.Active && day.Phase == DayPhase.WakeUp &&
                !controller.CurrentDayDefinition.SkipMorningPrep)
                UpdateWakeUp(day);
            else
                UpdateAfterWakeUp(day);

#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.E) || ((IsReading || day.ShopOpen) && Input.GetKeyDown(KeyCode.Escape))) TryInteract();
#endif
        }

        private void UpdateWakeUp(DayProgressSnapshot day)
        {
            if (wakeVersion != day.Version) BeginWakeUp(day);
            if (enteringMachine)
            {
                if (CameraReady(machineCamera) && !day.LifecyclePending)
                    controller.TryCompleteWakeUp(day.Version, out _);
                return;
            }
            if (!day.LifecyclePending && CameraReady(roomCamera.Camera))
                view.Fade(Mathf.MoveTowards(view.FadeAlpha, 0, Time.unscaledDeltaTime / Mathf.Max(.01f, fadeSeconds)));

            roomCamera.CanMove = view.FadeAlpha == 0 && !IsReading && !day.ShopOpen && !day.LifecyclePending;
            if (!roomCamera.CanMove) { view.ShowPrompt(null); return; }
            view.ShowPrompt(FindNearbyInteraction(day, out _) switch
            {
                RoomInteraction.Note => "E  Read note",
                RoomInteraction.Shop => controller.UsesPermissionCatalog ? "E  装置目录与背包" : "E  装置选择与商店",
                RoomInteraction.Machine => "E  Use marble machine",
                _ => NeedsLoadoutBriefing(day) ? "晨间准备 · 请先阅读桌上的原料与指标" : day.MorningPrepRemaining > 0
                    ? "Morning Prep   ·   Read the note by the machine"
                    : !controller.LoadoutConfirmed ? "晨间准备 · 请前往终端确认背包" : "Morning Prep   ·   Go to the marble machine"
            });
        }

        private void BeginWakeUp(DayProgressSnapshot day)
        {
            ClearNotes();
            reading = null;
            enteringMachine = false;
            wakeVersion = day.Version;
            roomCamera.ResetWakePose();
            machineCamera.Priority = authoredMachinePriority;
            view.Fade(1);
            view.ShowNote(null);
            ShowShopTerminal(controller.CurrentDayDefinition.DailyLoadout != null);
            foreach (var objective in controller.CurrentDayDefinition.MorningPrep)
            {
                var anchor = FindAnchor(objective.AnchorId);
                if (objective.Interaction == MorningPrepInteraction.ReadNote)
                {
                    var paper = view.PlaceNote(anchor.Surface, NoteText(objective));
                    notes.Add((objective, paper, anchor.Interaction ? anchor.Interaction : paper));
                }
            }
        }

        private Anchor FindAnchor(string id)
        {
            if (roomAnchors != null)
                foreach (var anchor in roomAnchors)
                    if (anchor.Id == id && anchor.Surface) return anchor;
            throw new InvalidOperationException($"Morning Prep anchor '{id}' is missing from the scene.");
        }

        private void UpdateAfterWakeUp(DayProgressSnapshot day)
        {
            roomCamera.CanMove = false;
            if (machineCamera.Priority <= roomPriority) machineCamera.Priority = roomPriority + 1;
            if (wakeVersion != -1)
            {
                wakeVersion = -1;
                ClearNotes();
                reading = null;
                view.ShowNote(null);
                view.Fade(0);
            }
            if (day.Status == DayCampaignStatus.Completed)
            {
                ShowShopTerminal(false);
                view.ShowPrompt(day.ChapterTwoUnlocked ? "第一章完成 · 正式员工 · 第二大关入口已开放" : "Day complete");
                return;
            }
            if (controller.ChapterProgressSaveError != null)
                view.ShowPrompt("章节进度保存失败   E  重试保存");
            else if (day.Phase == DayPhase.DaySettlement)
            {
                var session = controller.Session;
                view.ShowPrompt(day.LifecyclePending ? null : day.IsFormalEmployee ? "正式员工考核通过   E  休息"
                    : controller.CurrentDayDefinition.DailyLoadout != null
                    ? $"生产达标 · 公司工票 +{session.LastCompanyScripReward}（余额 {session.CompanyScripBalance}）   E  休息"
                    : "E  Continue to rest");
            }
            else if (day.Phase == DayPhase.Rest)
                view.ShowPrompt(day.LifecyclePending ? null : "E  Finish rest");
            else
            {
                view.ShowPrompt(null);
                if (controller.ProductionCommandsAvailable && !controller.HasProductionFeature(ProductionFeature.DevicePlacement) &&
                    controller.Session.Phase == RoundPhase.Build) controller.BeginRound();
            }
        }

        internal bool TryInteract()
        {
            if (view == null || !controller.IsReady || controller.RequiresRestart) return false;
            var day = controller.Day;
            if (day.ShopOpen) return controller.TryCloseShop(day.Version);
            if (controller.ChapterProgressSaveError != null)
                return controller.TryRetryChapterProgressSave(day.Version, out _);
            if (day.Status != DayCampaignStatus.Active || day.LifecyclePending) return false;
            if (day.Phase == DayPhase.DaySettlement) return controller.TryCompleteDaySettlement(day.Version, out _);
            if (day.Phase == DayPhase.Rest) return controller.TryCompleteRest(day.Version, out _);
            if (day.Phase != DayPhase.WakeUp || day.Version != wakeVersion || view.FadeAlpha > 0 || enteringMachine) return false;

            if (reading != null)
            {
                if (!controller.TryCompleteMorningPrep(reading.ObjectiveId, day.Version) &&
                    !controller.IsMorningPrepComplete(reading.ObjectiveId)) return false;
                reading = null;
                view.ShowNote(null);
                return true;
            }
            switch (FindNearbyInteraction(day, out var objective))
            {
                case RoomInteraction.Note:
                    reading = objective;
                    var definition = controller.CurrentDayDefinition;
                    int supplyRows = HasSupplyBriefing(definition) ? Math.Max(1, definition.MaterialBatches.Count) : 0;
                    view.ShowNote(NoteText(objective), supplyRows);
                    break;
                case RoomInteraction.Shop:
                    if (!controller.TryOpenShop(day.Version)) return false;
                    break;
                case RoomInteraction.Machine:
                    enteringMachine = true;
                    machineCamera.Priority = roomPriority + 1;
                    break;
                default:
                    return false;
            }

            roomCamera.CanMove = false;
            view.ShowPrompt(null);
            return true;
        }

        private bool CanUseMachineFrom(DayProgressSnapshot day) =>
            day.Status == DayCampaignStatus.Active && day.Phase == DayPhase.WakeUp && day.Version == wakeVersion &&
            day.MorningPrepRemaining == 0 && controller.LoadoutConfirmed && !day.ShopOpen &&
            !day.LifecyclePending && !enteringMachine && !IsReading &&
            FadeAlpha == 0 && HorizontalDistanceSquared(machineInteraction.position) <= interactionRange * interactionRange;

        private RoomInteraction FindNearbyInteraction(DayProgressSnapshot day, out MorningPrepDefinition objective)
        {
            objective = null;
            var nearest = RoomInteraction.None;
            float shortest = interactionRange * interactionRange;
            if (CanUseMachineFrom(day))
            {
                nearest = RoomInteraction.Machine;
                shortest = HorizontalDistanceSquared(machineInteraction.position);
            }
            if (shopTerminal && shopTerminal.activeInHierarchy && shopInteraction && !NeedsLoadoutBriefing(day))
            {
                float distance = HorizontalDistanceSquared(shopInteraction.position);
                if (distance <= shortest)
                {
                    nearest = RoomInteraction.Shop;
                    shortest = distance;
                }
            }

            foreach (var note in notes)
            {
                float distance = HorizontalDistanceSquared(note.interaction.position);
                if (distance > shortest || controller.IsMorningPrepComplete(note.definition.ObjectiveId)) continue;
                nearest = RoomInteraction.Note;
                objective = note.definition;
                shortest = distance;
            }
            return nearest;
        }

        private bool NeedsLoadoutBriefing(DayProgressSnapshot day) =>
            controller.CurrentDayDefinition.RequireMorningPrepBeforeLoadout && day.MorningPrepRemaining > 0;

        private string NoteText(MorningPrepDefinition note)
        {
            var day = controller.CurrentDayDefinition;
            if (!HasSupplyBriefing(day)) return note.Text;
            var supplyByType = day.MarbleSupply.GroupBy(entry => entry.TypeId);
            if (day.MaterialBatches.Count == 0)
            {
                var supply = supplyByType.Select(group => $"{MarbleTypeName(group.Key)} {group.Sum(entry => entry.Count)} 颗");
                return $"{string.Join("、", supply)}。\n今日产值指标 {day.TargetScore} 分。\n\n{note.Text}";
            }

            var lines = new List<string>
            {
                note.Text,
                $"产值目标 {day.TargetScore} 分 · 最多携带 {day.DailyLoadout.MaxLoadoutTypeCount} 种已解锁装置",
                string.Empty
            };
            for (int i = 0; i < day.MaterialBatches.Count; i++)
            {
                var batch = day.MaterialBatches[i];
                var counts = supplyByType.Select(group =>
                    $"{MarbleTypeName(group.Key)} {batch.Entries.Where(entry => entry.TypeId == group.Key).Sum(entry => entry.Count)}");
                lines.Add($"第 {i + 1} 批（{batch.Count} 颗）  {string.Join(" / ", counts)}");
            }
            int hardened = day.MaterialBatches.Last().Entries.Where(entry => entry.TypeId == "hardened").Sum(entry => entry.Count);
            if (hardened > 0) lines.Add($"\n末批含 {hardened} 颗硬化珠，请预留破凝耐久。");
            return string.Join("\n", lines);
        }

        private static string MarbleTypeName(string typeId) => typeId switch
        {
            "normal" => "普通珠",
            "clotted" => "凝血珠",
            "slipstream" => "滑流珠",
            "hardened" => "硬化珠",
            _ => typeId
        };

        private static bool HasSupplyBriefing(DayDefinition day) =>
            day.MarbleSupply.Count > 0 || day.Production.UsesTrainingStock || day.RequireMorningPrepBeforeLoadout;

        private void ShowShopTerminal(bool visible)
        {
            if (visible)
            {
                if (!shopTerminal && shopTerminalPrefab && shopTerminalAnchor)
                    shopTerminal = Instantiate(shopTerminalPrefab, shopTerminalAnchor, false);
            }
            else if (shopTerminal)
            {
                shopTerminal.SetActive(false);
                Destroy(shopTerminal);
                shopTerminal = null;
            }
        }

        private float HorizontalDistanceSquared(Vector3 position)
        {
            var offset = position - roomCamera.transform.position;
            return offset.x * offset.x + offset.z * offset.z;
        }

        private bool CameraReady(CinemachineVirtualCamera camera) => brain.ActiveVirtualCamera == camera && !brain.IsBlending;

        private void ClearNotes()
        {
            foreach (var item in notes)
            {
                item.paper.gameObject.SetActive(false);
                Destroy(item.paper.gameObject);
            }
            notes.Clear();
        }

        private void OnDisable()
        {
            ClearNotes();
            ShowShopTerminal(false);
            if (view == null) return;
            view.Dispose();
            view = null;
            wakeVersion = -1;
            reading = null;
            if (roomCamera)
            {
                roomCamera.CanMove = false;
                var camera = roomCamera.GetComponent<CinemachineVirtualCamera>();
                if (camera) camera.Priority = authoredRoomPriority;
            }
            if (machineCamera) machineCamera.Priority = authoredMachinePriority;
        }
    }
}
