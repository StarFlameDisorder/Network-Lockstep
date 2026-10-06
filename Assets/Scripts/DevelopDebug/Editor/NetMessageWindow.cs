using System;
using System.Collections.Generic;
using System.IO;
using Network.Diagnostics;
using UnityEditor;
using UnityEngine;

namespace DevelopDebug
{
    /// <summary>
    /// 网络消息查看器（Editor 窗口）：实时查看客户端/服务端的收发报文，按 proto 解析为可读 JSON。
    ///
    /// 数据源：<see cref="NetMessageLog"/>（运行时只存原始字节，解析在展示时惰性进行并限流）。
    /// 打开：菜单 `Tools → 网络消息查看器`。
    /// 用法：先勾选左上角「记录」，再起服 / 连接 / 操作。
    /// 过滤为**级联组合**（同时生效）：记录方 → 方向 → 通道 → 查找关键字。
    /// 可暂停视图（定格当前画面）与导出。
    ///
    /// 查找关键字是在**解析后的完整 JSON 文本**里搜索（大小写不敏感），所以类型名、字段名、
    /// 字段值都能命中，例如：`LobbySync`、`frameId`、`Alice`、`MoveDirection`。
    ///
    /// 说明：单进程测试（服务端内嵌 + 客户端）时同一条消息会被记录两次（客户端发出 / 服务端收到），
    /// 列表中以 `[Cli]` `[Srv]` 标签区分记录方 —— 先按记录方筛出某一端，再按方向筛出该端的收发。
    /// 方向是**绝对方向**：`C->S` = 客户端发出 / 服务端收到；`S->C` = 服务端发出 / 客户端收到。
    /// </summary>
    public class NetMessageWindow : EditorWindow
    {
        /// <summary>每帧最多惰性解析的条数（避免一次打开窗口解析上千条卡顿）</summary>
        private const int DecodeBudgetPerFrame = 8;

        /// <summary>带查找关键字时提高解析预算，让过滤结果更快收敛</summary>
        private const int DecodeBudgetSearching = 50;

        private bool _follow = true;        // 视图自动跟随最新
        private int _sideFilter;            // 0=全部 1=客户端 2=服务端
        private int _dirFilter;             // 0=全部 1=C->S 2=S->C（绝对方向）
        private int _chFilter;              // 0=全部 1=TCP 2=KCP
        private string _searchFilter = "";  // 在解析后的完整 JSON 里搜索（类型名/字段名/字段值）
        private int _selectedId = -1;

        private Vector2 _listScroll;
        private Vector2 _detailScroll;
        private readonly List<NetMessageLog.Entry> _view = new();
        private string _exportInfo = "";

        [MenuItem("Tools/网络消息查看器")]
        public static void Open()
        {
            var win = GetWindow<NetMessageWindow>("网络消息");
            win.Show();

            // 兜底：窗口被拖到屏幕外 / 尺寸异常时，拉回主窗口可见区域，
            // 避免"窗口找不回来"（只能靠 Window → Layouts → Default 重置布局）。
            Rect main = EditorGUIUtility.GetMainWindowPosition();
            Rect pos = win.position;
            bool offscreen = pos.xMax < main.x || pos.yMax < main.y
                          || pos.x > main.xMax || pos.y > main.yMax;
            if (offscreen || pos.width < 200f || pos.height < 150f)
            {
                win.position = new Rect(main.x + 120f, main.y + 120f, 620f, 420f);
            }

            win.Focus();
        }

        private void OnInspectorUpdate()
        {
            if (_follow && NetMessageLog.Enabled) Repaint();
        }

        private void OnGUI()
        {
            // IMGUI 每次重绘会跑两个 pass（Layout → Repaint），二者必须产生**完全相同的控件序列**。
            // 因此依赖数据的刷新（快照 / 过滤 / 限流解析）只在 Layout pass 做：
            // 若每个 pass 都刷新，pending 与条目数会在两 pass 之间变化，
            // 工具栏里的条件控件（如"待解析 N"）就会时有时无 → 抛
            // "Getting control N's position in a group with only N controls"。
            if (Event.current.type == EventType.Layout)
            {
                _view.Clear();
                _view.AddRange(NetMessageLog.Snapshot());

                CapAndFilter();
                DecodeLimited();
            }

            DrawToolbar();
            DrawList();
            DrawDetail();
        }

        #region 工具栏

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            bool enabled = NetMessageLog.Enabled;
            NetMessageLog.Enabled = GUILayout.Toggle(enabled, "记录", EditorStyles.toolbarButton, GUILayout.Width(50));

            NetMessageLog.LogToConsole = GUILayout.Toggle(NetMessageLog.LogToConsole, "输出 Console",
                EditorStyles.toolbarButton, GUILayout.Width(90));

            // 按钮显示"暂停视图"，勾选 = 暂停（不跟随最新）
            bool paused = !_follow;
            paused = GUILayout.Toggle(paused, "暂停视图", EditorStyles.toolbarButton, GUILayout.Width(70));
            _follow = !paused;

            if (GUILayout.Button("清空", EditorStyles.toolbarButton, GUILayout.Width(50)))
            {
                NetMessageLog.Clear();
                _selectedId = -1;
            }

            if (GUILayout.Button("导出", EditorStyles.toolbarButton, GUILayout.Width(50)))
                Export();

            GUILayout.FlexibleSpace();

            // 注意：这两个标签**必须每次调用**（内容为空即可）——
            // IMGUI 的 Layout / Repaint 两 pass 要求控件序列完全一致，
            // 而 _exportInfo（导出后才非空）与 pending（解析进度）都可能变化，
            // 用 if 包住会让两 pass 的控件数不等，触发同样的 GUILayout 异常。
            GUILayout.Label(string.IsNullOrEmpty(_exportInfo) ? string.Empty : _exportInfo,
                EditorStyles.miniLabel);

            int pending = CountUnparsed();
            GUILayout.Label(pending > 0 ? $"待解析 {pending}" : string.Empty,
                EditorStyles.miniLabel, GUILayout.Width(80));

            GUILayout.Label($"共 {_view.Count} 条", EditorStyles.miniLabel, GUILayout.Width(70));
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            // 级联筛选：先记录方（客户端/服务端），再方向（该端的收发）
            _sideFilter = EditorGUILayout.Popup(_sideFilter,
                new[] { "记录方:全部", "记录方:客户端", "记录方:服务端" },
                EditorStyles.toolbarPopup, GUILayout.Width(105));
            _dirFilter = EditorGUILayout.Popup(_dirFilter,
                new[] { "方向:全部", "方向:C->S", "方向:S->C" },
                EditorStyles.toolbarPopup, GUILayout.Width(95));
            _chFilter = EditorGUILayout.Popup(_chFilter,
                new[] { "通道:全部", "通道:TCP", "通道:KCP" },
                EditorStyles.toolbarPopup, GUILayout.Width(85));

            GUILayout.Label("查找:", EditorStyles.miniLabel, GUILayout.Width(32));
            _searchFilter = GUILayout.TextField(_searchFilter ?? "", EditorStyles.toolbarTextField,
                GUILayout.ExpandWidth(true));

            EditorGUILayout.EndHorizontal();
        }

        #endregion

        #region 过滤 / 解析限流

        private void CapAndFilter()
        {
            // 会话分隔标记始终保留：它是"哪一段属于哪次 Play"的唯一线索，不该被任何过滤器筛掉
            // ① 记录方（本进程角色：客户端 / 服务端）
            if (_sideFilter != 0)
            {
                var side = _sideFilter == 1 ? NetSide.Client : NetSide.Server;
                for (int i = _view.Count - 1; i >= 0; i--)
                {
                    if (_view[i].IsSessionMark) continue;
                    if (_view[i].Side != side) _view.RemoveAt(i);
                }
            }

            // ② 方向（绝对方向：C->S = 客户端发出 / 服务端收到）
            if (_dirFilter != 0)
            {
                bool keepC2S = _dirFilter == 1;
                for (int i = _view.Count - 1; i >= 0; i--)
                {
                    if (_view[i].IsSessionMark) continue;
                    if (NetMessageLog.IsClientToServer(_view[i]) != keepC2S) _view.RemoveAt(i);
                }
            }

            // ③ 通道
            if (_chFilter != 0)
            {
                var ch = _chFilter == 1 ? NetChannel.Tcp : NetChannel.Kcp;
                for (int i = _view.Count - 1; i >= 0; i--)
                {
                    if (_view[i].IsSessionMark) continue;
                    if (_view[i].Channel != ch) _view.RemoveAt(i);
                }
            }

            // ④ 查找关键字：在**解析后的完整 JSON** 中搜索 → 类型名、字段名、字段值都能命中
            //    未解析的条目先保留（不 Remove），由 DecodeLimited 逐帧解析后再判定，
            //    因此输入关键字后列表会"渐进收敛"（工具栏显示"待解析 N"）。
            if (!string.IsNullOrEmpty(_searchFilter))
            {
                string key = _searchFilter.Trim();
                for (int i = _view.Count - 1; i >= 0; i--)
                {
                    if (_view[i].IsSessionMark) continue;
                    string text = _view[i].Readable;
                    if (text == null) continue;
                    if (text.IndexOf(key, StringComparison.OrdinalIgnoreCase) < 0)
                        _view.RemoveAt(i);
                }
            }
        }

        /// <summary>统计尚未解析的条目数（用于提示过滤收敛进度）</summary>
        private int CountUnparsed()
        {
            int n = 0;
            for (int i = 0; i < _view.Count; i++)
            {
                if (_view[i].Readable == null) n++;
            }
            return n;
        }

        /// <summary>按帧限流解析未解析条目，逐步补齐可读文本（避免一次性卡顿）</summary>
        private void DecodeLimited()
        {
            int budget = string.IsNullOrEmpty(_searchFilter) ? DecodeBudgetPerFrame : DecodeBudgetSearching;
            for (int i = 0; i < _view.Count && budget > 0; i++)
            {
                if (_view[i].Readable == null)
                {
                    NetMessageLog.Decode(_view[i]);
                    budget--;
                }
            }
        }

        #endregion

        #region 列表 / 详情

        private void DrawList()
        {
            float listHeight = Mathf.Max(120f, position.height * 0.55f);
            EditorGUILayout.BeginVertical(GUILayout.Height(listHeight));
            _listScroll = EditorGUILayout.BeginScrollView(_listScroll, GUILayout.ExpandHeight(true));

            // 最新的在下面（更符合"消息流"直觉）
            for (int i = 0; i < _view.Count; i++)
            {
                var e = _view[i];

                // 会话分隔标记：画一条横线（不可选中），区分多次「进入播放模式」的记录
                if (e.IsSessionMark)
                {
                    GUILayout.Space(3f);
                    var line = GUILayoutUtility.GetRect(0f, 1f, GUILayout.ExpandWidth(true));
                    EditorGUI.DrawRect(line, new Color(0.5f, 0.5f, 0.5f, 0.6f));
                    EditorGUILayout.LabelField(NetMessageLog.Summary(e), EditorStyles.centeredGreyMiniLabel);
                    GUILayout.Space(3f);
                    continue;
                }

                bool selected = e.Id == _selectedId;
                string label = NetMessageLog.Summary(e);

                var style = selected ? EditorStyles.boldLabel : EditorStyles.label;
                if (GUILayout.Button(label, style, GUILayout.ExpandWidth(true)))
                    _selectedId = e.Id;
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawDetail()
        {
            EditorGUILayout.LabelField("详情（proto → JSON）", EditorStyles.boldLabel);

            NetMessageLog.Entry sel = null;
            for (int i = 0; i < _view.Count; i++)
            {
                if (_view[i].Id == _selectedId) { sel = _view[i]; break; }
            }

            if (sel == null)
            {
                EditorGUILayout.HelpBox("在上方列表点选一条消息查看解析结果", MessageType.Info);
                return;
            }

            _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll, GUILayout.ExpandHeight(true));
            string text = NetMessageLog.Decode(sel);
            EditorGUILayout.TextArea(text, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        #endregion

        private void Export()
        {
            try
            {
                string dir = Path.Combine(Application.dataPath, "..", "Logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, $"NetLog_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
                NetMessageLog.Export(path);
                _exportInfo = "已导出: " + Path.GetFileName(path);
                Debug.Log($"[NetMessageWindow] 已导出网络日志: {path}");
            }
            catch (Exception ex)
            {
                _exportInfo = "导出失败";
                Debug.LogError($"[NetMessageWindow] 导出失败: {ex.Message}");
            }
        }
    }
}
