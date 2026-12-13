using System;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace WorldStreaming
{
    /// <summary>单个地图块在一个 Tilemap 层上占用的格子及外观数据。</summary>
    [Serializable]
    public sealed class TileChunkLayer
    {
        public int Layer;
        // Positions、TileIndices、Colors 和 Matrices 的同一下标描述同一个格子。
        // Positions 使用地图 Grid 的格子坐标，Layer 对应 WorldDefinition.Layers 的下标。
        public Vector3Int[] Positions;
        public TileBase[] Palette;
        public int[] TileIndices; // 每个格子在 Palette 中的瓦片索引。
        public Color[] Colors;
        public Matrix4x4[] Matrices;
    }

    /// <summary>用于运行时重建 Tilemap 图层的单块瓦片数据。</summary>
    public sealed class TileChunkData : ScriptableObject
    {
        public Vector2Int Id;
        public TileChunkLayer[] Layers;
    }
}
