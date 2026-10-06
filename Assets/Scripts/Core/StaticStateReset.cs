using EventProcess;
using Framework;
using Network.Diagnostics;
using Network.Server;
using UnityEngine;

namespace Core
{
    /// <summary>
    /// 编辑器"快速进入播放模式"的静态状态重置集中入口。
    ///
    /// 背景：Project Settings → Editor 勾选 Enter Play Mode Options 并 Disable Domain Reload 后，
    /// Unity 进入播放模式时不再重载脚本域，**静态字段不会自动重置**；跨 Play Mode 的残留会导致
    /// 单例拿不到实例、服务定位器持有已销毁子系统、日志串场等问题。
    /// 本类在每次进入播放模式前（SubsystemRegistration）统一清理这些静态状态。
    ///
    /// 【规范】新增任何静态可变状态，都必须在此登记一行重置调用——这里是唯一权威清单。
    /// （能被实例或子系统持有的状态就不要用 static，从源头减少登记项。）
    /// </summary>
    public static class StaticStateReset
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetAllStatics()
        {
            // MonoSingleton：_instance（防残留已销毁对象）/ _applicationIsQuitting（防误判"正在退出"）
            GameCore.ResetStatics();
            // 服务定位器：防残留上一次会话已销毁的子系统实例
            Global.Clear();
            // 网络日志静态队列：防上一次会话的日志串到本次
            DebugLogger.ClearAll();
            // 消息查看器静态缓冲（_entries）：**不清空**，改插一条会话分隔标记 ——
            // 抓包记录跨 Play 保留，多次会话可串联对照（Id 连续递增，可据此判断边界）
            NetMessageLog.MarkSessionStart();

            // 事件中心：静态 _hub 跨 Play Mode 残留，其中事件的监听器委托可能指向已销毁对象
            EventBus.Clear();
        }
    }
}
