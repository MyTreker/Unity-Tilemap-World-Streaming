using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;

namespace WorldStreaming.Editor
{
    public static class AddressableWorldGroups
    {
        public static void Register(string world, Dictionary<string, string> addresses, string catalogPath)
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (!settings)
            {
                settings = AddressableAssetSettings.Create("Assets/AddressableAssetsData", "AddressableAssetSettings", true, true);
                AddressableAssetSettingsDefaultObject.Settings = settings;
            }
            settings.BuildAddressablesWithPlayerBuild = AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer;
            settings.RemoteCatalogBuildPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteBuildPath);
            settings.RemoteCatalogLoadPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteLoadPath);

            var catalog = GetGroup(settings, world + " - Catalog", false);
            var tiles = GetGroup(settings, world + " - Tiles", true);
            var props = GetGroup(settings, world + " - Decorations", true);
            var shared = GetGroup(settings, world + " - Shared art", false);
            var rendering = GetGroup(settings, "World Streaming - Package rendering", false);
            var wanted = new HashSet<string>();
            foreach (var (path, address) in addresses)
            {
                var group = path == catalogPath ? catalog : address.Contains("/tiles/") ? tiles : props;
                RegisterEntry(settings, group, path, address, wanted);
            }

            // Put shared source assets in their own bundle to avoid copying the same tiles,
            // sprites and animation assets into many chunk bundles.
            foreach (string dependency in AssetDatabase.GetDependencies(addresses.Keys.ToArray(), true))
            {
                bool packageRendering = dependency.StartsWith("Packages/") &&
                    (dependency.EndsWith(".mat") || dependency.EndsWith(".shader") || dependency.EndsWith(".shadergraph"));
                if ((!dependency.StartsWith("Assets/") && !packageRendering) || addresses.ContainsKey(dependency) ||
                    AssetDatabase.IsValidFolder(dependency) || dependency.EndsWith(".cs"))
                    continue;
                var guid = AssetDatabase.AssetPathToGUID(dependency);
                var existing = settings.FindAssetEntry(guid);
                var group = packageRendering ? rendering : shared;
                if (existing != null && existing.parentGroup != group)
                {
                    wanted.Add(guid);
                    continue;
                }
                string address = packageRendering ? $"world/rendering/{guid}" : $"world/{world}/shared/{guid}";
                RegisterEntry(settings, group, dependency, address, wanted);
            }

            foreach (var group in new[] { catalog, tiles, props, shared })
            {
                foreach (var entry in group.entries.ToArray())
                {
                    if (!wanted.Contains(entry.guid))
                        settings.RemoveAssetEntry(entry.guid, false);
                }
            }

            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
        }

        static void RegisterEntry(AddressableAssetSettings settings, AddressableAssetGroup group, string path,
            string address, HashSet<string> wanted)
        {
            string guid = AssetDatabase.AssetPathToGUID(path);
            var entry = settings.CreateOrMoveEntry(guid, group, false, false);
            entry.SetAddress(address, false);
            wanted.Add(guid);
            EditorUtility.SetDirty(group);
        }

        static AddressableAssetGroup GetGroup(AddressableAssetSettings settings, string name, bool separate)
        {
            var group = settings.FindGroup(name);
            if (!group)
                group = settings.CreateGroup(name, false, false, false, null,
                typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
            var schema = group.GetSchema<BundledAssetGroupSchema>();
            schema.BuildPath.SetVariableByName(settings, AddressableAssetSettings.kLocalBuildPath);
            schema.LoadPath.SetVariableByName(settings, AddressableAssetSettings.kLocalLoadPath);
            schema.BundleMode = separate ? BundledAssetGroupSchema.BundlePackingMode.PackSeparately
                : BundledAssetGroupSchema.BundlePackingMode.PackTogether;
            EditorUtility.SetDirty(schema);
            return group;
        }
    }
}
