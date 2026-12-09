using System;
using UnityEngine;
using MarblesECS.PhysX;

namespace MarblesECS
{
    internal sealed class MarbleAppearanceResource
    {
        internal GameObject Prefab { get; }
        internal string LuaSource { get; }

        internal MarbleAppearanceResource(GameObject prefab, string luaSource)
        {
            Prefab = prefab;
            LuaSource = luaSource;
        }

        internal static MarbleAppearanceResource Load(string typeId)
        {
            string folder = "Marbles/" + typeId;
            var asset = Resources.Load<TextAsset>(folder + "/manifest");
            if (asset == null) return null;
            var manifest = ConfigJson.Read(asset.text, folder + "/manifest.json");
            if (manifest.Int("version") != 1) throw manifest.Error("version");
            var metadataFile = DeviceResourceCatalog.ReadEntry<TextAsset>(folder, manifest, "metadata", ".json");
            var metadata = ConfigJson.Read(metadataFile.text, folder + "/" + manifest.String("metadata"));
            _ = metadata.String("name");
            _ = metadata.String("description");
            var prefab = DeviceResourceCatalog.ReadEntry<GameObject>(folder, manifest, "prefab", ".prefab");
            bool shellConfigured = prefab.TryGetComponent<MarbleShellView>(out var shell) && shell.IsConfigured;
            bool trailConfigured = prefab.TryGetComponent<MarbleTrailView>(out var trail) && trail.IsConfigured;
            if (shellConfigured == trailConfigured || (shell != null && trail != null) ||
                prefab.GetComponentsInChildren<Collider>(true).Length != 0 ||
                prefab.GetComponentsInChildren<Rigidbody>(true).Length != 0)
                throw new ArgumentException($"{folder}: expected a renderer-only prefab with a configured shell or trail.");
            var lua = DeviceResourceCatalog.ReadEntry<TextAsset>(folder, manifest, "lua", ".lua");
            return new MarbleAppearanceResource(prefab, lua.text);
        }
    }
}
