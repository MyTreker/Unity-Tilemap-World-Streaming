using UnityEngine;

namespace WorldStreaming
{
    /// <summary>烘焙器从制图场景读取的输入配置。</summary>
    public sealed class WorldAuthoring : MonoBehaviour
    {
        public Grid Grid;
        public Transform Props;
        // 可选的地图级环境资源，独立于按位置分组的装饰。
        public GameObject Environment;
        // 地图范围和块尺寸均以 Grid 格子为单位。
        public RectInt Cells = new RectInt(0, 0, 160, 160);
        public Vector2Int ChunkSize = new Vector2Int(20, 20);
        // WorldId 用作 Addressables 地址的一部分，Catalog 输出到 OutputFolder。
        public string WorldId = "world";
        public string OutputFolder = "Assets/WorldStreaming/Baked";
        // 相对于 OutputFolder 的目录，留空时直接写入 OutputFolder。
        public string TileSubfolder = "";
        public string PrefabSubfolder = "";
    }
}
