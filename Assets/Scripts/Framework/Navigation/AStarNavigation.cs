using UnityEngine;

namespace Framework.Navigation
{
    public class AStarNavigation
    {
        #region 属性
        
        private NavGrid _navGrid;

        #endregion
        
        public AStarNavigation(NavGrid navGrid)
        {
            _navGrid = navGrid;
        }
    }
}