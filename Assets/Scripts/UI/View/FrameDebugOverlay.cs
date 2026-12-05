using System.Text;
using Core;
using Network.Server;
using UnityEngine;

namespace UI.View
{
    /// <summary>绘制本地帧同步、服务端房间及近期网络日志的只读叠层。</summary>
    public sealed class FrameDebugOverlay : MonoBehaviour
    {
        private GameCore _core;
        private float _nextRefresh;
        private string _local, _server, _logs;
        private GUIStyle _style;

        /// <summary>绑定当前对局的网络子系统，默认隐藏。</summary>
        public void Initialize(GameCore core)
        {
            _core = core;
            enabled = false;
        }

        private void OnEnable() => _nextRefresh = 0;

        private void Update()
        {
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;

            var client = _core.GameClient;
            var room = client.Room;
            var sync = _core.GameSync;
            string phase = room.IsRunning ? "运行中" : room.ParticipantNames.Count > 0 ? "等待开局" : "未入房";
            _local = $"本地  ·  {client.State}\n房间  {phase}    人数  {room.ParticipantNames.Count}\n"
                + $"已收服务端帧  {sync.LatestServerFrameId}\n本端执行帧  {sync.LastExecutedFrameId}\n"
                + $"发送序号  {sync.SendSeq}    缓冲帧  {sync.BufferedFrameCount}";

            var host = _core.GameServer;
            if (host.IsRunning)
            {
                var lines = new StringBuilder($"服务端  ·  已开服\n服务端帧  {host.Room.ServerFrameId}");
                foreach (var player in host.Room.Players)
                    lines.Append($"\n{player.Name}  {(player.Online ? "在线" : "离线")}    输入队列  {player.InputQueueCount}");
                _server = lines.ToString();
            }
            else
            {
                _server = "服务端  ·  本机未开服";
            }

            var messages = DebugLogger.GetRecentMessages();
            _logs = messages.Length == 0 ? "近期日志  ·  暂无" : "近期日志\n" + string.Join("\n", messages);
        }

        private void OnGUI()
        {
            // 仅参与重绘，使鼠标事件继续传给场景和操作面板。
            if (Event.current.type != EventType.Repaint || _local == null) return;
            _style ??= new GUIStyle(GUI.skin.label)
            {
                fontSize = 15, richText = false, wordWrap = false,
                clipping = TextClipping.Clip, padding = new RectOffset(8, 8, 5, 5),
                normal = { textColor = Color.white }
            };

            const float margin = 8;
            float width = Mathf.Min(400, (Screen.width - 3 * margin) / 2);
            float maxHeight = Screen.height * 0.52f;
            DrawBlock(_local, margin, margin, width, maxHeight);
            DrawBlock(_server, Screen.width - margin - width, margin, width, maxHeight);
            float logWidth = Screen.width - 2 * margin;
            float logHeight = Mathf.Min(Screen.height * 0.4f, _style.CalcHeight(new GUIContent(_logs), logWidth));
            DrawBlock(_logs, margin, Screen.height - margin - logHeight, logWidth, logHeight);
        }

        private void DrawBlock(string text, float x, float y, float width, float maxHeight)
        {
            var content = new GUIContent(text);
            float height = Mathf.Min(maxHeight, _style.CalcHeight(content, width));
            var rect = new Rect(x, y, width, height);
            var color = GUI.color;
            GUI.color = new Color(0.04f, 0.06f, 0.09f, 0f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = color;
            GUI.Label(rect, content, _style);
        }
    }
}
