using Framework;
using Framework.TimerSystem;
using FrameSync;
using GamePlay.Demo;
using GamePlay.Input;
using GamePlay.Units;
using GamePlay.Temp;
using Network.Client;
using Network.Server;
using UI.View;
using UnityEngine;

namespace Core
{
    /// <summary>
    /// 游戏核心索引
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class GameCore: MonoSingleton<GameCore>
    {
        #region 组件
        public SystemManager SystemMgr { get; private set; }
        public DataProxyManager DataProxyMgr { get; private set; }
        public TimerManager TimerMgr { get; private set; }
        public GameServer GameServer { get; private set; }
        public GameClient GameClient { get; private set; }
        public CargoDemoSimulation CargoDemo { get; private set; }
        public RtsWorldSimulation RtsWorld { get; private set; }
        public GameSync GameSync { get; private set; }
        
        #endregion

        #region 属性

        public bool IsPaused;

        [Tooltip("是否初始化服务端、客户端和帧同步；仅在启动时读取")]
        [SerializeField] private bool _enableNetworking = true;
        
        [SerializeField] private GameObject _playerPrefab;
        [SerializeField] private TempUnitGenerator _rtsScene;
        [SerializeField] private ClientDebugPanel _clientDebugPanelPrefab;
        [SerializeField] private ServerDebugPanel _serverDebugPanelPrefab;
        [SerializeField] private FrameDebugOverlay _frameDebugOverlayPrefab;

        #endregion
        
        private void InitializeGameCore()
        {
            Application.targetFrameRate = 60;
            Screen.SetResolution(1920, 1080,FullScreenMode.Windowed);
            Application.runInBackground = true;
            
            InitSubSystems();
            InitDataProxy();
        }
        
        /// <summary>
        /// 初始化所有子系统
        /// </summary>
        private void InitSubSystems()
        {
            // 初始化子系统管理模块
            SystemMgr = new SystemManager();
            SystemMgr._Init();
            
            // 框架模块
            DataProxyMgr = SystemMgr.RegisterSystem<DataProxyManager>();
            TimerMgr = SystemMgr.RegisterSystem<TimerManager>();
            
            if (!_enableNetworking) return;

            GameServer = SystemMgr.RegisterSystem<GameServer>();
            GameClient = SystemMgr.RegisterSystem<GameClient>();
            GameSync = SystemMgr.RegisterSystem<GameSync>();
            if (_rtsScene != null)
            {
                RtsWorld = new RtsWorldSimulation(_rtsScene);
                GameServer.Room.AllowJoinDuringRound = false;
                GameSync.PostInit(RtsWorld);
                var input = SystemMgr.RegisterSystem<PlayerInputSystem>();
                input.CommandSubmitted += GameSync.EnqueueCommand;
            }
            else
            {
                CargoDemo = new CargoDemoSimulation(_playerPrefab);
                GameSync.PostInit(CargoDemo);
            }

            var clientPanel = Instantiate(_clientDebugPanelPrefab, transform);
            var serverPanel = Instantiate(_serverDebugPanelPrefab, transform);
            var overlay = Instantiate(_frameDebugOverlayPrefab, transform);
            overlay.Initialize(this);
            gameObject.AddComponent<DebugHotkeys>().Initialize(clientPanel, serverPanel, overlay);
        }
        
        /// <summary>
        /// 初始化全局游戏数据
        /// </summary>
        private void InitDataProxy()
        {
            // DataProxyMgr.RegisterDataProxy<GameSettingsProxy>();
            // DataProxyMgr.RegisterDataProxy<GameModelProxy>();
        }
        
        /// <summary>
        /// 退出游戏
        /// </summary>
        public void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        protected override void Init()
        {
            InitializeGameCore();
        }

        private void Update()
        {
            if (IsPaused) return;
            
            SystemMgr.Update(Time.deltaTime);
        }

        private void LateUpdate()
        {
            if (IsPaused) return;
            
            SystemMgr.LateUpdate();
        }

        private void FixedUpdate()
        {
            if (IsPaused) return;
            
            SystemMgr.FixedUpdate(Time.fixedDeltaTime);
        }

        protected override void Destroy()
        {
            SystemMgr.Destroy();
            Global.Clear();
        }

        /// <summary>
        /// 程序退出清理
        /// </summary>
        private void OnApplicationQuit()
        {
            // 先清理所有的子模块
            ShutDown();
        }
    }
}
