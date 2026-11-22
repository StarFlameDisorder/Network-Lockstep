using System.Collections.Generic;
using UnityEngine;

namespace Framework.Navigation
{
    /// <summary>
    /// 导航网格障碍物标记
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public class ObstacleAuthoring:ObstacleAuthoringBase
    {
        /// <summary>获取碰撞体世界包围盒在 XZ 平面覆盖的格子，按 Z、X 升序返回。</summary>
        /// <remarks>
        /// 格边长为一米，整数坐标代表格中心，仅接触格边界不计入覆盖。
        /// 非轴对齐碰撞体按包围盒保守覆盖；未启用或未激活的碰撞体返回空列表。
        /// </remarks>
        public override List<Vector2Int> GetObstacle()
        {
            var cells = new List<Vector2Int>();
            BoxCollider box = GetComponent<BoxCollider>();
            if (box == null || !box.enabled || !box.gameObject.activeInHierarchy)
                return cells;

            Bounds bounds = box.bounds;
            if (bounds.size.x <= 0f || bounds.size.z <= 0f)
                return cells;

            // 将格中心坐标平移半格后取整，最大边界使用开区间以排除仅接触的邻格。
            int minX = Mathf.FloorToInt(bounds.min.x + 0.5f);
            int minZ = Mathf.FloorToInt(bounds.min.z + 0.5f);
            int maxXExclusive = Mathf.CeilToInt(bounds.max.x + 0.5f);
            int maxZExclusive = Mathf.CeilToInt(bounds.max.z + 0.5f);

            for (int z = minZ; z < maxZExclusive; z++)
            {
                for (int x = minX; x < maxXExclusive; x++)
                    cells.Add(new Vector2Int(x, z));
            }

            return cells;
        }
    }
}
