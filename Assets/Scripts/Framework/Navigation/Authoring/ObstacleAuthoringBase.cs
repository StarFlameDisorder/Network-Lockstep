using Core;
using UnityEngine;

namespace Framework.Navigation
{
    public abstract class ObstacleAuthoringBase:MonoBehaviour
    {
        /// <summary>尝试获取静态障碍在 XZ 平面上的定点世界包围盒。</summary>
        public abstract bool TryGetWorldBounds(out FixedPointVector3 min, out FixedPointVector3 max);
    }
}
