using System.Collections.Generic;
using UnityEngine;

namespace Framework.Navigation
{
    public abstract class ObstacleAuthoringBase:MonoBehaviour
    {
        /// <summary>获取障碍覆盖的一米方格，坐标为格中心的世界 X/Z 整数值。</summary>
        public abstract List<Vector2Int> GetObstacle();
    }
}
