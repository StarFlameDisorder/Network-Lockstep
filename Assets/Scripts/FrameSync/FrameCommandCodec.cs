using System.Collections.Generic;
using Core;
using GameMessage;
using UnityMath;

namespace FrameSync
{
    /// <summary>缓存本地输入，并在帧命令与 Protobuf 消息之间转换。</summary>
    internal sealed class FrameCommandCodec
    {
        private readonly List<InputCommand> _pendingEvents = new();
        private InputCommand _lastMoveDirection;
        private bool _hasMoveDirection;

        /// <summary>
        /// 缓存最新的移动方向，并按输入顺序记录一次性命令。
        /// Input System 在方向不变时不重复回调，持续输入需要保留至下一次方向变更。
        /// </summary>
        public void Enqueue(InputCommand command)
        {
            if (command.Type == CommandType.MoveDirection)
            {
                _lastMoveDirection = command;
                _hasMoveDirection = true;
            }
            else
            {
                _pendingEvents.Add(command);
            }
        }

        /// <summary>先写入持续输入，再按顺序写入并清空一次性命令。</summary>
        public void WritePendingCommands(PlayerSync sync)
        {
            if (_hasMoveDirection)
                sync.Commands.Add(ToProtoCommand(_lastMoveDirection));

            foreach (var command in _pendingEvents)
                sync.Commands.Add(ToProtoCommand(command));

            _pendingEvents.Clear();
        }

        /// <summary>按原始顺序将玩家的 Protobuf 命令解码为帧输入。</summary>
        public static FrameInput ToFrameInput(PlayerSync sync)
        {
            var input = new FrameInput();
            foreach (var command in sync.Commands)
            {
                switch (command.ContentCase)
                {
                    case Command.ContentOneofCase.MoveDirection:
                        input.Commands.Add(new InputCommand
                        {
                            Type = CommandType.MoveDirection,
                            MoveDirection = FixedPointVector3.FromRawValue(
                                command.MoveDirection.Direction.X,
                                command.MoveDirection.Direction.Y,
                                command.MoveDirection.Direction.Z)
                        });
                        break;
                    case Command.ContentOneofCase.MoveTo:
                        input.Commands.Add(new InputCommand
                        {
                            Type = CommandType.MoveTo,
                            MoveToTarget = FixedPointVector3.FromRawValue(
                                command.MoveTo.Target.X,
                                command.MoveTo.Target.Y,
                                command.MoveTo.Target.Z)
                        });
                        break;
                    case Command.ContentOneofCase.SpawnUnit:
                        input.Commands.Add(new InputCommand { Type = CommandType.SpawnUnit });
                        break;
                    case Command.ContentOneofCase.Interact:
                        input.Commands.Add(new InputCommand { Type = CommandType.Interact });
                        break;
                }
            }
            return input;
        }

        /// <summary>将一条本地帧命令编码为 Protobuf 命令。</summary>
        private static Command ToProtoCommand(InputCommand command)
        {
            switch (command.Type)
            {
                case CommandType.MoveDirection:
                    return new Command
                    {
                        MoveDirection = new MoveDirectionCommand
                        {
                            Direction = ToVector3D(command.MoveDirection)
                        }
                    };
                case CommandType.MoveTo:
                    return new Command
                    {
                        MoveTo = new MoveToCommand
                        {
                            Target = ToVector3D(command.MoveToTarget)
                        }
                    };
                case CommandType.SpawnUnit:
                    return new Command { SpawnUnit = new SpawnUnitCommand() };
                case CommandType.Interact:
                    return new Command
                    {
                        Interact = new InteractCommand()
                    };
                default:
                    return new Command();
            }
        }

        private static Vector3D ToVector3D(FixedPointVector3 vector)
        {
            return new Vector3D
            {
                X = vector.GetRawX(),
                Y = vector.GetRawY(),
                Z = vector.GetRawZ()
            };
        }
    }
}
