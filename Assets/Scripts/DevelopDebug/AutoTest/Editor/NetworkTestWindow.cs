using Core;
using FrameSync;
using Network.Client;
using UnityEditor;
using UnityEngine;

namespace DevelopDebug
{
    /// <summary>播放期间通过普通面板按钮调用测试，避免依赖原生菜单交互。</summary>
    public sealed class NetworkTestWindow : EditorWindow
    {
        private Vector2 _scroll;

        /// <summary>打开可停靠的运行时测试面板。</summary>
        [MenuItem("Tools/运行时测试/打开测试面板", false, 0)]
        public static void Open()
        {
            var window = GetWindow<NetworkTestWindow>("运行时测试");
            window.minSize = new Vector2(360, 300);
            window.Show();
        }

        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("建议在 Play 前打开并停靠此面板，播放中使用下方按钮。Tools 子菜单保留供程序调用；手动展开原生菜单可能暂停编辑器更新。", MessageType.Info);
            if (!Application.isPlaying)
            {
                EditorGUILayout.LabelField("请进入 Play 并等待双端自动联机完成。");
                return;
            }

            using var scroll = new EditorGUILayout.ScrollViewScope(_scroll);
            _scroll = scroll.scrollPosition;
            var core = FindAnyObjectByType<GameCore>();
            var input = FindAnyObjectByType<NetworkInputTest>();
            EditorGUILayout.LabelField("双端预设移动", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(input == null || !input.CanRun))
                if (GUILayout.Button("开始双端预设移动")) NetworkInputTest.Run();
            using (new EditorGUI.DisabledScope(input == null || !input.CanCancel))
                if (GUILayout.Button("取消双端输入测试")) NetworkInputTest.Cancel();

            if (input != null)
            {
                EditorGUILayout.LabelField(input.LocalSummary);
                EditorGUILayout.LabelField(input.PeerSummary);
                EditorGUILayout.LabelField(input.SequenceSummary, EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField(input.HashSummary, EditorStyles.wordWrappedLabel);
                if (!string.IsNullOrEmpty(input.Result))
                    EditorGUILayout.LabelField(input.Result, EditorStyles.wordWrappedLabel);
            }
            else EditorGUILayout.LabelField("未找到输入驱动，请检查当前实例的 Host / Client 标签。");

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("本端帧推进", EditorStyles.boldLabel);
            bool ready = core != null && core.GameSync != null && core.GameClient != null
                && core.GameSync.GetStatus() == GameStatus.Started
                && core.GameClient.State == GameClient.ConnectionState.Connected;
            bool running = FindAnyObjectByType<NetworkStartupTest>() != null;
            using (new EditorGUI.DisabledScope(!ready || running))
                if (GUILayout.Button(running ? "本端检查运行中" : "检查本端帧推进")) NetworkStartupTest.Run();
            EditorGUILayout.HelpBox("预设移动严格发送并核对 60 正向＋60 反向＋30 停止，同时检查双端同帧哈希和往返前后哈希。两端序列起始世界帧可不同；不测试重连。", MessageType.None);
        }
    }
}
