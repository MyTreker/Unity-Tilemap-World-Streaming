using System;
using System.Collections;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using WorldStreamingDemo;

namespace WorldStreaming
{
    public sealed class StreamingDemo : MonoBehaviour
    {
        public const string BigWorldAddress = "world/bigworld/catalog";
        public WorldStreamingController Stream;
        public DemoWorldCamera Controls;

        WorldDefinition _configured;
        bool _checkingCatalog = true;
        bool _bigWorldAvailable;
        bool _mapOpen;
        bool _showChunks = true;
        Vector2? _clicked;
        Rect Panel => new Rect(12, 12, Mathf.Min(355, Screen.width - 24), 350);

        IEnumerator Start()
        {
            Controls.IsInputBlocked = p => Panel.Contains(new Vector2(p.x, Screen.height - p.y));
            Controls.MapClicked += p => _clicked = p;
            var check = Addressables.LoadResourceLocationsAsync(BigWorldAddress, typeof(WorldDefinition));
            yield return check;
            _bigWorldAvailable = check.Status == AsyncOperationStatus.Succeeded && check.Result.Count > 0;
            Addressables.Release(check);
            _checkingCatalog = false;
            if (_bigWorldAvailable)
            {
                 Load();
            }
            else
            {
                Debug.LogError("WORLD_STREAMING_FAILED: BigWorld catalog not found"); 
            }
               
        }

        void Load()
        {
            _mapOpen = true;
            _configured = null;
            _clicked = null;
            Controls.enabled = false;
            Stream.Open(BigWorldAddress);
        }

        void Update()
        {
            var world = Stream.World;
            if (!world || world == _configured)
                return;
            _configured = world;
            var bounds = world.WorldBounds;
            Controls.Configure(bounds, 4f, Mathf.Max(bounds.height, bounds.width) * 0.5f);
            Controls.FlyTo(bounds.center, 12f, 0f);
            Controls.enabled = true;
        }

        void OnGUI()
        {
            GUILayout.BeginArea(Panel, GUI.skin.box);
            GUILayout.Label("TILEMAP WORLD STREAMING");
            GUILayout.Label("BigWorld");
            GUILayout.Label(GetMapStatus());
            GUILayout.Label($"Visible {Stream.Visible}   Loading {Stream.Loading}   Queued {Stream.Queued}");
            GUILayout.Label($"Cached {Stream.Cached}/{Stream.CacheLimit}   Failed {Stream.Failed}");
            GUILayout.Label($"View chunks {Stream.ViewRange.min} – {Stream.ViewRange.max} (exclusive)");
            if (_clicked.HasValue)
                GUILayout.Label($"Map point {_clicked.Value:F1}");

            if (_bigWorldAvailable && !_mapOpen && GUILayout.Button("Open BigWorld"))
                Load();
            GUI.enabled = Stream.World;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Center"))
                Controls.FlyTo(Stream.World.WorldBounds.center, 12f);
            if (GUILayout.Button("Overview"))
                Controls.ShowWholeMap();
            if (GUILayout.Button("Jump"))
                Jump();
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Unload"))
            {
                Controls.enabled = false;
                _configured = null;
                _mapOpen = false;
                Stream.Close();
            }
            GUI.enabled = true;
            if (Stream.Error != null && GUILayout.Button("Retry loading"))
                Stream.Retry();
            _showChunks = GUILayout.Toggle(_showChunks, "Chunk boundaries in Scene View");
            GUILayout.Label("Drag / WASD to pan · wheel / pinch to zoom");
            GUILayout.EndArea();
        }

        string GetMapStatus()
        {
            if (_checkingCatalog)
                return "Looking for the BigWorld catalog…";
            if (!_bigWorldAvailable)
                return "Import BigWorld and run World Streaming > Prepare Demo.";
            if (!_mapOpen)
                return "Map unloaded";
            if (!string.IsNullOrEmpty(Stream.Error))
                return Stream.Error;
            if (Stream.World == null)
                return "Loading map catalog…";
            return Stream.FirstScreenReady ? "First view ready" : "Painting first view…";
        }

        void Jump()
        {
            var bounds = Stream.World.WorldBounds;
            bool left = Controls.ViewCenter.x < bounds.center.x;
            Controls.FlyTo(left ? bounds.max : bounds.min, 8f, 0f);
        }

        void OnDrawGizmos()
        {
            if (!_showChunks || Stream == null || Stream.World == null)
                return;
            var world = Stream.World;
            Vector2 size = Vector2.Scale(world.ChunkSize, world.CellSize);
            foreach (var entry in world.Chunks)
            {
                Vector2 min = world.WorldBounds.min + Vector2.Scale(entry.Id, size);
                Vector2 max = Vector2.Min(min + size, world.WorldBounds.max);
                Gizmos.color = Stream.ViewRange.Contains(entry.Id) ? Color.cyan : Color.gray;
                Gizmos.DrawWireCube((min + max) * 0.5f, max - min);
            }
        }


        IEnumerator WaitForView()
        {
            float deadline = Time.realtimeSinceStartup + 20f;
            while ((!Stream.FirstScreenReady || Stream.Loading > 0 || Stream.Queued > 0) &&
                Stream.Error == null && Time.realtimeSinceStartup < deadline)
                yield return null;
        }

        static void Fail(string reason)
        {
            Debug.LogError("WORLD_STREAMING_SMOKE_FAILED: " + reason);
            Application.Quit(1);
        }
    }
}
