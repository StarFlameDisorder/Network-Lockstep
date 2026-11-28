using System;
using Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GamePlay.Units.Base
{
    /// <summary>采集原始输入，将地面点击转换为指定单位的移动请求。</summary>
    public class UnitInputController : MonoBehaviour
    {
        //TODO:子系统化 接入输入系统
        public event Action<FixedPointVector3> OnClickMouse;

        public static UnitInputController Instance { get; private set; }
        
        private Camera _camera;
        private Mouse  _mouse;
        private readonly Plane _groundPlane = new Plane(Vector3.up, Vector3.zero);

        private void Awake()
        {
            Instance = this;
            _camera = Camera.main;
            _mouse = Mouse.current;
        }

        private void Update()
        {
            _mouse = Mouse.current;
            if (_mouse == null || _camera == null || !_mouse.leftButton.wasPressedThisFrame)return;
            Ray ray = _camera.ScreenPointToRay(_mouse.position.ReadValue());
            // 与 Y = 0 平面求交，平行于平面或交点在射线后方时忽略点击。
            if (_groundPlane.Raycast(ray, out float distance))
            {
                FixedPointVector3 target=FixedPointVector3.FromVector3(ray.GetPoint(distance));
                OnClickMouse?.Invoke(target);
                Debug.Log("[Client][UnitInputController]点击位置："+target);
            }
            
        }
    }
}
