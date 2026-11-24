using System.Collections.Generic;
using UnityEngine;

namespace Framework.Navigation
{
    /// <summary>
    /// 寻路结果状态。
    /// </summary>
    public enum PathStatus
    {
        /// <summary>找到路径，包含起点与终点；两点相同时仅包含该点。</summary>
        Valid,
        /// <summary>搜索范围无效，或起终点越界、超出搜索范围、不可通行。</summary>
        Invalid,
        /// <summary>起终点有效，但搜索范围内不存在可通行路径。</summary>
        NoPath,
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

        /// <summary>在整个地图内寻路，返回路径及结果状态。</summary>
        public PathStatus FindPath(Vector2Int start, Vector2Int end, out List<Vector2Int> paths)
        {
            return FindPath(start, end,Vector2Int.zero,new Vector2Int(_navGrid.Size.x-1,_navGrid.Size.y-1), out paths);
        }

        /// <summary>在地图内的闭区间矩形范围中寻路，通过输出参数提供路径，失败时输出空列表。</summary>
        /// <remarks>范围两端及起终点必须在地图内，起终点还必须位于搜索范围内且可通行。</remarks>
        public PathStatus FindPath(Vector2Int start, Vector2Int end,Vector2Int min,  Vector2Int max,
            out List<Vector2Int> paths)
        {
            //TODO:找到最近可走点
            //TODO:坐标对齐没过
            paths = new List<Vector2Int>();

            if (min.x > max.x || min.y > max.y ||
                !_navGrid.Contains(min) || !_navGrid.Contains(max))
                return PathStatus.Invalid;

            if (!IsWithinBounds(start, min, max) || !IsWithinBounds(end, min, max) ||
                !_navGrid.IsWalkable(start) || !_navGrid.IsWalkable(end))
                return PathStatus.Invalid;

            if (start == end)
            {
                paths.Add(start);
                return PathStatus.Valid;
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
                    return PathStatus.Valid;
                }
                
                //扩展邻居
                for(int i=0;i<8;i++)
                {
                    Vector2Int pos=current+offsets[i];
                    if (!IsWithinBounds(pos, min, max))continue;
                    if (!_navGrid.IsWalkable(pos))continue;
                    if(_map[pos.x, pos.y].Visited)continue;

                    // 斜向移动要求两侧直行格均可通行，避免路径切过障碍拐角。
                    if (i >= 4 &&
                        (!_navGrid.IsWalkable(new Vector2Int(pos.x, current.y)) ||
                         !_navGrid.IsWalkable(new Vector2Int(current.x, pos.y))))
                        continue;
                    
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
            return PathStatus.NoPath;
        }

        #region 辅助方法

        /// <summary>判断坐标是否位于包含边界的搜索范围内。</summary>
        private static bool IsWithinBounds(Vector2Int pos, Vector2Int min, Vector2Int max)
        {
            return pos.x >= min.x && pos.y >= min.y && pos.x <= max.x && pos.y <= max.y;
        }

        private int Heuristic(Vector2Int start, Vector2Int end)
        {
            int dx=Mathf.Abs(end.x - start.x);
            int dy=Mathf.Abs(end.y - start.y);
            return DIAGONAL_COST*Mathf.Min(dx, dy)+STRAIGHT_COST*Mathf.Abs(dx-dy); 
        }

        #endregion
    }
}
