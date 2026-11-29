using System;
using System.Collections.Generic;
using System.Linq;
using Core;
using Framework;
using FrameSync;
using GamePlay.Units.Base;
using UnityEngine;

namespace GamePlay.Units
{
    /// <summary>
    /// 管理逻辑世界中的单位
    /// </summary>
    public class UnitManagementSystem : SubSystemBase
    {
        //TODO:单位空间位置映射

        public override SubSystemPriority Priority => SubSystemPriority.UnitManager;

        #region 属性

        private int _nextId = 1;
        // 单位主表，按整数 ID 升序确定模拟顺序。
        private readonly SortedDictionary<int, UnitEntity> _id2Units = new();
        private readonly List<int> _stepIds = new();

        #endregion

        #region 单位管理
        
        /// <summary>为新单位分配 ID 并注册；重复注册返回 -1。</summary>
        public int TryRegister(UnitEntity unit)
        {
            if (unit == null) throw new ArgumentNullException(nameof(unit));
            if (unit.Id > 0)
            {
                Debug.LogWarning($"[Client][UnitManagementSystem] 单位已分配 ID：{unit.Id}");
                return -1;
            }
            int id = _nextId;
            _nextId = checked(id + 1);
            _id2Units.Add(id, unit);
            return id;
        }

        /// <summary>按单位 ID 查找已注册的实体。</summary>
        public bool TryGetUnit(int unitId, out UnitEntity unit)
        {
            return _id2Units.TryGetValue(unitId, out unit);
        }

        /// <summary>移除指定单位；ID 未注册时返回 <c>false</c>。</summary>
        public bool TryRemove(int unitId)
        {
            return _id2Units.Remove(unitId);
        }
        
        #endregion

        #region 命令处理

        /// <summary>按单位 ID 升序向指定玩家的已注册单位分发命令。</summary>
        public void DispatchPlayerCommand(int playerId, InputCommand command)
        {
            // 指令可触发状态回调并改变注册表，本次指挥只处理开始分发时已有的单位。
            foreach (int id in _id2Units.Keys.ToArray())
            {
                //TODO:命令集中处理 单位操作、编组等
                if (_id2Units.TryGetValue(id, out var unit) && unit.PlayerId == playerId)
                    unit.ExecuteCommand(command);
            }
        }

        /// <summary>按帧号、玩家名和玩家提交顺序交付单位指令。</summary>
        public event Action<ulong, string, InputCommand> CommandReceived;

        /// <summary>按玩家名的 Ordinal 顺序交付本帧命令。</summary>
        public void ConsumeFrame(ulong frameId, IReadOnlyDictionary<string, FrameInput> inputs)
        {
            foreach (var playerId in inputs.Keys.OrderBy(id => id, StringComparer.Ordinal))
            {
                var input = inputs[playerId];
                if (input == null) continue;
                foreach (var command in input.Commands)
                    CommandReceived?.Invoke(frameId, playerId, command);
            }

        }

        #endregion

        #region 单位模拟

        public override void FixedUpdate(float fixedDeltaTime)
        {
            StepUnits(FixedPoint.FromFloat(fixedDeltaTime));
        }

        /// <summary>按整数 ID 升序推进步开始时已注册且尚未移除的单位，步长单位为秒。</summary>
        public void StepUnits(FixedPoint deltaTime)
        {
            // 状态回调可能增删单位，本步新增的单位从下一步开始推进。
            _stepIds.Clear();
            _stepIds.AddRange(_id2Units.Keys);
            foreach (int id in _stepIds)
            {
                if (_id2Units.TryGetValue(id, out var unit))
                    unit.Update(deltaTime);
            }
        }

        #endregion

        #region 生命周期

        public override void Destroy()
        {
            _id2Units.Clear();
            _stepIds.Clear();
        }

        #endregion
    }
}
