using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace WorldStreaming.Editor
{
    public sealed class MapChunkBakerWindow : EditorWindow
    {
        [SerializeField] WorldAuthoring _source;
        [SerializeField] bool _overwritePrefabs = true;
        Vector2 _scroll;
        string _tileSummary;
        string _prefabSummary;
        string _message;
        MessageType _messageType;

        [MenuItem("World Streaming/Map Chunk Baker", false, 0)]
        public static void Open()
        {
            var window = GetWindow<MapChunkBakerWindow>(true, "Map Chunk Baker");
            window.minSize = new Vector2(510, 440);
            window.SelectSource();
            window.Show();
        }

        void OnEnable()
        {
            EditorSceneManager.activeSceneChangedInEditMode += OnSceneChanged;
            SelectSource();
        }

        void OnDisable() => EditorSceneManager.activeSceneChangedInEditMode -= OnSceneChanged;

        void OnSceneChanged(Scene previous, Scene next)
        {
            _source = null;
            SelectSource();
            ResetResults();
            Repaint();
        }

        void SelectSource()
        {
            var selected = Selection.activeGameObject;
            var source = selected ? selected.GetComponentInParent<WorldAuthoring>() : null;
            if (!source && !_source)
            {
                var scene = SceneManager.GetActiveScene();
                if (scene.IsValid() && scene.isLoaded)
                {
                    var sources = scene.GetRootGameObjects()
                        .SelectMany(root => root.GetComponentsInChildren<WorldAuthoring>()).ToArray();
                    if (sources.Length == 1)
                        source = sources[0];
                }
            }
            if (source && source != _source)
            {
                _source = source;
                ResetResults();
            }
        }

        void OnGUI()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("请退出 Play Mode 后再进行地图分块。", MessageType.Info);
                return;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            DrawContents();
            EditorGUILayout.EndScrollView();
        }

        void DrawContents()
        {
            EditorGUI.BeginChangeCheck();
            _source = (WorldAuthoring)EditorGUILayout.ObjectField(
                "制作用地图", _source, typeof(WorldAuthoring), true);
            if (EditorGUI.EndChangeCheck())
                ResetResults();

            if (!_source || !_source.gameObject.scene.IsValid() || !_source.gameObject.scene.isLoaded)
            {
                EditorGUILayout.HelpBox("打开制作用地图场景，选择场景中的 WorldAuthoring 组件。", MessageType.Info);
                return;
            }

            using var serialized = new SerializedObject(_source);
            serialized.Update();
            EditorGUILayout.PropertyField(serialized.FindProperty(nameof(WorldAuthoring.Grid)), new GUIContent("Grid Root"));
            EditorGUILayout.PropertyField(serialized.FindProperty(nameof(WorldAuthoring.ChunkSize)), new GUIContent("块尺寸（格）"));
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Tile 分块", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serialized.FindProperty(nameof(WorldAuthoring.TileSubfolder)), new GUIContent("Tile 输出子目录"));
            DrawPath(WorldBaker.TileFolder(_source));
            bool previewTiles = GUILayout.Button("预览 Tile 分块");
            if (!string.IsNullOrEmpty(_tileSummary))
                EditorGUILayout.LabelField(_tileSummary);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Prefab 分块", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serialized.FindProperty(nameof(WorldAuthoring.Props)), new GUIContent("装饰物根节点"));
            EditorGUILayout.PropertyField(serialized.FindProperty(nameof(WorldAuthoring.PrefabSubfolder)), new GUIContent("Prefab 输出子目录"));
            DrawPath(WorldBaker.PrefabFolder(_source));
            _overwritePrefabs = EditorGUILayout.ToggleLeft("覆盖已有 Prefab", _overwritePrefabs);
            bool previewPrefabs = GUILayout.Button("预览 Prefab 分块");
            if (!string.IsNullOrEmpty(_prefabSummary))
                EditorGUILayout.LabelField(_prefabSummary);
            if (serialized.ApplyModifiedProperties())
                ResetResults();
            if (previewTiles)
                PreviewTiles();
            if (previewPrefabs)
                PreviewPrefabs();

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox("预览统计当前分块。保存时重新读取场景，将 Tile、Prefab、目录和 Addressables 分组一起写入。子目录留空时使用地图输出目录。", MessageType.Info);
            if (GUILayout.Button("烘焙并保存分组数据", GUILayout.Height(30)))
                SaveGroups();
            if (!string.IsNullOrEmpty(_message))
                EditorGUILayout.HelpBox(_message, _messageType);
        }

        static void DrawPath(string path) =>
            EditorGUILayout.SelectableLabel(path, EditorStyles.miniLabel, GUILayout.Height(EditorGUIUtility.singleLineHeight));

        void PreviewTiles() => Run(() =>
        {
            _tileSummary = null;
            var plan = WorldBaker.PlanTiles(_source);
            _tileSummary = $"{plan.Chunks.Count} 块 · {plan.Layers.Length} 层 · {plan.CellCount:N0} 个瓦片";
        });

        void PreviewPrefabs() => Run(() =>
        {
            _prefabSummary = null;
            var plan = WorldBaker.PlanPrefabs(_source);
            _prefabSummary = $"{plan.Count} 块 · {plan.Values.Sum(items => items.Count):N0} 个装饰物";
        });

        void SaveGroups() => Run(() =>
        {
            EditorUtility.DisplayProgressBar("Map Chunk Baker", "正在烘焙地图并登记 Addressables 分组", 0.5f);
            var catalog = WorldBaker.Bake(_source, _overwritePrefabs);
            _tileSummary = _prefabSummary = null;
            _message = $"已保存 {catalog.Chunks.Length} 个地图块。目录地址为 world/{_source.WorldId}/catalog。";
            _messageType = MessageType.Info;
        });

        void Run(Action action)
        {
            _message = null;
            try
            {
                action();
            }
            catch (Exception error)
            {
                _message = error.Message;
                _messageType = MessageType.Error;
                Debug.LogException(error, _source);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        void ResetResults()
        {
            _tileSummary = _prefabSummary = _message = null;
        }
    }
}
