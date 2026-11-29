using Core;
using UnityEngine;

namespace GamePlay.Units.Base
{
    /// <summary>读取单位逻辑位置并更新 Unity 模型位置。</summary>
    public class UnitView : MonoBehaviour
    {
        private UnitEntity _entity;
        private bool _hasLog;

        #region 初始化

        public void Init(int playerId)
        {
            if (_entity != null) return;
            // TODO: 将单位的初始属性改为读取配置数据。

            _entity = new UnitEntity(FixedPointVector3.FromVector3(transform.position),playerId);
            gameObject.name +=$" {playerId} : {_entity.Id}";
        }

        #endregion

        #region Unity 生命周期

        private void LateUpdate()
        {
            if (_entity == null && !_hasLog)
            {
                Debug.LogError("[Client][UnitView] 单位未初始化", this);
                _hasLog = true;
                return;
            }
            if (_entity != null)
                transform.position = _entity.Position.ToVector3();
        }

        private void OnDestroy()
        {
            _entity?.Remove();
        }

        #endregion
    }
}
