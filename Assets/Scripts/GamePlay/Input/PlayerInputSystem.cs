using System;
using Core;
using Framework;
using FrameSync;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GamePlay.Input
{
    /// <summary>将本地玩家的鼠标、键盘和 UI 输入解释为有序的组操作与组指挥。</summary>
    public class PlayerInputSystem : SubSystemBase
    {
        #region 属性
        
        public override SubSystemPriority Priority => SubSystemPriority.GameInputManager;

        /// <summary>向本地订阅者提交玩家 ID 和对应的操作命令。</summary>
        public event Action<int, InputCommand> CommandSubmitted;

        private int playerId;
        private Mouse  _mouse;
        private Camera _camera;
        
        private readonly Plane _groundPlane = new Plane(Vector3.up, Vector3.zero);

        #endregion

        #region 生命周期
        
        public override void Init()
        {
            _mouse = Mouse.current;
            _camera = Camera.main;
            //TODO:玩家id获取
            playerId = 1;
        }
        
        /// <summary>采集输入，识别命中的单位或地面，并按发生顺序提交命令。</summary>
        public override void Update(float deltaTime)
        {
            _mouse = Mouse.current;
            if (_mouse == null || _camera == null || !_mouse.leftButton.wasPressedThisFrame)return;
            Ray ray = _camera.ScreenPointToRay(_mouse.position.ReadValue());
            // 与 Y = 0 平面求交，平行于平面或交点在射线后方时忽略点击。
            if (_groundPlane.Raycast(ray, out float distance))
            {
                FixedPointVector3 target=FixedPointVector3.FromVector3(ray.GetPoint(distance));

                InputCommand inputCommand = new InputCommand
                {
                    Type = CommandType.MoveTo,
                    MoveToTarget =  target,
                };
                CommandSubmitted?.Invoke(playerId, inputCommand);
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
