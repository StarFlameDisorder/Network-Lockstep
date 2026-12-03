using Core;
using GamePlay.Units.Base;
using UnityEngine;

namespace GamePlay.Temp
{
    /// <summary>提供场景出生点与单位预制体，将单位视图绑定到本局实体。</summary>
    public class TempUnitGenerator : MonoBehaviour
    {
        [SerializeField] private GameObject unitPrefab;

        public FixedPointVector3 SpawnPosition => FixedPointVector3.FromVector3(transform.position);

        public UnitView CreateView(UnitEntity unit)
        {
            var instance = Instantiate(unitPrefab, transform);
            var view = instance.GetComponent<UnitView>();
            view.Bind(unit);
            return view;
        }
    }
}
