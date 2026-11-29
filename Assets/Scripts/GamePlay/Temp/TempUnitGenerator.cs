using System;
using GamePlay.Units.Base;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GamePlay.Temp
{
    /// <summary>
    /// 临时脚本 创建单位
    /// </summary>
    public class TempUnitGenerator:MonoBehaviour
    {
        [SerializeField] GameObject unitPrefab;

        private void Update()
        {
            if (Keyboard.current.spaceKey.wasReleasedThisFrame)
            {
                GameObject newUnit = Instantiate(unitPrefab,transform);
                newUnit.GetComponent<UnitView>()?.Init(1);
            }
        }
    }
}