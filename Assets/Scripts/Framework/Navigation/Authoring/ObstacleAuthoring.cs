using Core;
using UnityEngine;

namespace Framework.Navigation
{
    /// <summary>
    /// 导航网格障碍物标记
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public class ObstacleAuthoring:ObstacleAuthoringBase
    {
        /// <summary>尝试获取碰撞体在 XZ 平面上的定点世界包围盒。</summary>
        /// <remarks>
        /// 非轴对齐碰撞体按世界轴对齐包围盒保守覆盖。未启用或未激活的碰撞体返回 <c>false</c>。
        /// </remarks>
        public override bool TryGetWorldBounds(out FixedPointVector3 min, out FixedPointVector3 max)
        {
            min = default;
            max = default;
            BoxCollider box = GetComponent<BoxCollider>();
            if (box == null || !box.enabled || !box.gameObject.activeInHierarchy)
                return false;

            Bounds bounds = box.bounds;
            Vector3 worldMin = bounds.min;
            Vector3 worldMax = bounds.max;
            min = FixedPointVector3.FromFloat(worldMin.x, 0f, worldMin.z);
            max = FixedPointVector3.FromFloat(worldMax.x, 0f, worldMax.z);
            return min.GetRawX() < max.GetRawX() && min.GetRawZ() < max.GetRawZ();
        }
    }
}
