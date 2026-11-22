using Core;
using UnityEngine;

namespace Framework.Navigation
{
    public class NavigationSystem:SubSystemBase
    {
        //TODO:导航网格确定性验证
        //TODO:导航网格预烘培
        #region 属性
        public override SubSystemPriority Priority => SubSystemPriority.NavigationSystem;
        public Vector2Int MapSize {get; private set;}
        public FixedPoint[] TierRadii {get; private set;}

        private AStarNavigation _navigationSystem;
        private NavGrid _navGrid;
        
        public NavGrid NavGrid => _navGrid;
        
        #endregion
        
        /// <param name="size">网格尺寸（格数）</param>
        /// <param name="cellSize">单格边长（世界单位）</param>
        /// <param name="origin">网格原点（格子 (0,0) 角点）的世界位置</param>
        /// <param name="tierRadii">半径档位</param>
        public void RegisterMap(Vector2Int size,FixedPoint cellSize,FixedPointVector3 origin,FixedPoint[] tierRadii)
        {
            MapSize = size;
            TierRadii = tierRadii;
            _navGrid = new NavGrid(size, cellSize, origin);
            _navigationSystem = new AStarNavigation(_navGrid);
            Bake();
        }

        /// <summary>
        /// 导航网格烘培
        /// </summary>
        public void Bake()
        {
            ObstacleAuthoringBase[] authorings = GameObject.FindObjectsByType<ObstacleAuthoringBase>();
            foreach (ObstacleAuthoringBase authoring in authorings)
            {
                _navGrid.SetObstacle(authoring.GetObstacle());
            }
        }
    }
}
