namespace Framework
{
    /// <summary>
    /// 子系统优先级 越低越优先
    /// </summary>
    public enum SubSystemPriority
    {
        SystemManager = int.MinValue,
        GameServer = -200000,
        GameClient = -190000,
        TimerManager = -120,
        DataProxyManager = -110,
        NavigationSystem = -100,
        GameSync = -90,
        GameInputManager=-85,//输入处理
        UnitManager = -80,//单位管理
    }
}
