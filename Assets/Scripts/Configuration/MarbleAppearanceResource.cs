using System;
using UnityEngine;
using MarblesECS.PhysX;

namespace MarblesECS
{
    internal sealed class MarbleAppearanceResource
    {
        internal GameObject Prefab { get; }
        internal string LuaSource { get; }
        internal Material SurfaceMaterial { get; }

        internal MarbleAppearanceResource(GameObject prefab, string luaSource, Material surfaceMaterial = null)
        {
            Prefab = prefab;
            LuaSource = luaSource;
            SurfaceMaterial = surfaceMaterial;
        }

        internal static MarbleAppearanceResource Load(string typeId)
        {
            string folder = "Marbles/" + typeId;
            var manifest = ReadManifest(folder);
            if (manifest == null) return null;
            var metadata = ReadMetadata(folder, manifest);
            _ = metadata.String("name");
            _ = metadata.String("description");
            var prefab = DeviceResourceCatalog.ReadEntry<GameObject>(folder, manifest, "prefab", ".prefab");
            bool shellConfigured = prefab.TryGetComponent<MarbleShellView>(out var shell) && shell.IsConfigured;
            bool trailConfigured = prefab.TryGetComponent<MarbleTrailView>(out var trail) && trail.IsConfigured;
            bool surfaceOnly = manifest.Bool("surfaceOnly", false);
            Material material = surfaceOnly ? prefab.GetComponent<Renderer>()?.sharedMaterial : null;
            bool valid = surfaceOnly ? material != null && shell == null && trail == null
                : shellConfigured != trailConfigured && (shell == null || trail == null);
            if (!valid || prefab.GetComponentsInChildren<Collider>(true).Length != 0 ||
                prefab.GetComponentsInChildren<Rigidbody>(true).Length != 0)
                throw new ArgumentException($"{folder}: expected a renderer-only prefab with a shared surface, shell or trail.");
            var lua = DeviceResourceCatalog.ReadEntry<TextAsset>(folder, manifest, "lua", ".lua");
            return new MarbleAppearanceResource(prefab, lua.text, material);
        }

        internal static ConfigFields ReadManifest(string folder)
        {
            var asset = Resources.Load<TextAsset>(folder + "/manifest");
            if (!asset) return null;
            var manifest = ConfigJson.Read(asset.text, folder + "/manifest.json");
            if (manifest.Int("version") != 1) throw manifest.Error("version");
            return manifest;
        }

        internal static ConfigFields ReadMetadata(string folder, ConfigFields manifest)
        {
            // The base marble uses the machine's prefab and only needs gauge metadata.
            var file = manifest == null ? Resources.Load<TextAsset>(folder + "/metadata")
                : DeviceResourceCatalog.ReadEntry<TextAsset>(folder, manifest, "metadata", ".json");
            if (!file) throw new ArgumentException($"Missing metadata at Resources/{folder}/metadata.json.");
            return ConfigJson.Read(file.text, folder + "/" + file.name + ".json");
        }
    }
}
