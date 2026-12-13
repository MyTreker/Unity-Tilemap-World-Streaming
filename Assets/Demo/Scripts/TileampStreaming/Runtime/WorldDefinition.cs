using System;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace WorldStreaming
{
    /// <summary>地图块的坐标和资源地址。缺少瓦片或装饰时，对应地址留空。</summary>
    [Serializable]
    public struct ChunkEntry
    {
        public Vector2Int Id;
        public string Tiles;
        public string Props;
    }

    /// <summary>烘焙时保存的 Tilemap 层设置，用于在运行时恢复渲染顺序和外观。</summary>
    [Serializable]
    public struct LayerDefinition
    {
        public string Name;
        public string SortingLayer;
        public int SortingOrder;
        public TilemapRenderer.Mode Mode;
        public Vector3 Anchor;
        public Color Color;
        public Material Material;
        public float AnimationRate;
    }

    /// <summary>记录地图范围、渲染层和各分块的资源地址。</summary>
    public sealed class WorldDefinition : ScriptableObject
    {
        public RectInt Cells;
        // 单格世界尺寸和单块格子数共同决定块的世界尺寸。
        public Vector2 CellSize;
        public Vector2Int ChunkSize;
        public LayerDefinition[] Layers;
        public ChunkEntry[] Chunks;
        // 地图级环境的地址，随地图加载和卸载。
        public string Environment;

        public Rect WorldBounds => new Rect(Cells.xMin * CellSize.x, Cells.yMin * CellSize.y,
            Cells.width * CellSize.x, Cells.height * CellSize.y);

        /// <summary>把世界坐标转换为相对地图起点的块坐标，地图外的坐标也可参与计算。</summary>
        public Vector2Int ChunkAt(Vector2 world)
        {
            var min = WorldBounds.min;
            return new Vector2Int(Mathf.FloorToInt((world.x - min.x) / (ChunkSize.x * CellSize.x)),
                Mathf.FloorToInt((world.y - min.y) / (ChunkSize.y * CellSize.y)));
        }

        /// <summary>按块扩展视口后裁剪到地图范围，返回上界不包含在内的块坐标矩形。</summary>
        public RectInt ViewChunks(Rect worldRect, int padding)
        {
            var min = ChunkAt(worldRect.min) - Vector2Int.one * padding;
            var max = ChunkAt(worldRect.max) + Vector2Int.one * padding + Vector2Int.one;
            // 分别裁剪上下界，扩展后的查询完全位于地图外时返回空范围。
            int width = Mathf.CeilToInt(Cells.width / (float)ChunkSize.x);
            int height = Mathf.CeilToInt(Cells.height / (float)ChunkSize.y);
            min = new Vector2Int(Mathf.Clamp(min.x, 0, width), Mathf.Clamp(min.y, 0, height));
            max = new Vector2Int(Mathf.Clamp(max.x, 0, width), Mathf.Clamp(max.y, 0, height));
            return new RectInt(min, max - min);
        }
    }
}
