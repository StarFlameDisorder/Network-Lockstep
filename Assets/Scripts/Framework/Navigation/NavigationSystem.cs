using System.Collections.Generic;
using System.Text;
using Core;
using NUnit.Framework;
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

        public AStarNavigation Navigation { get; private set; }
        public NavGrid NavGrid { get; private set; }
        
        #endregion
        
        /// <param name="size">网格尺寸（格数）</param>
        /// <param name="cellSize">单格边长（世界单位）</param>
        /// <param name="origin">网格原点（格子 (0,0) 角点）的世界位置</param>
        /// <param name="tierRadii">半径档位</param>
        public void RegisterMap(Vector2Int size,FixedPoint cellSize,FixedPointVector3 origin,FixedPoint[] tierRadii)
        {
            MapSize = size;
            TierRadii = tierRadii;
            NavGrid = new NavGrid(size, cellSize, origin);
            Navigation = new AStarNavigation(NavGrid);
            Bake();
        }

        /// <summary>
        /// 导航网格烘培
        /// </summary>
        public void Bake()
        {
            NavGrid.Clear();
            ObstacleAuthoringBase[] authorings = GameObject.FindObjectsByType<ObstacleAuthoringBase>();
            foreach (ObstacleAuthoringBase authoring in authorings)
            {
                if (authoring.TryGetWorldBounds(out var min, out var max))
                    NavGrid.SetObstacle(min, max);
            }

            PathStatus status =Navigation.FindPath(new Vector2Int(1, 1), new Vector2Int(18, 18),
                out List<Vector2Int> paths);
            StringBuilder sb=new StringBuilder();
            for (int i = 0; i < paths.Count; i++)
            {
                sb.Append($"({paths[i].x},{paths[i].y})");
                if (i != paths.Count - 1) sb.Append(" -> ");
            }
            Debug.Log($"[Client][NavigationSystem] 寻路结果：{status}，路径：{sb}");
        }
    }
}
