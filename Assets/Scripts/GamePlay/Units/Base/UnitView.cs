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

        public void Bind(UnitEntity entity)
        {
            if (_entity != null) return;
            _entity = entity;
            transform.position = entity.Position.ToVector3();
            gameObject.name += $" {entity.PlayerName} : {entity.Id}";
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


        #endregion
    }
}
