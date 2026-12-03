using System;
using System.Collections.Generic;
using Core;
using Framework.Navigation;
using UnityEngine;

namespace GamePlay.Units.Base
{
    /// <summary>保存单位路径并按定点逻辑步长推进移动。</summary>
    public class MovementModule
    {
        //TODO:移动集中处理
        
        private UnitEntity _entity;
        private readonly List<FixedPointVector3> _path = new();
        private int _pathIndex;
        
        
        /// <summary>将仍会影响移动结果的速度和剩余路径混入世界哈希。</summary>
        internal void MixHash(ref uint hash)
        {
            FrameSync.WorldStateHash.MixInt(ref hash, MoveSpeed.GetRawValue());
            FrameSync.WorldStateHash.MixInt(ref hash, _path.Count - _pathIndex);
            for (int i = _pathIndex; i < _path.Count; i++)
                FrameSync.WorldStateHash.MixVector(ref hash, _path[i]);
        }

        public bool IsMoving => _pathIndex < _path.Count;

        /// <summary>移动速度，单位为世界单位每秒，必须非负。</summary>
        public FixedPoint MoveSpeed { get; set; } = FixedPoint.FromInt(5);

        public MovementModule(UnitEntity entity)
        {
            _entity = entity;
        }

        public void SetTarget(FixedPointVector3 target)
        {
            NavigationSystem navigationSystem=GameCore.Instance.SystemMgr.GetSystem<NavigationSystem>();
            navigationSystem.Navigation.FindPath
                (navigationSystem.NavGrid.WorldToCell(_entity.Position),navigationSystem.NavGrid.WorldToCell(target),out var paths);
            _path.Clear();
            _pathIndex = 0;
            foreach (var path in paths)
            {
                _path.Add(navigationSystem.NavGrid.CellToWorldCenter(path,_entity.Position.Y));
            }
            
        }
        
        /// <summary>按以秒为单位的定点步长跟随路径，将剩余移动距离用于后续路径点。</summary>
        /// <returns>所有路径点均已到达或没有路径时返回 <c>true</c>。</returns>
        public bool Step(FixedPoint deltaTime)
        {
            if (deltaTime.GetRawValue() < 0)
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            if (MoveSpeed.GetRawValue() < 0)
                throw new ArgumentOutOfRangeException(nameof(MoveSpeed));

            FixedPoint remainingDistance = MoveSpeed * deltaTime;
            FixedPointVector3 position = _entity.Position;
            while (IsMoving)
            {
                FixedPointVector3 target = _path[_pathIndex];
                position = FixedPointUtil.MoveTowards(position, target, remainingDistance, out remainingDistance);
                _entity.SetPosition(position);

                if (position.GetRawX() != target.GetRawX() ||
                    position.GetRawY() != target.GetRawY() ||
                    position.GetRawZ() != target.GetRawZ())
                    return false;

                _pathIndex++;
            }

            return true;
        }
    }
}
