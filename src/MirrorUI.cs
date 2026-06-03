// MirrorUI.cs - F1 control panel (client only).
//
// Toggled with F1 (new Input System, like the Open World mod). Drawn with IMGUI for a
// dependency-free, reliable panel. Buttons drive MirrorManager directly — on a host the UI
// client is also the server, so the calls take effect immediately.

using UnityEngine;
using UnityEngine.InputSystem;

namespace BlackMirror
{
    public class MirrorUI : MonoBehaviour
    {
        private const int WinId = 0x4D4952; // "MIR"

        private bool _open;
        private Rect _win = new Rect(40f, 90f, 330f, 10f);
        private string _targetField = "";
        private CursorLockMode _prevLock;
        private bool _prevVisible;
        private GUIStyle _rich;
        private GUIStyle _headerStyle;

        private void Update()
        {
            try
            {
                var kb = Keyboard.current;
                if (kb == null) return;
                if (kb[Key.F1].wasPressedThisFrame) Toggle();
                else if (_open && kb[Key.Escape].wasPressedThisFrame) Toggle();

                if (_open)
                {
                    // Keep the cursor usable while the panel is up (the game re-locks during play).
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
            }
            catch { }
        }

        private void Toggle()
        {
            _open = !_open;
            if (_open)
            {
                _prevLock = Cursor.lockState;
                _prevVisible = Cursor.visible;
            }
            else
            {
                Cursor.lockState = _prevLock;
                Cursor.visible = _prevVisible;
            }
        }

        private void OnGUI()
        {
            if (!_open) return;
            EnsureStyles();
            _win = GUILayout.Window(WinId, _win, DrawWindow, "BlackMirror");
        }

        private void EnsureStyles()
        {
            if (_rich == null) _rich = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
            if (_headerStyle == null) _headerStyle = new GUIStyle(GUI.skin.label) { richText = true, fontStyle = FontStyle.Bold };
        }

        private void DrawWindow(int id)
        {
            var mgr = MirrorManager.Instance;
            if (mgr == null)
            {
                GUILayout.Label("Manager not ready.");
                GUI.DragWindow();
                return;
            }

            GUILayout.Space(2);
            GUILayout.Label(mgr.Enabled
                ? "<color=#7CFC7C>● MIRROR ON</color>"
                : "<color=#FF8080>● MIRROR OFF</color>", _headerStyle);

            GUILayout.Label("Mode: <b>" + MirrorCfg.Mode + "</b>   Puck lock: <b>" +
                            (mgr.PuckLock ? "on" : "off") + "</b>", _rich);
            if (mgr.Enabled && !string.IsNullOrEmpty(mgr.TargetName))
                GUILayout.Label("Mirroring: <b>" + mgr.TargetName + "</b>", _rich);

            GUILayout.Space(8);
            if (GUILayout.Button(mgr.Enabled ? "Turn Mirror OFF" : "Turn Mirror ON", GUILayout.Height(28)))
                mgr.UiToggle();

            GUILayout.Space(8);
            GUILayout.Label("Mirror type", _headerStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(MirrorCfg.Mode == MirrorMode.Plane ? "[ Plane ✓ ]" : "Plane"))
                mgr.UiSetMode(MirrorMode.Plane);
            if (GUILayout.Button(MirrorCfg.Mode == MirrorMode.Point ? "[ Point ✓ ]" : "Point"))
                mgr.UiSetMode(MirrorMode.Point);
            GUILayout.EndHorizontal();
            GUILayout.Label(MirrorCfg.Mode == MirrorMode.Plane
                ? "<size=11>True reflection across centre ice.</size>"
                : "<size=11>180° shadow across centre ice.</size>", _rich);

            GUILayout.Space(8);
            bool puck = GUILayout.Toggle(mgr.PuckLock, " Lock puck to the mirror line (plane mode)");
            if (puck != mgr.PuckLock) mgr.UiSetPuckLock(puck);

            GUILayout.Space(8);
            GUILayout.Label("Mirror a specific player", _headerStyle);
            GUILayout.BeginHorizontal();
            _targetField = GUILayout.TextField(_targetField ?? "", GUILayout.Width(210f));
            if (GUILayout.Button("Set", GUILayout.Width(70f)) && !string.IsNullOrWhiteSpace(_targetField))
                mgr.UiSetTargetByName(_targetField.Trim());
            GUILayout.EndHorizontal();

            GUILayout.Space(10);
            if (GUILayout.Button("Close (F1)")) Toggle();
            GUILayout.Label("<size=11><i>F1 toggles this panel · also via /mirror chat commands</i></size>", _rich);

            GUI.DragWindow(new Rect(0f, 0f, 100000f, 22f));
        }
    }
}
