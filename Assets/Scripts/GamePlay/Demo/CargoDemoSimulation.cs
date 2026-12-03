using System;
using System.Collections.Generic;
using System.Linq;
using Core;
using FrameSync;
using GameMessage;
using GamePlay.Units.Base;
using UI.View;
using UnityEngine;

namespace GamePlay.Demo
{
    /// <summary>管理搬运场景的实体、表现、帧模拟与快照恢复。</summary>
    public sealed class CargoDemoSimulation : IFrameSimulation, IFrameSnapshot
    {
        private static readonly FixedPoint FrameSpacing = FixedPoint.FromFloat(1f / GameConstants.GAME_FRAME_RATE);
        private static readonly FixedPoint Speed = FixedPoint.FromInt(10);
        private readonly GameObject _playerPrefab;
        private readonly Dictionary<string, PlayerEntity> _players = new(StringComparer.Ordinal);
        public IReadOnlyDictionary<string, PlayerEntity> Players => _players;

        /// <summary>与本局玩家一起按世界帧推进的搬运物品。</summary>
        private readonly List<ItemEntity> _items = new();
        /// <summary>物品只读访问（调试面板用）</summary>
        public IReadOnlyList<ItemEntity> Items => _items;
        /// <summary>火车（送达区）视觉对象（纯表现，不参与逻辑）</summary>
        private GameObject _trainVisual;

        /// <summary>已送达总次数（计分，用于 UI 显示；确定性，各端一致）</summary>
        public int DeliveredTotal
        {
            get
            {
                int total = 0;
                foreach (var item in _items) total += item.DeliverCount;
                return total;
            }
        }

        public CargoDemoSimulation(GameObject playerPrefab)
        {
            _playerPrefab = playerPrefab;
        }

        private CargoHud _hud;

        public void StartRound(IReadOnlyCollection<string> participants)
        {
            ClearRound();
            foreach (var name in participants.OrderBy(n => n, StringComparer.Ordinal))
                AddPlayer(name);
            CreateAllItems();
            CreateHud();
        }

        private void CreateHud()
        {
            _hud = new GameObject("CargoHud").AddComponent<CargoHud>();
            _hud.Bind(this);
        }

        public void StepFrame(ulong frameId, IReadOnlyDictionary<string, FrameInput> inputs)
        {
            foreach (var name in inputs.Keys.OrderBy(n => n, StringComparer.Ordinal))
                AddPlayer(name);
            SimulateFrame(_players, inputs, _items);
        }

        /// <summary>
        /// 执行单个世界帧，按玩家名 Ordinal 顺序处理命令。
        /// 未参与本帧的玩家收到空引用，保持原位。
        /// </summary>
        /// <param name="players">玩家实体表</param>
        /// <param name="inputs">本帧各玩家输入</param>
        /// <param name="items">共享物品世界</param>
        public static void SimulateFrame(
            IReadOnlyDictionary<string, PlayerEntity> players,
            IReadOnlyDictionary<string, FrameInput> inputs,
            List<ItemEntity> items)
        {
            // Ordinal 排序保证跨端一致。
            foreach (var name in players.Keys.OrderBy(n => n, StringComparer.Ordinal))
            {
                inputs.TryGetValue(name, out var input);
                players[name].Simulate(input, items);
            }
        }

        public uint ComputeHash() => CargoWorldHash.Compute(_players, _items);

        public void WriteSnapshot(GameSnapshot snapshot)
        {
            foreach (var name in _players.Keys.OrderBy(n => n, StringComparer.Ordinal))
                snapshot.PlayerSSs.Add(_players[name].GetSnapshotSync(snapshot.FrameId));
            foreach (var item in _items)
                snapshot.ItemSSs.Add(item.GetSnapshotSync());
        }

        public void RestoreSnapshot(GameSnapshot snapshot)
        {
            ClearRound();
            foreach (var player in snapshot.PlayerSSs)
            {
                AddPlayer(player.Name);
                _players[player.Name].SetSnapshotSync(player);
            }
            RebuildItemsFromSnapshot(snapshot);
            CreateHud();
        }

        public void ClearRound()
        {
            foreach (var entity in _players.Values)
                entity.Destroy();
            _players.Clear();
            ClearItems();
            if (_hud != null)
            {
                UnityEngine.Object.DestroyImmediate(_hud.gameObject);
                _hud = null;
            }
        }

        private void AddPlayer(string playerName)
        {
            if (!_players.ContainsKey(playerName))
            {
                Debug.Log("[Client][CargoDemoSceneManager] 添加玩家");
                GameObject o = UnityEngine.Object.Instantiate(_playerPrefab);
                FixedPointVector3 startPos = FixedPointVector3.FromVector3(o.transform.position);
                var entity = new PlayerEntity(playerName, startPos, FrameSpacing, Speed);
                _players.Add(playerName, entity);

                // 绑定表现层
                var view = o.GetComponent<PlayerView>();
                if (view == null) view = o.AddComponent<PlayerView>();
                view.Bind(entity);
            }
        }

        #region 物品世界（协作搬运 demo）

        /// <summary>创建全部物品 + 火车视觉（游戏开始时；出生点取自 CargoConfig 代码常量，各端一致）</summary>
        private void CreateAllItems()
        {
            for (int i = 0; i < CargoConfig.ItemSpawnPos.Length; i++)
            {
                AddItemEntity(new ItemEntity(i, CargoConfig.ItemSpawnPos[i]));
            }
            CreateTrainVisual();
            Debug.Log($"[Client][CargoDemoSceneManager] 创建物品 {_items.Count} 个");
        }

        /// <summary>创建一个物品实体 + 表现层（立方体 + ItemView）</summary>
        private void AddItemEntity(ItemEntity item)
        {
            _items.Add(item);

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = $"Item_{item.Id}";
            go.transform.localScale = new Vector3(0.6f, 0.6f, 0.6f);
            go.transform.position = item.Position.ToVector3();
            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null) renderer.material.color = Color.yellow;

            var view = go.AddComponent<ItemView>();
            view.Bind(item);
        }

        /// <summary>创建火车（送达区）视觉对象（纯表现，逻辑判定用 CargoConfig.TrainPos）</summary>
        private void CreateTrainVisual()
        {
            if (_trainVisual != null) return;
            _trainVisual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _trainVisual.name = "Train";
            _trainVisual.transform.position = CargoConfig.TrainPos.ToVector3();
            _trainVisual.transform.localScale = new Vector3(3f, 2f, 1.5f);
            var renderer = _trainVisual.GetComponent<MeshRenderer>();
            if (renderer != null) renderer.material.color = Color.gray;
        }

        /// <summary>清空物品世界（含表现层与火车视觉；快照重建/房间结束时调用）</summary>
        private void ClearItems()
        {
            foreach (var item in _items) item.Destroy();
            _items.Clear();
            if (_trainVisual != null)
            {
                UnityEngine.Object.DestroyImmediate(_trainVisual);
                _trainVisual = null;
            }
        }

        /// <summary>从快照重建物品世界（断线重连/中途加入）：按快照全量恢复位置/持有者/送达次数</summary>
        private void RebuildItemsFromSnapshot(GameSnapshot snapshot)
        {
            foreach (var ss in snapshot.ItemSSs)
            {
                int id = (int)ss.ObjectId;
                // 防御：快照 id 越界时取模回退到出生点配置
                var spawn = CargoConfig.ItemSpawnPos[id % CargoConfig.ItemSpawnPos.Length];
                var item = new ItemEntity(id, spawn);
                item.SetSnapshotSync(ss);
                AddItemEntity(item);
            }
            CreateTrainVisual();

            // 恢复携带关系：持有者仍在本房间 → 重新挂回；已不在 → 释放为自由
            foreach (var item in _items)
            {
                if (!item.IsFree)
                {
                    if (_players.TryGetValue(item.Owner, out var owner))
                        owner.RestoreCarriedItem(item);
                    else
                        item.Release();
                }
            }
        }

        #endregion

    }
}
