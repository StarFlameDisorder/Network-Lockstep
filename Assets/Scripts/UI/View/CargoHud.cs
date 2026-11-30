using FrameSync;
using Framework;
using GamePlay.Demo;
using GamePlay.Units.Base;
using UnityEngine;

namespace UI.View
{
    /// <summary>
    /// 协作搬运 demo 简易 HUD（OnGUI，零场景/UI 资源依赖）：
    /// 计分（已送达/目标）+ 操作提示 + 完成提示。
    /// 由搬运场景创建和绑定，仅在游戏进行中显示。
    /// </summary>
    public class CargoHud : MonoBehaviour
    {
        private CargoDemoSceneManager _scene;
        private GameSync _sync;

        /// <summary>绑定本 HUD 所显示的搬运场景。</summary>
        public void Bind(CargoDemoSceneManager scene)
        {
            _scene = scene;
            Global.TryGet(out _sync);
        }

        private void OnGUI()
        {
            // 仅游戏中显示（大厅/暂停不显示）
            if (_scene == null || _sync == null || _sync.GetStatus() != GameStatus.Started) return;

            if (_scene.Items.Count == 0) return;

            int delivered = _scene.DeliveredTotal;
            int target = CargoConfig.DeliverTarget;
            
            GUILayout.BeginArea(new Rect(10, 50, 280, 90));
            GUILayout.Label($"<size=22><b>搬运: {delivered}/{target}</b></size>");
            if (delivered >= target)
                GUILayout.Label("<size=16><color=green><b>任务完成！</b></color></size>");
            else
                GUILayout.Label("提示: WASD 移动 | E 拾取/放置 | 火车处送达");
            GUILayout.EndArea();
        }
    }
}
