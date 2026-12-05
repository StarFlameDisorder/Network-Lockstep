using UnityEngine;
using UnityEngine.InputSystem;

namespace UI.View
{
    /// <summary>集中处理调试界面的功能键。</summary>
    public sealed class DebugHotkeys : MonoBehaviour
    {
        private FrameDebugOverlay _overlay;
        private ClientDebugPanel _clientPanel;
        private ServerDebugPanel _serverPanel;
        private bool _panelsVisible = true;

        /// <summary>绑定本次运行创建的操作面板和帧调试叠层。</summary>
        public void Initialize(ClientDebugPanel clientPanel, ServerDebugPanel serverPanel, FrameDebugOverlay overlay)
        {
            _clientPanel = clientPanel;
            _serverPanel = serverPanel;
            _overlay = overlay;
        }

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;

            if (keyboard.f2Key.wasPressedThisFrame)
            {
                _panelsVisible = !_panelsVisible;
                _clientPanel.SetPanelVisible(_panelsVisible);
                _serverPanel.SetPanelVisible(_panelsVisible);
            }

            if (keyboard.f3Key.wasPressedThisFrame)
                _overlay.enabled = !_overlay.enabled;
        }
    }
}
