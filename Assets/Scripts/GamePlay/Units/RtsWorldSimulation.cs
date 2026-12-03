using System;
using System.Collections.Generic;
using System.Linq;
using Core;
using FrameSync;
using GamePlay.Temp;
using GamePlay.Units.Base;
using UnityEngine;

namespace GamePlay.Units
{
    /// <summary>通过完整世界帧执行本局 RTS 命令和定点移动。</summary>
    public sealed class RtsWorldSimulation : IFrameSimulation
    {
        private static readonly FixedPoint FrameStep = FixedPoint.FromFloat(1f / GameConstants.GAME_FRAME_RATE);
        private readonly UnitManagementSystem _units = new();
        private readonly List<UnitView> _views = new();
        private readonly TempUnitGenerator _scene;
        private FixedPointVector3 _spawnPosition;

        public RtsWorldSimulation(TempUnitGenerator scene)
        {
            _scene = scene;
        }

        public void StartRound(IReadOnlyCollection<string> participants)
        {
            ClearRound();
            _spawnPosition = _scene.SpawnPosition;
        }

        public void StepFrame(ulong frameId, IReadOnlyDictionary<string, FrameInput> inputs)
        {
            foreach (var name in inputs.Keys.OrderBy(name => name, StringComparer.Ordinal))
            {
                var input = inputs[name];
                if (input == null) continue;
                foreach (var command in input.Commands)
                {
                    if (command.Type == CommandType.SpawnUnit)
                    {
                        var unit = _units.Spawn(name, _spawnPosition);
                        _views.Add(_scene.CreateView(unit));
                    }
                    else if (command.Type == CommandType.MoveTo)
                    {
                        _units.DispatchPlayerCommand(name, command);
                    }
                }
            }
            _units.StepUnits(inputs, FrameStep);
        }

        public uint ComputeHash() => _units.ComputeHash();

        public void ClearRound()
        {
            foreach (var view in _views)
                if (view != null) UnityEngine.Object.Destroy(view.gameObject);
            _views.Clear();
            _units.Clear();
        }
    }
}
