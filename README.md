# Unity Tilemap World Streaming

这是一个基于 **Unity 6000.3.28f1**、**URP 2D** 和 **Addressables 2.10.3** 的大地图 Demo。它将 BigWorld 的多层 XY Tilemap 和装饰 Prefab 烘焙成地图块，再根据相机视口按需加载、显示和回收。

![BigWorld 分块流送录屏，左侧是 Unity Scene View 的块边界，右侧是 Game View 的地图与加载统计](Imgs/TilemapStreamPreview.gif)

录屏中，相机从海岸穿过城镇和河道。左侧 Scene View 可以看到目标块范围随相机移动，右侧 Game View 显示加载后的地图和分块统计。

## 快速开始

1. 用 Unity **6000.3.28f1** 打开工程。制作或调整地图时，参考 [BigWorld_Editor.unity 场景制作规范](#bigworld_editorunity-场景制作规范)。
2. 打开 `Assets/ArtRes/WorldMaps/EditorMaps/BigWorld_Editor.unity`。在 **World Streaming → Map Chunk Baker** 中点击 **烘焙并保存分组数据**。BigWorld 的默认输出目录为 `Assets/Demo/Baked`，运行时目录地址为 `world/bigworld/catalog`。
3. 在 **Window → Asset Management → Addressables → Groups** 中，将 **Play Mode Script** 设为 **Use Asset Database (fastest)**。打开 [LoadDemo.unity](Assets/Demo/Scenes/LoadDemo.unity)，点击 **Play**。场景会自动打开 BigWorld。

| 操作 | 效果 |
| --- | --- |
| 左键或单指拖拽，WASD 或方向键 | 平移地图 |
| 滚轮或双指捏合 | 缩放地图 |
| **Center**、**Overview**、**Jump** | 回到中心、查看全图、快速跨块跳转 |
| **Unload**、**Open BigWorld** | 卸载或重新打开地图 |
| **Chunk boundaries in Scene View** | 在 Scene View 标出目标块范围 |

面板显示可见块（**Visible**）、加载中（**Loading**）、排队（**Queued**）、已隐藏缓存（**Cached**）和失败（**Failed**）。**Retry loading** 可重试加载失败的资源。

## 烘焙地图块

![Map Chunk Baker 窗口，展示 BigWorld 的 20×20 格块尺寸、Tile 与 Prefab 输出目录和装饰物统计](Imgs/MapChunkBakerWin.png)

- 窗口会从当前制图场景读取 `WorldAuthoring`。可调整 **Grid Root**、块尺寸、装饰物根节点和两类输出子目录。子目录留空时使用地图输出目录。
- **预览 Tile 分块**和**预览 Prefab 分块**分别显示统计。默认 BigWorld 为 **160×160 格**，每块 **20×20 格**，共 **64 个 Tile 块**。截图中的 Prefab 预览为 **58 个块、1,326 个装饰物**。
- **烘焙并保存分组数据**会读取当前场景，写入瓦片数据、装饰 Prefab、`Catalog.asset`，并登记 Addressables 分组。关闭 **覆盖已有 Prefab** 后，若存在同名目标 Prefab，烘焙会在写入前停止。修改的地图参数通过保存制图场景保留。

## BigWorld_Editor.unity 场景制作规范

制图场景位于 `Assets/ArtRes/WorldMaps/EditorMaps/BigWorld_Editor.unity`。地形图层和装饰节点共用一个 Grid，`WorldAuthoring` 挂在该 Grid 上。

```text
WorldRoot
└── BigWorld_editor
    └── Grid (Grid, WorldAuthoring)
        ├── Terrain (Tilemap, TilemapRenderer)
        ├── TerrainOverlay (Tilemap, TilemapRenderer)
        ├── TerrainDecoration (Tilemap, TilemapRenderer)
        ├── …（海面、岸线和其他地形图层）
        └── MapObjRoot
```

**Grid 与 Tilemap**

- 使用矩形 Grid，Cell Swizzle 为 **XYZ**，Cell Gap 为 **0**。BigWorld 的 XY 单格尺寸均为 **1**。Grid 和参与烘焙的 Tilemap 在世界空间中都位于原点，旋转为零，缩放为 `(1, 1, 1)`。
- 参与烘焙的 Tilemap 必须处于激活层级中，名称唯一，使用 **XY** 朝向，并挂有 `TilemapRenderer`。绘制使用已保存的 Tile 资源，已绘制的格子必须位于 `Cells` 范围内且格坐标 `z = 0`。
- 在 Tilemap 上设置材质、Sorting Layer、Order in Layer 和 Tile Anchor，烘焙时会保存这些渲染设置。

**装饰物与环境**

- 将装饰物放在 `MapObjRoot` 下。烘焙器按活动物件根节点的世界 XY 位置归块，检查锚点是否在地图格范围内。名称形如 `[Trees]` 的直属子节点作为分组，其直接子物件各自归块。
- 装饰层级需使用有效组件。地图级环境通过 `WorldAuthoring.Environment` 单独配置，随整张地图加载。若要把 `[Light]` 分组作为地图级环境，将 `Environment` 指向该分组。烘焙器会在装饰分块时跳过直属的 `[Light]` 分组。

**WorldAuthoring 参数**

| 字段 | BigWorld 配置 |
| --- | --- |
| `Grid`、`Props` | 制图 Grid、`MapObjRoot` |
| `Cells` | 起点 `(0, 0)`，宽高 `160×160` |
| `ChunkSize` | `(20, 20)` |
| `WorldId` | `bigworld` |
| `OutputFolder` | `Assets/Demo/Baked` |

修改地图后保存场景，打开 **World Streaming → Map Chunk Baker** 预览 Tile 和 Prefab 分块。确认数量后点击 **烘焙并保存分组数据**，再进入运行场景验证。

## 构建 Windows Player

1. 烘焙地图后，打开 Unity 的 **File → Build Profiles**，选择 Windows 平台，并将 `Assets/Demo/Scenes/LoadDemo.unity` 加入场景列表。
2. 在 **Addressables Groups** 中执行 **Build → New Build → Default Build Script**，为当前平台生成本地内容。要先在编辑器测试已经构建的内容，可把 **Play Mode Script** 改为 **Use Existing Build**。
3. 回到 **Build Profiles**，点击 **Build**。修改地图并重新烘焙后，再构建一次 Addressables 内容。

## 代码入口

| 代码 | 职责 |
| --- | --- |
| [MapChunkBakerWindow](Assets/Demo/Scripts/TileampStreaming/Editor/MapChunkBakerWindow.cs) 和 [WorldBaker](Assets/Demo/Scripts/TileampStreaming/Editor/WorldBaker.cs) | 分块预览、烘焙与目录生成 |
| [AddressableWorldGroups](Assets/Demo/Scripts/TileampStreaming/Editor/AddressableWorldGroups.cs) | 登记目录、Tile 块、装饰块与共享资源 |
| [WorldDefinition](Assets/Demo/Scripts/TileampStreaming/Runtime/WorldDefinition.cs) 和 [TileChunkData](Assets/Demo/Scripts/TileampStreaming/Runtime/TileChunkData.cs) | 记录地图范围、资源地址和瓦片数据 |
| [WorldStreamingController](Assets/Demo/Scripts/TileampStreaming/Runtime/WorldStreamingController.cs) | 视口选块、预加载、并发与每帧预算、延迟隐藏和缓存回收 |
| [ChunkPresenter](Assets/Demo/Scripts/TileampStreaming/Runtime/ChunkPresenter.cs) 和 [AddressablesChunkProvider](Assets/Demo/Scripts/TileampStreaming/Runtime/AddressablesChunkProvider.cs) | 更新共享 Tilemap、管理装饰实例与资源句柄 |
| [StreamingDemo](Assets/Demo/Scripts/StreamingDemo.cs) 和 [DemoWorldCamera](Assets/Demo/Scripts/DemoWorldCamera.cs) | BigWorld 运行入口、统计面板和地图相机交互 |

地图块离开目标范围后延迟隐藏，隐藏的块保留在缓存中供再次进入时复用。超出缓存上限时，调度器销毁最久未使用的块实例并释放其 Addressables 句柄。
