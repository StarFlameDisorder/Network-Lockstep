using System.Collections.Generic;
using UnityEngine;

namespace Framework.Navigation
{
    /// <summary>
    /// 寻路结果
    /// </summary>
    public enum PathStatus
    {
        Valid,//有效
        Invalid,//无效，起终点越界
        NoPath,//无路径 未来采用前往最近可用点
    }
    
    public class AStarNavigation
    {
        #region 属性
        
        private NavGrid _navGrid;
        private AStarMap _map;
        private const int STRAIGHT_COST = 10;
        private const int DIAGONAL_COST = 14;
        private static readonly Vector2Int ErrorPos = new (-1,-1);
        
        /*
         * ^ 7 0 4
         * | 3 _ 1
         * y 6 2 5
         *  x->
         */
        
        //邻居偏移量
        private static readonly Vector2Int[] offsets =
        {
            Vector2Int.up,Vector2Int.right, Vector2Int.down, Vector2Int.left,
            new(1,1),new(1,-1),new(-1, -1),new(-1, 1)
        };
        private enum Dirs
        {
            Up = 0, Right = 1, Down = 2, Left = 3,
            UpRight = 4, DownRight = 5, DownLeft = 6, UpLeft = 7,
        }
        
        #endregion

        #region 容器

        struct AStarNode
        {
            public Vector2Int Parent;
            //起点到此的实际代价
            public int G;
            //此到终点的理论代价
            // public int H; 
            //F=G+H
            public int F;
            public bool Visited;
        } 
        struct AStarMap
        {
            private AStarNode[,] _nodes;
            public AStarMap(Vector2Int size)
            {
                _nodes = new AStarNode[size.x, size.y];
            }
            
            public AStarNode this[Vector2Int index]
            {
                get=>_nodes[index.x, index.y];
                set => _nodes[index.x, index.y] = value;
            }
            public ref AStarNode Get(Vector2Int index) => ref _nodes[index.x, index.y];
            
            public AStarNode this[int x, int y]
            {
                get=>_nodes[x,y];
                set => _nodes[x,y] = value;
            }
            public ref AStarNode Get(int x, int y)=>ref _nodes[x,y];
        }

        #endregion
        
        public AStarNavigation(NavGrid navGrid)
        {
            _navGrid = navGrid;
            _map = new AStarMap(_navGrid.Size);
        }

        public List<Vector2Int> FindPath(Vector2Int start, Vector2Int end)
        {
            return FindPath(start, end,Vector2Int.zero,new Vector2Int(_navGrid.Size.x-1,_navGrid.Size.y-1));
        }

        public List<Vector2Int> FindPath(Vector2Int start, Vector2Int end,Vector2Int min,  Vector2Int max)
        {
            //TODO:范围限制 
            //TODO:斜角穿墙
            //TODO:找到最近可走点
            //TODO:坐标对齐没过
            //TODO:寻路情况输出
            List<Vector2Int> paths = new();

            if (min.x > max.x || min.y > max.y)
            {
                Debug.LogWarning("[Navigation] 超出限定范围");
                return paths;
            }
            if(start==end) 
            {
                Debug.LogWarning("[Navigation] 起点终点一致");
                return paths;
            }
            if(!_navGrid.IsWalkable(start))
            {
                Debug.LogWarning("[Navigation] 起点不可通行");
                return paths;
            }
            if(!_navGrid.IsWalkable(end))
            {
                Debug.LogWarning("[Navigation] 终点不可通行");
                return paths;
            }

            for (int i = 0; i < _navGrid.Size.x; i++)
            {
                for (int j = 0; j < _navGrid.Size.y; j++)
                {
                    AStarNode node = _map[i, j];
                    node.Visited = false;
                    node.Parent = ErrorPos;
                    node.F = int.MaxValue;
                    node.G = int.MaxValue;
                    _map[i, j] = node;
                }
            }
            
            //TODO:换堆容器以及容器确定性
            //开放队列
            List<Vector2Int> openList = new () { start };
            _map.Get(start).G = 0;
            _map.Get(start).F = Heuristic(start, end);

            while (openList.Count > 0)
            {
                Vector2Int current = openList[0];
                foreach (Vector2Int i in openList)
                {
                    if(_map[i].F<_map[current].F)current = i;
                }
                openList.Remove(current);
                _map.Get(current).Visited = true;

                if (current == end)
                {
                    while (current != start)
                    {
                        paths.Add(current);
                        current=_map[current].Parent;
                    }
                    paths.Add(start);
                    paths.Reverse();
                    return paths;
                }
                
                //扩展邻居
                for(int i=0;i<8;i++)
                {
                    Vector2Int pos=current+offsets[i];
                    if (!_navGrid.IsWalkable(pos))continue;
                    if(_map[pos.x, pos.y].Visited)continue;
                    
                    int newG = _map[current].G+_navGrid[pos]*(i<4 ? STRAIGHT_COST : DIAGONAL_COST);
                    if (newG < _map[pos].G)
                    {
                        AStarNode node = _map[pos];
                        node.G = newG;
                        node.F = newG+Heuristic(pos, end);
                        node.Parent = current;
                        _map[pos] = node;
                        if(!openList.Contains(pos))openList.Add(pos);
                    }
                }
            }
            Debug.LogWarning("[Navigation] 未找到路径");
            return paths;
        }

        #region 辅助方法

        private int Heuristic(Vector2Int start, Vector2Int end)
        {
            int dx=Mathf.Abs(end.x - start.x);
            int dy=Mathf.Abs(end.y - start.y);
            return DIAGONAL_COST*Mathf.Min(dx, dy)+STRAIGHT_COST*Mathf.Abs(dx-dy); 
        }

        #endregion
    }
}