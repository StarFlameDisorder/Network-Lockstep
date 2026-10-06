using System;
using System.Collections.Generic;
using System.Text;
using Google.Protobuf;
using SyncMessage;
using UnityEngine;

namespace Network.Diagnostics
{
    /// <summary>本进程在网络中的角色</summary>
    public enum NetSide { Client, Server }

    /// <summary>消息流向（相对本进程）</summary>
    public enum NetDir { Send, Receive }

    /// <summary>传输通道</summary>
    public enum NetChannel { Tcp, Kcp }

    /// <summary>
    /// 网络消息记录器（调试工具）：抓取收发报文**原始字节**，按 proto 惰性解析为可读 JSON。
    ///
    /// 设计要点：
    /// - **默认关闭**：`Enabled=false` 时 `Record` 立即返回，零开销；
    /// - **网络线程零解析**：只存原始字节 + 元数据（时间/方向/通道/大小），
    ///   Parse/ToString 推迟到"查看时"（Editor 窗口 / Console），不影响帧同步性能；
    /// - **线程安全**：服务端收包在网络线程调用，内部用锁保护环形缓冲；
    /// - **类型判定**：消息类型由"谁发出的"决定 —— 客户端发出必为 `ClientMessage`，
    ///   服务端发出必为 `ServerMessage`，无需猜测。
    /// - **跨播放模式保留**：编辑器关闭 Domain Reload（快速进播放）时**不清空**，
    ///   改由 <see cref="MarkSessionStart"/> 插入会话分隔标记 —— 多次 Play 的记录可串联对照。
    /// </summary>
    public static class NetMessageLog
    {
        /// <summary>总开关（默认关闭；由 Editor 窗口或代码打开）</summary>
        public static bool Enabled;

        /// <summary>是否同时打印到 Console（默认关闭，避免刷屏）</summary>
        public static bool LogToConsole;

        /// <summary>最多保留的条目数（超出后淘汰最旧的）</summary>
        public static int MaxEntries = 500;

        /// <summary>一条网络消息记录（原始字节 + 元数据 + 惰性解析缓存）</summary>
        public class Entry
        {
            public int Id;
            public long TimeMs;             // Unix 毫秒
            public NetSide Side;            // 记录方所在进程角色
            public NetDir Dir;              // 相对记录方的流向
            public NetChannel Channel;
            public uint Peer;               // 相关的 clientId（服务端侧=对端；客户端侧=自己）
            public byte[] Raw;              // 原始 protobuf 消息体
            public string Readable;         // 惰性解析结果（JSON）
            public string TypeName;         // 惰性解析出一级消息类型名（列表摘要用）
            public bool DecodeFailed;
            public bool IsSessionMark;      // 会话分隔标记（非真实报文：Raw 为 null，仅用于区分多次 Play）
        }

        private static readonly List<Entry> _entries = new();
        private static readonly object _lock = new();
        private static int _nextId = 1;

        /// <summary>
        /// 记录一条消息（可在网络线程调用）。
        /// `Enabled=false` 时直接在入口返回，不产生任何分配与解析。
        /// </summary>
        public static void Record(NetSide side, NetDir dir, NetChannel channel, uint peer, byte[] data)
        {
            if (!Enabled || data == null) return;

            var e = new Entry
            {
                Id = _nextId++,
                TimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Side = side,
                Dir = dir,
                Channel = channel,
                Peer = peer,
                Raw = data
            };

            lock (_lock)
            {
                _entries.Add(e);
                if (_entries.Count > MaxEntries)
                    _entries.RemoveRange(0, _entries.Count - MaxEntries);
            }

            if (LogToConsole) Debug.Log(Format(e, false));
        }

        /// <summary>取当前记录快照（副本，供 Editor 窗口遍历）</summary>
        public static List<Entry> Snapshot()
        {
            lock (_lock) return new List<Entry>(_entries);
        }

        /// <summary>清空记录（含会话分隔标记）</summary>
        public static void Clear()
        {
            lock (_lock) _entries.Clear();
        }

        /// <summary>
        /// 插入一条「会话分隔」标记（**不**清空历史）。
        /// 由 `Core.StaticStateReset` 在每次进入播放模式前调用：快速进播放模式下记录跨 Play 保留，
        /// 靠这条标记区分哪一段属于哪次会话（Id 连续递增，也可据此判断边界）；
        /// 与 `DebugLogger.ClearAll()` 的清空策略不同——抓包记录的价值在于**前后对照**。
        /// </summary>
        public static void MarkSessionStart()
        {
            var e = new Entry
            {
                Id = _nextId++,
                TimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                IsSessionMark = true,
                Readable = "（会话分隔：以下为本次进入播放模式后的记录）"   // 预置，避免被"未解析"统计与搜索过滤误判
            };

            lock (_lock)
            {
                _entries.Add(e);
                if (_entries.Count > MaxEntries)
                    _entries.RemoveRange(0, _entries.Count - MaxEntries);
            }
        }

        /// <summary>
        /// 惰性解析：按 proto 反序列化并转可读 JSON，结果缓存在 Entry 上（重复调用不重复解析）。
        /// </summary>
        public static string Decode(Entry e)
        {
            if (e.Readable != null) return e.Readable;

            // 会话分隔标记没有报文可解析
            if (e.IsSessionMark)
            {
                e.Readable = "（会话分隔：以下为本次进入播放模式后的记录）";
                return e.Readable;
            }

            try
            {
                // 消息类型由"发出方"决定：客户端发出 = ClientMessage，服务端发出 = ServerMessage
                bool fromClient = (e.Side == NetSide.Client && e.Dir == NetDir.Send)
                               || (e.Side == NetSide.Server && e.Dir == NetDir.Receive);

                if (fromClient)
                {
                    var msg = ClientMessage.Parser.ParseFrom(e.Raw);
                    e.TypeName = msg.ContentCase == ClientMessage.ContentOneofCase.None
                        ? "(空/keepAlive)" : msg.ContentCase.ToString();
                    e.Readable = msg.ToString();
                }
                else
                {
                    var msg = ServerMessage.Parser.ParseFrom(e.Raw);
                    e.TypeName = msg.KeepAlive ? "KeepAlive" : msg.ContentCase.ToString();
                    e.Readable = msg.ToString();
                }
            }
            catch (Exception ex)
            {
                e.DecodeFailed = true;
                e.TypeName = "(解析失败)";
                e.Readable = $"解析失败: {ex.Message}\n原始字节({e.Raw.Length}B): {BitConverter.ToString(e.Raw)}";
            }

            return e.Readable;
        }

        /// <summary>
        /// 是否为「客户端 → 服务端」方向的报文（**绝对方向**，与记录方角色无关）：
        /// 客户端发出、服务端收到 —— 都算 C->S。
        /// </summary>
        public static bool IsClientToServer(Entry e)
        {
            return (e.Side == NetSide.Client) == (e.Dir == NetDir.Send);
        }

        /// <summary>
        /// 单行摘要（列表显示用）。**不触发解析**——未解析时类型显示为 `…`，
        /// 由展示方按帧限流调用 <see cref="Decode"/> 逐步补齐。
        /// 会话分隔标记返回一条分割线形式的文本。
        /// </summary>
        public static string Summary(Entry e)
        {
            string time = DateTimeOffset.FromUnixTimeMilliseconds(e.TimeMs).ToLocalTime().ToString("HH:mm:ss.fff");

            if (e.IsSessionMark)
                return $"──────────  新会话 {time}  #{e.Id}  ──────────";

            // 记录方短标签：单进程（服务端+客户端同进程）时用于区分同方向的两条记录
            string side = e.Side == NetSide.Client ? "Cli" : "Srv";
            string dir = IsClientToServer(e) ? "C->S" : "S->C";
            return $"{time} #{e.Id} [{side}] {dir} {e.Channel} {e.Raw.Length}B {e.TypeName ?? "…"}";
        }

        /// <summary>格式化一条记录（Console 输出；full=false 时截断超长消息）</summary>
        public static string Format(Entry e, bool full)
        {
            if (e.IsSessionMark) return $"[Net] {Summary(e)}";

            string text = Decode(e);
            const int Limit = 1200;
            if (!full && text.Length > Limit)
                text = text.Substring(0, Limit) + $"…(已截断，共 {text.Length} 字符)";
            return $"[Net] {Summary(e)} (记录方={e.Side} peer={e.Peer})\n{text}";
        }

        /// <summary>导出全部记录到文本文件（每行摘要 + 可读 JSON），返回文件路径</summary>
        public static string Export(string path)
        {
            var list = Snapshot();
            var sb = new StringBuilder();
            foreach (var e in list)
            {
                sb.AppendLine(Summary(e));
                if (!e.IsSessionMark) sb.AppendLine(Decode(e));
                sb.AppendLine(new string('-', 60));
            }
            System.IO.File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            return path;
        }
    }
}
