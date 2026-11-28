using System;
using Core;
using UnityEngine;

namespace GamePlay.Units.Base
{
    /// <summary>读取单位逻辑位置并更新 Unity 模型位置。</summary>
    public class UnitView : MonoBehaviour
    {
        private UnitEntity _entity;

        private void Awake()
        {
            _entity = new UnitEntity(1,FixedPointVector3.FromVector3(transform.position));
        }

        private void FixedUpdate()
        {
            _entity.Update(GameConstants.FixedDeltaTime);
            if (_entity != null)
                transform.position = _entity.Position.ToVector3();
        }
    }
}
