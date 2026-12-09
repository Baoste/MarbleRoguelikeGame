using UnityEngine;

namespace MarblesECS.PhysX
{
    [DisallowMultipleComponent]
    internal sealed class MarbleTrailView : MonoBehaviour
    {
        [SerializeField] private Renderer highlight;
        [SerializeField] private TrailRenderer trail;
        private DeviceLuaScript script;
        private Rigidbody body;
        private string typeId;
        private float defaultTime, minimumSpeed, responseRemaining, widthPerDiameter;

        internal bool IsConfigured => highlight != null && highlight.sharedMaterial != null &&
            trail != null && trail.sharedMaterial != null && !trail.autodestruct;

        private void Awake() => widthPerDiameter = trail.widthMultiplier;

        internal void Show(string id, string luaSource)
        {
            Clear();
            gameObject.SetActive(true);
            body = GetComponentInParent<Rigidbody>();
            typeId = id;
            if (string.IsNullOrWhiteSpace(luaSource)) return;
            try { script = new DeviceLuaScript(luaSource, id); }
            catch (DeviceLuaException error) { Debug.LogWarning(error.Message); }
            var (seconds, speed) = Invoke("OnSpawn", id);
            defaultTime = trail.time = Mathf.Clamp(seconds ?? 0, 0, 1);
            minimumSpeed = Mathf.Max(0, speed ?? 0);
            UpdateTrail();
        }

        internal void ChangePassiveBounce(float seconds)
        {
            if (seconds <= 0)
            {
                responseRemaining = 0;
                trail.time = defaultTime;
                return;
            }
            var (shortTime, holdTime) = Invoke("OnPassiveBounceChanged", typeId, seconds);
            responseRemaining = Mathf.Clamp(holdTime ?? 0, 0, seconds);
            trail.time = responseRemaining > 0 ? Mathf.Clamp(shortTime ?? defaultTime, 0, defaultTime) : defaultTime;
        }

        private (float? first, float? second) Invoke(string callback, params object[] args)
        {
            if (script == null) return default;
            try { return script.InvokeNumbers(callback, args); }
            catch (DeviceLuaException error)
            {
                Debug.LogWarning(error.Message);
                ReleaseScript();
                return default;
            }
        }

        private void LateUpdate()
        {
            if (responseRemaining > 0)
            {
                responseRemaining -= Time.deltaTime;
                if (responseRemaining <= 0) trail.time = defaultTime;
            }
            UpdateTrail();
        }

        private void UpdateTrail()
        {
            trail.widthMultiplier = widthPerDiameter * transform.lossyScale.x;
            trail.emitting = trail.time > 0 && body != null && !body.isKinematic &&
                body.velocity.sqrMagnitude > minimumSpeed * minimumSpeed;
        }

        internal void Clear()
        {
            trail.emitting = false;
            trail.Clear();
            trail.time = defaultTime = minimumSpeed = responseRemaining = 0;
            body = null;
            typeId = null;
            ReleaseScript();
            gameObject.SetActive(false);
        }

        private void ReleaseScript()
        {
            script?.Dispose();
            script = null;
        }

        private void OnDestroy() => ReleaseScript();
    }
}
