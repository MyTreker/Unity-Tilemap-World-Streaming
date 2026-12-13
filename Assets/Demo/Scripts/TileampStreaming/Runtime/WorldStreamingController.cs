using System;
using System.Collections.Generic;
using UnityEngine;

namespace WorldStreaming
{
    /// <summary>根据相机视野调度地图块的加载、显示与回收。</summary>
    public sealed class WorldStreamingController : MonoBehaviour
    {
        public Camera View;
        // 视口边缘额外预加载的块数，单位是地图块。
        [Min(0)] public int Padding = 1;
        // 按地图块计数。同一块的瓦片和 Prefab 可以同时请求。
        [Min(1)] public int ConcurrentLoads = 3;
        // 分别限制每帧显示和隐藏的块数，分摊 Tilemap 写入与实例激活开销。
        [Min(1)] public int AppliesPerFrame = 2;
        [Min(1)] public int HidesPerFrame = 3;
        // 缓存只统计已经隐藏但仍持有资源的块。
        [Min(0)] public int CacheLimit = 8;
        // 离开目标范围后保留显示的时间，使用不受 timeScale 影响的秒数。
        [Min(0)] public float UnloadDelay = 0.35f;

        public WorldDefinition World => _catalog?.Asset;
        public string Error { get; private set; }
        public bool FirstScreenReady { get; private set; }
        public int Visible { get; private set; }
        public int Loading { get; private set; }
        public int Cached { get; private set; }
        public int Queued { get; private set; }
        public int Failed { get; private set; }
        /// <summary>包含预加载边距的目标块范围，上界不包含在范围内。</summary>
        public RectInt ViewRange { get; private set; }

        enum State
        {
            Unloaded,
            Loading, // 资源请求进行中，或资源已齐备但等待本帧显示预算。
            Visible, // 瓦片已经写入 Tilemap，装饰实例处于激活状态。
            Cached,  // 瓦片已从 Tilemap 清除，保留资源句柄和已隐藏的装饰实例。
            Failed
        }

        sealed class Chunk
        {
            public ChunkEntry Entry;
            public State State;
            public IChunkLease<TileChunkData> Tiles;
            public IChunkLease<GameObject> Props;
            public GameObject Instance;
            public float LastWanted;
            public bool IsDone => (Tiles?.IsDone ?? true) && (Props?.IsDone ?? true);
        }

        readonly List<Chunk> _chunks = new List<Chunk>();
        // 每帧重建候选列表，回收阶段复用它存放缓存块。
        readonly List<Chunk> _pending = new List<Chunk>();
        IChunkAssetProvider _provider;
        string _address;
        IChunkLease<WorldDefinition> _catalog;
        IChunkLease<GameObject> _environment;
        ChunkPresenter _presenter;
        bool _environmentApplied;
        RectInt _firstScreen;
        bool _hasFirstScreen;

        /// <summary>开始加载地图目录，块资源随后按照相机视野请求。</summary>
        public void Open(string address, IChunkAssetProvider provider = null)
        {
            Close();
            _provider = provider ?? new AddressablesChunkProvider();
            _address = address;
            _catalog = _provider.Load<WorldDefinition>(address);
        }

        /// <summary>重新请求失败的目录或环境资源，并让失败块重新进入调度。</summary>
        public void Retry()
        {
            if (_presenter == null)
            {
                if (_catalog != null && Error != null)
                    Open(_address, _provider);
                return;
            }
            if (_environmentApplied && _environment != null && !_environment.Asset)
            {
                _environment.Dispose();
                _environment = _provider.Load<GameObject>(World.Environment);
                _environmentApplied = false;
            }
            foreach (var chunk in _chunks)
                if (chunk.State == State.Failed)
                    chunk.State = State.Unloaded;
            Error = null;
        }

        public void Close()
        {
            // 先让整张地图退出渲染，再释放资源。目录与环境保留到下一帧，等待场景对象销毁。
            _presenter?.Destroy();
            _presenter = null;
            foreach (var chunk in _chunks)
                Evict(chunk);
            _chunks.Clear();
            _pending.Clear();
            ReleaseNextFrame(_environment);
            ReleaseNextFrame(_catalog);
            _environment = null;
            _catalog = null;
            _environmentApplied = _hasFirstScreen = FirstScreenReady = false;
            Visible = Loading = Cached = Queued = Failed = 0;
            Error = null;
            ViewRange = default;
        }

        static async void ReleaseNextFrame(IDisposable lease)
        {
            if (lease == null)
                return;
            try
            {
                await Awaitable.NextFrameAsync(Application.exitCancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
            finally { lease.Dispose(); }
        }

        void OnDisable() => Close();

        bool Prepare()
        {
            if (_catalog == null || !_catalog.IsDone || !View)
                return false;
            if (!_catalog.Asset)
            {
                Error = _catalog.Error ?? "Map catalog could not be loaded.";
                return false;
            }

            if (_presenter == null)
            {
                // 先按目录创建所有逻辑块的状态，具体资源等块进入视野后加载。
                var world = _catalog.Asset;
                _presenter = new ChunkPresenter(world, transform);
                foreach (var entry in world.Chunks)
                    _chunks.Add(new Chunk { Entry = entry, LastWanted = float.NegativeInfinity });
                if (!string.IsNullOrEmpty(world.Environment))
                    _environment = _provider.Load<GameObject>(world.Environment);
            }

            if (!_environmentApplied && _environment != null && _environment.IsDone)
            {
                _environmentApplied = true;
                if (_environment.Asset)
                    _presenter.AddPrefab(_environment.Asset);
                else
                    Error = _environment.Error ?? "Environment could not be loaded.";
            }
            return true;
        }

        void LateUpdate()
        {
            if (!Prepare())
                return;
            var world = _catalog.Asset;
            Vector2 center = View.transform.position;
            float height = View.orthographicSize;
            var half = new Vector2(height * View.aspect, height);
            var viewRect = new Rect(center - half, half * 2f);
            ViewRange = world.ViewChunks(viewRect, Padding);
            if (!FirstScreenReady)
            {
                // 首屏就绪检查只统计实际视口中的块。
                _firstScreen = world.ViewChunks(viewRect, 0);
                _hasFirstScreen = _firstScreen.width > 0 && _firstScreen.height > 0;
            }

            float now = Time.unscaledTime;
            int hides = Mathf.Max(1, HidesPerFrame);
            int applies = Mathf.Max(1, AppliesPerFrame);
            int loading = 0;
            _pending.Clear();
            foreach (var chunk in _chunks)
            {
                bool wanted = ViewRange.Contains(chunk.Entry.Id);
                if (wanted)
                    chunk.LastWanted = now;
                if (chunk.State == State.Loading && !wanted)
                {
                    // 相机已离开目标范围，放弃当前请求的引用，避免资源返回后再显示该块。
                    Evict(chunk);
                }
                else if (chunk.State == State.Visible && !wanted && now - chunk.LastWanted >= UnloadDelay && hides > 0)
                {
                    hides--;
                    _presenter.Paint(chunk.Tiles?.Asset, false);
                    if (chunk.Instance)
                        chunk.Instance.SetActive(false);
                    chunk.State = State.Cached;
                }

                if (wanted && chunk.State != State.Visible && chunk.State != State.Failed)
                    _pending.Add(chunk);
                if (chunk.State == State.Loading)
                    loading++;
            }

            // 首屏阶段优先补齐实际可见块。其余候选按距离排序，同距时按行列固定顺序。
            Vector2Int focus = world.ChunkAt(center);
            _pending.Sort((a, b) =>
            {
                bool inViewA = _firstScreen.Contains(a.Entry.Id);
                bool inViewB = _firstScreen.Contains(b.Entry.Id);
                if (!FirstScreenReady && inViewA != inViewB)
                    return inViewA ? -1 : 1;
                int distance = (a.Entry.Id - focus).sqrMagnitude.CompareTo((b.Entry.Id - focus).sqrMagnitude);
                if (distance != 0)
                    return distance;
                int row = a.Entry.Id.y.CompareTo(b.Entry.Id.y);
                return row != 0 ? row : a.Entry.Id.x.CompareTo(b.Entry.Id.x);
            });

            foreach (var chunk in _pending)
            {
                if (chunk.State == State.Unloaded && loading < Mathf.Max(1, ConcurrentLoads))
                {
                    if (!string.IsNullOrEmpty(chunk.Entry.Tiles))
                        chunk.Tiles = _provider.Load<TileChunkData>(chunk.Entry.Tiles);
                    if (!string.IsNullOrEmpty(chunk.Entry.Props))
                        chunk.Props = _provider.Load<GameObject>(chunk.Entry.Props);
                    chunk.State = State.Loading;
                    loading++;
                }

                if (chunk.State == State.Loading && chunk.IsDone)
                {
                    if ((chunk.Tiles != null && !chunk.Tiles.Asset) || (chunk.Props != null && !chunk.Props.Asset))
                    {
                        Error = $"Chunk {chunk.Entry.Id}: {chunk.Tiles?.Error ?? chunk.Props?.Error ?? "missing resource"}";
                        Evict(chunk);
                        chunk.State = State.Failed;
                        loading--;
                        continue;
                    }
                    if (applies == 0)
                        continue;
                    chunk.Instance = _presenter.AddPrefab(chunk.Props?.Asset);
                    loading--;
                }
                else if (chunk.State != State.Cached || applies == 0)
                    continue;

                // 新加载块和重新进入视野的缓存块都消耗显示预算。缓存块直接恢复已有实例。
                _presenter.Paint(chunk.Tiles?.Asset, true);
                if (chunk.Instance)
                    chunk.Instance.SetActive(true);
                chunk.State = State.Visible;
                applies--;
            }

            TrimCache();
            CaptureStats();
        }

        void TrimCache()
        {
            _pending.Clear();
            foreach (var chunk in _chunks)
                if (chunk.State == State.Cached)
                    _pending.Add(chunk);
            // 淘汰最久没有进入目标范围的缓存块。
            _pending.Sort((a, b) => a.LastWanted.CompareTo(b.LastWanted));
            int evictions = _pending.Count - Mathf.Max(0, CacheLimit);
            for (int i = 0; i < evictions; i++)
                Evict(_pending[i]);
        }

        static void Evict(Chunk chunk)
        {
            bool hadInstance = chunk.Instance;
            if (hadInstance)
            {
                chunk.Instance.SetActive(false);
                Destroy(chunk.Instance);
            }
            chunk.Instance = null;
            chunk.Tiles?.Dispose();
            // Unity 延迟销毁实例，Prefab 句柄保留到下一帧。
            if (hadInstance)
                ReleaseNextFrame(chunk.Props);
            else
                chunk.Props?.Dispose();
            chunk.Tiles = null;
            chunk.Props = null;
            chunk.State = State.Unloaded;
        }

        void CaptureStats()
        {
            int visible = 0;
            int loading = 0;
            int cached = 0;
            int queued = 0;
            int failed = 0;
            // 首屏要求视口进入地图范围、环境就绪，并且视口内已登记的块均已显示。
            bool ready = _hasFirstScreen && (_environment == null || (_environmentApplied && _environment.Asset));
            foreach (var chunk in _chunks)
            {
                switch (chunk.State)
                {
                    case State.Visible:
                        visible++;
                        break;
                    case State.Loading:
                        loading++;
                        break;
                    case State.Cached:
                        cached++;
                        break;
                    case State.Failed:
                        failed++;
                        break;
                    case State.Unloaded when ViewRange.Contains(chunk.Entry.Id):
                        queued++;
                        break;
                }
                if (_firstScreen.Contains(chunk.Entry.Id) && chunk.State != State.Visible)
                    ready = false;
            }
            // 本次打开地图期间只记录首次就绪，之后移动视口不会重置它。
            FirstScreenReady |= ready;
            Visible = visible;
            Loading = loading;
            Cached = cached;
            Queued = queued;
            Failed = failed;
        }
    }
}
