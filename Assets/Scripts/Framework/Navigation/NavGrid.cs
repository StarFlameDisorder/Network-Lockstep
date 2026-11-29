using System;
using System.Collections.Generic;
using System.Text;
using Core;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine.Rendering;
#endif

namespace Framework.Navigation
{
    /// <summary>
    /// 格子地图：保存网格尺寸、单格边长、世界原点与每格代价，并提供世界坐标与网格坐标的互换
    /// </summary>
    /// <remarks>
    /// 网格铺在 XZ 平面上：世界 X 对应格子 x，世界 Z 对应格子 y，世界 Y 不参与换算。<br/>
    /// 格子 (0,0) 的角点落在 <see cref="Origin"/>，每格边长 <see cref="CellSize"/>。<br/>

    /// </remarks>
    public class NavGrid
    {
        #region 属性

        /// <summary>网格尺寸（格数，x 对应世界 X，y 对应世界 Z）</summary>
        public Vector2Int Size { get; private set; }

        /// <summary>单格边长（世界单位）</summary>
        public FixedPoint CellSize { get; private set; }

        /// <summary>格子 (0,0) 角点的世界位置，仅 X/Z 参与换算</summary>
        public FixedPointVector3 Origin { get; private set; }

        private int[,] _cells;

        /// <summary>不可走（代价 -1）</summary>
        public const int OBSTACLE = -1;
        /// <summary>正常地面代价</summary>
        public const int DEFAULT_COST = 1;

        #endregion
        
        /// <param name="size">网格尺寸（格数）</param>
        /// <param name="cellSize">单格边长（世界单位），必须大于 0</param>
        /// <param name="origin">格子 (0,0) 角点的世界位置</param>
        public NavGrid(Vector2Int size, FixedPoint cellSize, FixedPointVector3 origin)
        {
            if (cellSize.GetRawValue() <= 0)
                throw new ArgumentOutOfRangeException(nameof(cellSize), "单格边长必须大于 0");

            Size = size;
            CellSize = cellSize;
            Origin = origin;
            _cells = new int[size.x, size.y];
            Clear();
        }

        #region 坐标转换

        /// <summary>
        /// 世界坐标转网格坐标，忽略世界 Y
        /// </summary>
        /// <remarks>
        /// 按格子角点向下取整，恰好落在格子边界上的点归入 X/Z 较大的一侧。<br/>
        /// 网格外的坐标会得到负值或大于等于 <see cref="Size"/> 的值，调用方需自行判断范围（<see cref="Contains"/>）。
        /// </remarks>
        public Vector2Int WorldToCell(FixedPointVector3 worldPos)
        {
            return new Vector2Int(
                FixedPoint.FloorDiv(worldPos.X - Origin.X, CellSize),
                FixedPoint.FloorDiv(worldPos.Z - Origin.Z, CellSize));
        }

        /// <summary>
        /// 网格坐标转世界坐标，返回格子的角点（X/Z 最小的那个角）
        /// </summary>
        public FixedPointVector3 CellToWorld(Vector2Int pos)
        {
            return new FixedPointVector3(
                Origin.X + CellSize * FixedPoint.FromInt(pos.x),
                Origin.Y,
                Origin.Z + CellSize * FixedPoint.FromInt(pos.y));
        }
        
        /// <summary>返回格子角点的世界坐标，使用指定的世界高度。</summary>
        public FixedPointVector3 CellToWorld(Vector2Int pos,FixedPoint y)
        {
            return new FixedPointVector3(
                Origin.X + CellSize * FixedPoint.FromInt(pos.x),
                y,
                Origin.Z + CellSize * FixedPoint.FromInt(pos.y));
        }

        /// <summary>
        /// 网格坐标转世界坐标，返回格子的中心
        /// </summary>
        public FixedPointVector3 CellToWorldCenter(Vector2Int pos)
        {
            return CellToWorldCenter(pos, Origin.Y);
        }

        /// <summary>返回格子中心的世界坐标，使用指定的世界高度。</summary>
        public FixedPointVector3 CellToWorldCenter(Vector2Int pos, FixedPoint y)
        {
            FixedPoint half = CellSize / FixedPoint.FromInt(2);
            return new FixedPointVector3(
                Origin.X + CellSize * FixedPoint.FromInt(pos.x) + half,
                y,
                Origin.Z + CellSize * FixedPoint.FromInt(pos.y) + half);
        }

        /// <summary>
        /// 判断网格坐标是否落在有效范围内
        /// </summary>
        public bool Contains(Vector2Int pos)
        {
            return pos.x >= 0 && pos.y >= 0 && pos.x < Size.x && pos.y < Size.y;
        }

        #endregion

        #region 代价

        public void Clear()
        {
            for (int i = 0; i < Size.x; i++)
            {
                for (int j = 0; j < Size.y; j++)
                {
                    _cells[i, j] = DEFAULT_COST;
                }
            }
        }

        public int this[Vector2Int pos]
        {
            get=> _cells[pos.x, pos.y];
        }

        public void SetObstacle(Vector2Int pos)
        {
            if (Contains(pos))
            {
                _cells[pos.x, pos.y]=OBSTACLE;
            }
        }

        public void SetObstacle(List<Vector2Int> poss)
        {
            foreach (Vector2Int pos in poss)
            {
                SetObstacle(pos);
            }
        }

        /// <summary>标记与世界包围盒在 XZ 平面上有正面积重叠的格子。</summary>
        /// <remarks>忽略超出地图的部分。仅接触格边或格角时，不计入覆盖。</remarks>
        public void SetObstacle(FixedPointVector3 min, FixedPointVector3 max)
        {
            if (min.GetRawX() >= max.GetRawX() || min.GetRawZ() >= max.GetRawZ())
                return;

            var (minX, endX) = GetCoveredRange(min.GetRawX(), max.GetRawX(), Origin.GetRawX(), Size.x);
            var (minZ, endZ) = GetCoveredRange(min.GetRawZ(), max.GetRawZ(), Origin.GetRawZ(), Size.y);
            for (int z = minZ; z < endZ; z++)
            {
                for (int x = minX; x < endX; x++)
                {
                    _cells[x, z] = OBSTACLE;
                }
            }
        }

        private (int Start, int End) GetCoveredRange(int min, int max, int origin, int cellCount)
        {
            long cellSize = CellSize.GetRawValue();
            long span = cellSize * cellCount;
            long start = Math.Clamp((long)min - origin, 0L, span);
            long end = Math.Clamp((long)max - origin, 0L, span);

            // 裁剪后的偏移量非负，起点向下取整，开区间终点向上取整。
            return ((int)(start / cellSize), (int)((end + cellSize - 1) / cellSize));
        }

        public void RemoveObstacle(Vector2Int pos)
        {
            if (Contains(pos))
            {
                _cells[pos.x, pos.y]=DEFAULT_COST;
            }
        }

        public void RemoveObstacle(List<Vector2Int> poss)
        {
            foreach (Vector2Int pos in poss)
            {
                RemoveObstacle(pos);
            }
        }

        public bool IsWalkable(Vector2Int pos)
        {
            return Contains(pos) &&  _cells[pos.x, pos.y] != OBSTACLE;
        }
        #endregion

        #region Debug

#if UNITY_EDITOR
        /// <summary>绘制障碍格轮廓和导航网格外边界。</summary>
        public void DrawObstacleOutlines()
        {
            if (Size.x == 0 || Size.y == 0)
                return;

            using (new Handles.DrawingScope(Color.red, Matrix4x4.identity))
            {
                CompareFunction previousDepthTest = Handles.zTest;
                try
                {
                    Handles.zTest = CompareFunction.Always;
                    float cellSize = CellSize.ToFloat();
                    float height = cellSize * 0.05f;
                    float half = cellSize * 0.5f;
                    Vector3 halfCell = new Vector3(half, 0f, half);
                    Vector3 offset = Vector3.up * height;
                    const float lineWidth = 3f;
                    for (int z = 0; z < Size.y; z++)
                    {
                        for (int x = 0; x < Size.x; x++)
                        {
                            if (_cells[x, z] != OBSTACLE)
                                continue;

                            Vector3 center = CellToWorldCenter(new Vector2Int(x, z)).ToVector3() + offset;
                            DrawOutline(center - halfCell, center + halfCell, lineWidth);
                        }
                    }

                    Handles.color = Color.yellow;
                    DrawOutline(Origin.ToVector3() + offset, CellToWorld(Size).ToVector3() + offset, lineWidth);
                }
                finally
                {
                    Handles.zTest = previousDepthTest;
                }
            }
        }

        private static void DrawOutline(Vector3 min, Vector3 max, float lineWidth)
        {
            Vector3 nearRight = new Vector3(max.x, min.y, min.z);
            Vector3 farLeft = new Vector3(min.x, min.y, max.z);
            Handles.DrawLine(min, nearRight, lineWidth);
            Handles.DrawLine(nearRight, max, lineWidth);
            Handles.DrawLine(max, farLeft, lineWidth);
            Handles.DrawLine(farLeft, min, lineWidth);
        }
#endif

        public void DebugShow()
        {
            StringBuilder sb=new StringBuilder();
            for (int z = Size.y-1; z >=0 ; z--)
            {
                for (int x = 0; x < Size.x; x++)
                {
                    sb.Append($"{_cells[x, z]}, ");
                }
                sb.AppendLine();
            }
            Debug.Log(sb.ToString());
        }

        #endregion
    }
}
