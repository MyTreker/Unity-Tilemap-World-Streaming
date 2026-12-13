using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace WorldStreaming.Editor
{
    /// <summary>将制图场景烘焙为地图块、目录和 Addressables 分组。</summary>
    public static class WorldBaker
    {
        internal sealed class LayerCells
        {
            public readonly List<Vector3Int> Positions = new();
            public readonly List<Color> Colors = new();
            public readonly List<Matrix4x4> Matrices = new();
            public readonly List<int> Indices = new();
            public readonly Dictionary<TileBase, int> Palette = new();

            public void Add(Tilemap map, Vector3Int position, TileBase tile)
            {
                if (!Palette.TryGetValue(tile, out int index))
                {
                    index = Palette.Count;
                    Palette.Add(tile, index);
                }
                Positions.Add(position);
                Colors.Add(map.GetColor(position));
                Matrices.Add(map.GetTransformMatrix(position));
                Indices.Add(index);
            }

            public TileChunkLayer ToData(int layer) => new()
            {
                Layer = layer,
                Positions = Positions.ToArray(),
                Colors = Colors.ToArray(),
                Matrices = Matrices.ToArray(),
                TileIndices = Indices.ToArray(),
                Palette = Palette.OrderBy(pair => pair.Value).Select(pair => pair.Key).ToArray()
            };
        }

        public static void BakeOpenScene()
        {
            var authoring = Object.FindObjectsByType<WorldAuthoring>(FindObjectsSortMode.None);
            if (authoring.Length != 1)
                throw new InvalidOperationException("Open exactly one scene containing a WorldAuthoring component.");
            Bake(authoring[0]);
        }

        internal sealed class TilePlan
        {
            public LayerDefinition[] Layers;
            public readonly Dictionary<Vector2Int, Dictionary<int, LayerCells>> Chunks = new();
            public int CellCount;
        }

        internal static TilePlan PlanTiles(WorldAuthoring source)
        {
            ValidateSource(source);
            var grid = source.Grid;
            var maps = grid.GetComponentsInChildren<Tilemap>(false);
            if (maps.Length == 0 || maps.Select(map => map.name).Distinct().Count() != maps.Length)
                throw new InvalidOperationException("Provide active Tilemap layers with unique names.");

            var plan = new TilePlan { Layers = new LayerDefinition[maps.Length] };

            for (int layer = 0; layer < maps.Length; layer++)
            {
                var map = maps[layer];
                ValidateTransform(map.transform);
                var renderer = map.GetComponent<TilemapRenderer>();
                if (!renderer || map.layoutGrid != grid || map.orientation != Tilemap.Orientation.XY)
                    throw new InvalidOperationException("Unsupported Tilemap layer: " + map.name);

                plan.Layers[layer] = new LayerDefinition
                {
                    Name = map.name,
                    SortingLayer = renderer.sortingLayerName,
                    SortingOrder = renderer.sortingOrder,
                    Mode = renderer.mode,
                    Anchor = map.tileAnchor,
                    Color = map.color,
                    AnimationRate = map.animationFrameRate,
                    Material = renderer.sharedMaterial
                };
                foreach (var position in map.cellBounds.allPositionsWithin)
                {
                    var tile = map.GetTile(position);
                    if (!tile)
                        continue;
                    if (!AssetDatabase.Contains(tile))
                        throw new InvalidOperationException($"Tile asset is not saved at {map.name} {position}.");
                    var id = ChunkAt(source, position);
                    if (!plan.Chunks.TryGetValue(id, out var layers))
                        plan.Chunks[id] = layers = new();
                    if (!layers.TryGetValue(layer, out var cells))
                        layers[layer] = cells = new LayerCells();
                    cells.Add(map, position, tile);
                    plan.CellCount++;
                }
            }
            return plan;
        }

        internal static Dictionary<Vector2Int, List<Transform>> PlanPrefabs(WorldAuthoring source)
        {
            ValidateSource(source);
            var props = new Dictionary<Vector2Int, List<Transform>>();
            foreach (var item in Props(source.Props))
            {
                if (!item.gameObject.activeInHierarchy || item.gameObject == source.Environment)
                    continue;
                ValidateDecoration(item.gameObject);
                var position = source.Grid.WorldToCell(new Vector3(item.position.x, item.position.y, 0));
                var id = ChunkAt(source, position);
                if (!props.TryGetValue(id, out var list))
                    props[id] = list = new();
                list.Add(item);
            }
            if (source.Environment)
                ValidateDecoration(source.Environment);
            return props;
        }

        public static WorldDefinition Bake(WorldAuthoring source) => Bake(source, true);

        internal static WorldDefinition Bake(WorldAuthoring source, bool overwritePrefabs)
        {
            var tilePlan = PlanTiles(source);
            var props = PlanPrefabs(source);
            var tiles = tilePlan.Chunks;
            string folder = source.OutputFolder.TrimEnd('/');
            string tileFolder = TileFolder(source);
            string prefabFolder = PrefabFolder(source);
            string environmentPath = prefabFolder + "/Environment.prefab";
            if (!overwritePrefabs)
            {
                var targets = props.Keys.Select(id => prefabFolder + $"/Props_{id.x}_{id.y}.prefab");
                if (source.Environment)
                    targets = targets.Append(environmentPath);
                string collision = targets.FirstOrDefault(File.Exists);
                if (collision != null)
                    throw new InvalidOperationException("Prefab already exists: " + collision +
                        ". Allow overwriting or choose another prefab subfolder.");
            }

            EnsureFolder(folder);
            EnsureFolder(tileFolder);
            EnsureFolder(prefabFolder);
            var world = ScriptableObject.CreateInstance<WorldDefinition>();
            world.Cells = source.Cells;
            world.CellSize = source.Grid.cellSize;
            world.ChunkSize = source.ChunkSize;
            world.Layers = tilePlan.Layers;
            var addresses = new Dictionary<string, string>();
            var entries = new List<ChunkEntry>();
            string prefix = "world/" + source.WorldId + "/";
            if (source.Environment)
            {
                SaveProps(environmentPath, new[] { source.Environment.transform });
                addresses.Add(environmentPath, world.Environment = prefix + "environment");
            }

            foreach (var id in tiles.Keys.Union(props.Keys).OrderBy(id => id.y).ThenBy(id => id.x))
            {
                var entry = new ChunkEntry { Id = id };
                string suffix = $"{id.x}_{id.y}";
                if (tiles.TryGetValue(id, out var layers))
                {
                    var data = ScriptableObject.CreateInstance<TileChunkData>();
                    data.Id = id;
                    data.Layers = layers.OrderBy(pair => pair.Key).Select(pair => pair.Value.ToData(pair.Key)).ToArray();
                    string path = tileFolder + "/Tiles_" + suffix + ".asset";
                    SaveAsset(data, path);
                    addresses.Add(path, entry.Tiles = prefix + "tiles/" + suffix);
                }
                if (props.TryGetValue(id, out var items))
                {
                    string path = prefabFolder + "/Props_" + suffix + ".prefab";
                    SaveProps(path, items);
                    addresses.Add(path, entry.Props = prefix + "props/" + suffix);
                }
                entries.Add(entry);
            }
            world.Chunks = entries.ToArray();
            string catalogPath = folder + "/Catalog.asset";
            addresses.Add(catalogPath, prefix + "catalog");
            var catalog = SaveAsset(world, catalogPath);
            AssetDatabase.SaveAssets();

            AddressableWorldGroups.Register(source.WorldId, addresses, catalogPath);
            foreach (var guid in AssetDatabase.FindAssets("", new[] { folder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string filename = Path.GetFileName(path);
                bool staleTiles = Regex.IsMatch(filename, @"^Tiles_\d+_\d+\.asset$");
                bool stalePrefabs = Regex.IsMatch(filename, @"^(Props_\d+_\d+|Environment)\.prefab$");
                if (!addresses.ContainsKey(path) && (staleTiles || (overwritePrefabs && stalePrefabs)))
                    AssetDatabase.DeleteAsset(path);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"Baked {source.WorldId}: {entries.Count} chunks, {tiles.Count} tile assets, {props.Count} prop prefabs, " +
                $"{tilePlan.Layers.Length} layers, {tilePlan.CellCount} tiles, {props.Values.Sum(list => list.Count)} props.");
            return catalog;
        }

        static Vector2Int ChunkAt(WorldAuthoring source, Vector3Int cell)
        {
            if (cell.z != 0 || !source.Cells.Contains(new Vector2Int(cell.x, cell.y)))
                throw new InvalidOperationException($"Map content lies outside {source.Cells}: {cell}.");
            return new Vector2Int((cell.x - source.Cells.xMin) / source.ChunkSize.x,
                (cell.y - source.Cells.yMin) / source.ChunkSize.y);
        }

        static IEnumerable<Transform> Props(Transform root)
        {
            if (!root)
                yield break;
            foreach (Transform child in root)
            {
                if (string.Equals(child.name, "[Light]", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (child.name.StartsWith("[") && child.name.EndsWith("]"))
                {
                    foreach (Transform item in child)
                        yield return item;
                }
                else
                    yield return child;
            }
        }

        static void ValidateSource(WorldAuthoring source)
        {
            if (!source || !source.Grid || source.Cells.width <= 0 || source.Cells.height <= 0 ||
                source.ChunkSize.x <= 0 || source.ChunkSize.y <= 0)
                throw new InvalidOperationException("Set a Grid, positive map dimensions and positive chunk dimensions.");
            string folder = (source.OutputFolder ?? "").TrimEnd('/');
            if (!Regex.IsMatch(source.WorldId ?? "", "^[a-z0-9-]+$") ||
                !folder.StartsWith("Assets/", StringComparison.Ordinal))
                throw new InvalidOperationException("World ID must be a lowercase slug and output must be a folder inside Assets.");
            ValidateSubfolder(folder.Substring("Assets/".Length));
            ValidateSubfolder(source.TileSubfolder);
            ValidateSubfolder(source.PrefabSubfolder);
            if (source.Grid.cellLayout != GridLayout.CellLayout.Rectangle || source.Grid.cellSwizzle != GridLayout.CellSwizzle.XYZ ||
                source.Grid.cellGap != Vector3.zero || source.Grid.cellSize.x <= 0 || source.Grid.cellSize.y <= 0)
                throw new InvalidOperationException("Use a rectangular XY Grid with positive cell sizes and zero gap.");
            ValidateTransform(source.Grid.transform);
        }

        static void ValidateSubfolder(string path)
        {
            if (string.IsNullOrEmpty(path))
                return;
            if (path.Split('/').Any(segment => string.IsNullOrWhiteSpace(segment) ||
                segment == "." || segment == ".." || segment.Contains('\\') || segment.Contains(':') ||
                segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                throw new InvalidOperationException("Use a relative output subfolder, e.g. Tiles or Chunks/Prefabs.");
        }

        internal static string TileFolder(WorldAuthoring source) => OutputFolder(source, source.TileSubfolder);

        internal static string PrefabFolder(WorldAuthoring source) => OutputFolder(source, source.PrefabSubfolder);

        static string OutputFolder(WorldAuthoring source, string subfolder)
        {
            var root = (source.OutputFolder ?? "").TrimEnd('/');
            return string.IsNullOrEmpty(subfolder) ? root : root + "/" + subfolder;
        }

        static void ValidateTransform(Transform item)
        {
            if (item.position.sqrMagnitude > 0.000001f || Quaternion.Angle(item.rotation, Quaternion.identity) > 0.01f ||
                (item.lossyScale - Vector3.one).sqrMagnitude > 0.000001f)
                throw new InvalidOperationException($"Grid and Tilemap transforms must be identity: {item.name}.");
        }

        static void ValidateDecoration(GameObject root)
        {
            if (root.GetComponentsInChildren<Tilemap>(true).Length != 0)
                throw new InvalidOperationException("Decoration cannot contain a Tilemap: " + root.name);
            foreach (var component in root.GetComponentsInChildren<Component>(true))
                if (!component)
                    throw new InvalidOperationException("Missing component under " + root.name);
        }

        public static T SaveAsset<T>(T data, string path) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!existing)
            {
                AssetDatabase.CreateAsset(data, path);
                return data;
            }
            EditorUtility.CopySerialized(data, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(data);
            return existing;
        }

        static void SaveProps(string path, IEnumerable<Transform> items)
        {
            var root = new GameObject(System.IO.Path.GetFileNameWithoutExtension(path));
            try
            {
                foreach (var item in items)
                {
                    var copy = Object.Instantiate(item.gameObject, root.transform, true);
                    copy.name = item.name;
                }
                if (!PrefabUtility.SaveAsPrefabAsset(root, path))
                    throw new InvalidOperationException("Could not bake prefab " + path);
            }
            finally { Object.DestroyImmediate(root); }
        }

        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
