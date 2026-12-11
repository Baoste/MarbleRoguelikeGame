using UnityEngine;

namespace MarblesECS.PhysX
{
    [DisallowMultipleComponent]
    internal sealed class MarbleShellView : MonoBehaviour
    {
        [SerializeField] private Renderer surface;
        [SerializeField] private Transform[] shards;
        [SerializeField] private bool showWithoutShell;
        private static readonly int CrackStage = Shader.PropertyToID("_CrackStage");
        private static readonly int Flash = Shader.PropertyToID("_HitFlash");
        private DeviceLuaScript script;
        private MaterialPropertyBlock properties;
        private float crackStage, flashDuration, flashRemaining, burstDuration, burstRemaining;

        internal bool IsConfigured => surface != null && surface.sharedMaterial != null && shards != null &&
            System.Array.TrueForAll(shards, shard => shard != null);

        internal void Show(MarbleShell shell, string luaSource)
        {
            Clear();
            gameObject.SetActive(true);
            surface.enabled = showWithoutShell || shell.RemainingPoints > 0;
            if (!string.IsNullOrWhiteSpace(luaSource))
            {
                try { script = new DeviceLuaScript(luaSource, shell.TypeId); }
                catch (DeviceLuaException error) { Debug.LogWarning(error.Message); }
                SetStage(Invoke("OnSpawn", shell, shell.RemainingPoints).first);
            }
            UpdateMaterial();
        }

        internal void Change(MarbleShell shell, int previous)
        {
            surface.enabled = showWithoutShell || shell.RemainingPoints > 0;
            var (stage, flashSeconds) = Invoke("OnShellChanged", shell, previous);
            SetStage(stage);
            flashDuration = flashRemaining = Mathf.Max(0, flashSeconds ?? 0);
            UpdateMaterial();

            if (previous > 0 && shell.RemainingPoints == 0)
            {
                float seconds = Invoke("OnShellBroken", shell, previous).first ?? 0;
                if (seconds > 0)
                {
                    burstDuration = burstRemaining = seconds;
                    UpdateShards(0);
                    foreach (var shard in shards) shard.gameObject.SetActive(true);
                }
            }
        }

        private (float? first, float? second) Invoke(string callback, MarbleShell shell, int previous)
        {
            if (script == null) return default;
            try
            {
                Vector3 position = transform.position;
                return script.InvokeNumbers(callback, shell.TypeId, position.x, position.y, position.z,
                    shell.InitialPoints, previous, shell.RemainingPoints);
            }
            catch (DeviceLuaException error)
            {
                Debug.LogWarning(error.Message);
                ReleaseScript();
                return default;
            }
        }

        private void SetStage(float? stage)
        {
            if (stage.HasValue) crackStage = Mathf.Clamp(stage.Value, 0, 3);
        }

        private void UpdateMaterial()
        {
            properties ??= new MaterialPropertyBlock();
            surface.GetPropertyBlock(properties);
            properties.SetFloat(CrackStage, crackStage);
            properties.SetFloat(Flash, flashDuration > 0 ? flashRemaining / flashDuration : 0);
            surface.SetPropertyBlock(properties);
        }

        private void Update()
        {
            if (flashRemaining > 0)
            {
                flashRemaining = Mathf.Max(0, flashRemaining - Time.deltaTime);
                UpdateMaterial();
            }
            if (burstRemaining <= 0) return;
            burstRemaining -= Time.deltaTime;
            if (burstRemaining <= 0)
                foreach (var shard in shards) shard.gameObject.SetActive(false);
            else UpdateShards(1 - burstRemaining / burstDuration);
        }

        private void UpdateShards(float progress)
        {
            foreach (var shard in shards)
            {
                // Each authored shard faces out along its own local z axis.
                shard.localPosition = shard.localRotation * Vector3.forward * (.47f + progress * 1.05f);
            }
        }

        internal void Clear()
        {
            crackStage = flashDuration = flashRemaining = burstDuration = burstRemaining = 0;
            surface.enabled = false;
            surface.SetPropertyBlock(null);
            foreach (var shard in shards) shard.gameObject.SetActive(false);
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
