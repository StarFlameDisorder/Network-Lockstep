using System.Collections.Generic;
using Core;
using FrameSync;
using GamePlay.Units.Base;

namespace GamePlay.Units
{
    /// <summary>持有本局单位，按分配的单位 ID 顺序分派命令和推进模拟。</summary>
    public sealed class UnitManagementSystem
    {
        private readonly List<UnitEntity> _units = new();

        /// <summary>为发送者创建单位，ID 在本局内从 1 递增。</summary>
        public UnitEntity Spawn(string playerName, FixedPointVector3 position)
        {
            var unit = new UnitEntity(checked(_units.Count + 1), playerName, position);
            _units.Add(unit);
            return unit;
        }

        /// <summary>按单位 ID 顺序向指定玩家的单位分发命令。</summary>
        public void DispatchPlayerCommand(string playerName, InputCommand command)
        {
            foreach (var unit in _units)
                if (unit.PlayerName == playerName)
                    unit.ExecuteCommand(command);
        }

        /// <summary>按单位 ID 顺序推进本帧参与者的单位，步长单位为秒。</summary>
        public void StepUnits(IReadOnlyDictionary<string, FrameInput> inputs, FixedPoint deltaTime)
        {
            foreach (var unit in _units)
                if (inputs.TryGetValue(unit.PlayerName, out var input) && input != null)
                    unit.Update(deltaTime);
        }

        /// <summary>按确定顺序读取影响后续模拟的单位数据。</summary>
        public uint ComputeHash()
        {
            uint hash = 2166136261u;
            WorldStateHash.MixInt(ref hash, _units.Count);
            foreach (var unit in _units)
            {
                WorldStateHash.MixInt(ref hash, unit.Id);
                WorldStateHash.MixString(ref hash, unit.PlayerName);
                WorldStateHash.MixVector(ref hash, unit.Position);
                WorldStateHash.MixInt(ref hash, (int)unit.StateMachine.CurrentState);
                unit.MovementModule.MixHash(ref hash);
            }
            return hash;
        }

        public void Clear() => _units.Clear();
    }
}
