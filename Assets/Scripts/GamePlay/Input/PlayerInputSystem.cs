using System;
using UnityEngine.EventSystems;
using Core;
using Framework;
using FrameSync;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GamePlay.Input
{
    /// <summary>将空格与地面点击转换为单位生成和定点移动命令。</summary>
    public class PlayerInputSystem : SubSystemBase
    {
        #region 属性
        
        public override SubSystemPriority Priority => SubSystemPriority.GameInputManager;

        /// <summary>按采集顺序发布本地玩家的操作命令。</summary>
        public event Action<InputCommand> CommandSubmitted;

        private Camera _camera;
        
        private readonly Plane _groundPlane = new Plane(Vector3.up, Vector3.zero);

        #endregion

        #region 生命周期
        
        public override void Init()
        {
            _camera = Camera.main;
        }
        
        /// <summary>采集并发布生成和地面移动命令。</summary>
        public override void Update(float deltaTime)
        {
            //键盘
            if (Keyboard.current != null && Keyboard.current.spaceKey.wasReleasedThisFrame)
                CommandSubmitted?.Invoke(new InputCommand { Type = CommandType.SpawnUnit });

            //鼠标
            var mouse = Mouse.current;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            if (mouse == null || _camera == null || !mouse.leftButton.wasPressedThisFrame) return;
            Ray ray = _camera.ScreenPointToRay(mouse.position.ReadValue());
            // 与 Y = 0 平面求交，平行于平面或交点在射线后方时忽略点击。
            if (_groundPlane.Raycast(ray, out float distance))
            {
                FixedPointVector3 target = FixedPointVector3.FromVector3(ray.GetPoint(distance));

                InputCommand inputCommand = new InputCommand
                {
                    Type = CommandType.MoveTo,
                    MoveToTarget = target,
                };
                CommandSubmitted?.Invoke(inputCommand);
                Debug.Log("[Client][PlayerInputSystem]点击位置："+target);
            }
        }

        public override void Destroy()
        {
            CommandSubmitted = null;
        }
        
        #endregion
    }
}
