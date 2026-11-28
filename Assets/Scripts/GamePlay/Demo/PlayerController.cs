using System;
using Framework;
using FrameSync;
using Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GamePlay.Units.Base
{
    /// <summary>
    /// 输入层：原始输入 → 语义命令（EnqueueCommand）。
    /// 输入来源用生成的包装类 <see cref="PlayerInputActions"/>（Assets/InputActions/InputSystem_Actions.cs，勿手改）：
    /// 其构造函数用内嵌 JSON（InputActionAsset.FromJson）新建运行时实例，**不引用 .inputactions 资产本身**。
    /// 这样输入状态不依赖编辑器资产实例——避免「禁用 Domain Reload（快速进播放）后输入偶发失效」
    /// （Unity 已知问题：Input System ISXB-469 / #10182，资产实例状态跨 Play 残留）。
    /// 采样方式为轮询：输入在渲染帧读取、由 GameSync 在固定逻辑帧统一打包发送，与帧同步的采样语义一致。
    /// </summary>
    public class PlayerController:MonoBehaviour
    {
        private PlayerInputActions _input;

        GameSync _gameSync;

        private void Awake()
        {
            // 每次进入播放模式都新建一份运行时副本，退出时 Dispose（见 OnDestroy）
            _input = new PlayerInputActions();
            _input.Player.Enable();
        }

        private void Start()
        {
            if (!Global.TryGet(out _gameSync))
            {
                Debug.LogError("[Client][PlayerController]获取GameSync子系统错误");
                return;
            }
        }

        private void OnDestroy()
        {
            _input?.Dispose();
        }

        private void Update()
        {
            if (_gameSync == null) return;

            // 输入语义化：键盘方向 → MoveDirection 语义命令（每帧由 GameSync 统一打包发送）
            // 轮询采样：读当前值即可，按住持续、松开自然归零（无需依赖 InputSystem 的"值不变不回调"）
            Vector2 move = _input.Player.Move.ReadValue<Vector2>();
            _gameSync.EnqueueCommand(new InputCommand
            {
                Type = CommandType.MoveDirection,
                MoveDirection = FixedPointVector3.FromFloat(move.x, 0, move.y)
            });

            // E 键上下文交互（协作搬运 demo：拾取/放下）——事件型命令，按下瞬间发送
            if (_input.Player.Interact.WasPressedThisFrame())
            {
                _gameSync.EnqueueCommand(new InputCommand { Type = CommandType.Interact });
            }
        }
    }
}
