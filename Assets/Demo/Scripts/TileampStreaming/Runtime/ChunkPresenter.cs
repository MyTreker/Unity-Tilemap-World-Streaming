using UnityEngine;
using UnityEngine.Tilemaps;

namespace WorldStreaming
{
    /// <summary>管理运行时 Tilemap 和装饰实例，将加载完成的地图块显示到场景。</summary>
    sealed class ChunkPresenter
    {
        readonly Tilemap[] _layers;
        readonly Transform _props;
        readonly GameObject _root;

        public ChunkPresenter(WorldDefinition world, Transform parent)
        {
            _root = new GameObject("Streamed world", typeof(Grid));
            _root.transform.SetParent(parent, false);
            _root.GetComponent<Grid>().cellSize = new Vector3(world.CellSize.x, world.CellSize.y, 0);
            _props = new GameObject("Decorations").transform;
            _props.SetParent(_root.transform, false);
            // 同一渲染层的所有块共用一个 Tilemap。块内格子位置使用原地图坐标。
            _layers = new Tilemap[world.Layers.Length];
            for (int i = 0; i < world.Layers.Length; i++)
            {
                var layer = world.Layers[i];
                var go = new GameObject(layer.Name, typeof(Tilemap), typeof(TilemapRenderer));
                go.transform.SetParent(_root.transform, false);
                var map = _layers[i] = go.GetComponent<Tilemap>();
                map.tileAnchor = layer.Anchor;
                map.color = layer.Color;
                map.animationFrameRate = layer.AnimationRate;
                var renderer = go.GetComponent<TilemapRenderer>();
                renderer.sortingLayerName = layer.SortingLayer;
                renderer.sortingOrder = layer.SortingOrder;
                renderer.mode = layer.Mode;
                if (layer.Material)
                    renderer.sharedMaterial = layer.Material;
            }
        }

        public GameObject AddPrefab(GameObject prefab) => prefab ? Object.Instantiate(prefab, _props) : null;

        public void Paint(TileChunkData data, bool show)
        {
            if (!data)
                return;
            foreach (var layer in data.Layers)
            {
                var map = _layers[layer.Layer];
                if (!show)
                {
                    // 把该块占用的格子设为空，保留同一 Tilemap 上其他块的内容。
                    map.SetTiles(layer.Positions, new TileBase[layer.Positions.Length]);
                    continue;
                }

                // 根据调色板索引恢复每个格子的瓦片、颜色及变换，再一次提交给 Tilemap。
                var changes = new TileChangeData[layer.Positions.Length];
                for (int i = 0; i < changes.Length; i++)
                    changes[i] = new TileChangeData(layer.Positions[i], layer.Palette[layer.TileIndices[i]],
                        layer.Colors[i], layer.Matrices[i]);
                map.SetTiles(changes, true);
            }
        }

        public void Destroy()
        {
            _root.SetActive(false);
            Object.Destroy(_root);
        }
    }
}
