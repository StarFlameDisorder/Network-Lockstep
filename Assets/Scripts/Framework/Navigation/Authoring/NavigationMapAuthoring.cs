using System;
using Core;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Framework.Navigation
{
    /// <summary>
    /// 地图参数控制
    /// </summary>
    [DisallowMultipleComponent]
    public class NavigationMapAuthoring:MonoBehaviour
    {
        #region 属性
        [Header("地图配置(一次性，运行时修改无效)")]
        [Tooltip("地图格数(x,z)")]
        [SerializeField]private Vector2Int size=new Vector2Int();
        [Tooltip("网格缩放")]
        [SerializeField]private float scale=1f;
        [Tooltip("半径档位")]
        [SerializeField] private float[] tierRadii = { 0.4f };
        #endregion

        private NavigationSystem _navigationSystem;
        private void Awake()
        {
            // 导航
            _navigationSystem= GameCore.Instance.SystemMgr.RegisterSystem<NavigationSystem>();
            if (_navigationSystem==null)
            {
                Debug.LogError("注册NavigationSystem失败");
                return;
            }
            // 浮点转定点集中在这一层完成，导航系统内部只用定点；
            // 网格原点取本物体的世界位置（地图角点需对齐到该点）
            Vector3 pos = transform.position;
            _navigationSystem.RegisterMap(
                size,
                FixedPoint.FromFloat(scale),
                FixedPointVector3.FromFloat(pos.x, pos.y, pos.z),
                Array.ConvertAll(tierRadii, FixedPoint.FromFloat));
        }

        private void Start()
        {
            _navigationSystem.NavGrid.DebugShow();
        }

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            _navigationSystem?.NavGrid?.DrawObstacleOutlines();
        }
#endif
    }
}
