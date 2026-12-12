using IngameDebugConsole;
using MarblesECS.PhysX;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MarblesECS.DebugTools
{
    [DisallowMultipleComponent, DefaultExecutionOrder(-1500)]
    internal sealed class DebugConsoleInput : MonoBehaviour
    {
        private DebugLogManager console;
        private Image blocker;
        private EventSystem captured;
        private bool navigation;
        private int hiddenFrame = -1;

        private void Awake()
        {
            console = GetComponent<DebugLogManager>();
            // The plugin window is resizable. Consume clicks outside it on the same overlay canvas.
            var surface = new GameObject("Input Blocker", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)surface.transform;
            rect.SetParent(transform, false);
            rect.SetAsFirstSibling();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            blocker = surface.GetComponent<Image>();
            blocker.color = Color.clear;
            blocker.enabled = false;
        }

        private void OnEnable()
        {
            console.OnLogWindowShown += Capture;
            console.OnLogWindowHidden += Hidden;
            if (console.IsLogWindowVisible) Capture();
        }

        private void Capture()
        {
            hiddenFrame = -1;
            blocker.enabled = MarbleGameController.GameplayInputBlocked = true;
            BindEvents();
        }

        private void BindEvents()
        {
            if (captured == EventSystem.current) return;
            if (captured) captured.sendNavigationEvents = navigation;
            captured = EventSystem.current;
            if (!captured) return;
            navigation = captured.sendNavigationEvents;
            captured.sendNavigationEvents = false;
            if (!captured.alreadySelecting) captured.SetSelectedGameObject(null);
        }

        private void Hidden()
        {
            if (blocker.enabled) hiddenFrame = Time.frameCount;
        }

        private void Update()
        {
            if (!console || !console.enabled) { enabled = false; return; }
            if (Input.GetKeyDown(KeyCode.F1))
            {
                if (console.IsLogWindowVisible) console.HideLogWindow();
                else console.ShowLogWindow();
            }
            if (!blocker.enabled) return;
            BindEvents();
            // A close click, a held direction or Space typed into the command must not reach gameplay.
            if (hiddenFrame >= 0 && Time.frameCount > hiddenFrame && !Input.anyKey) Release();
        }

        private void Release()
        {
            hiddenFrame = -1;
            if (captured) captured.sendNavigationEvents = navigation;
            captured = null;
            if (blocker) blocker.enabled = false;
            MarbleGameController.GameplayInputBlocked = false;
        }

        private void OnDisable()
        {
            if (console)
            {
                console.OnLogWindowShown -= Capture;
                console.OnLogWindowHidden -= Hidden;
            }
            Release();
        }
    }
}
