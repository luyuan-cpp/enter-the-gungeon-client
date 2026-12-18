using System;
using UnityEngine;
using LingChong.Platform;

namespace LingChong.InputSystemBridge
{
    [Serializable]
    public struct PlayerInputFrame
    {
        public Vector2 Move;
        public Vector2 Aim;
        public bool Fire;
        public bool DodgeRoll;
        public bool Rescue;
        public int SwitchWeaponDelta;
    }

    /// <summary>
    /// Unified input router for Keyboard+Mouse, Gamepad (PC/Console), and Touch Dual-Stick (Mobile/Mini-Game).
    /// Includes radial stick deadzone (0.15) and 120ms dodge-roll input buffering.
    /// </summary>
    public sealed class UnifiedInputRouter : MonoBehaviour
    {
        public const float StickDeadzone = 0.15f;
        public const float RollBufferSeconds = 0.12f;

        public InputScheme ActiveScheme { get; private set; } = InputScheme.KeyboardMouse;

        private Vector2 _virtualMove;
        private Vector2 _virtualAim;
        private bool _virtualFire;
        private bool _virtualRescue;
        private float _rollBufferRemaining;

        public void SetVirtualLeftStick(Vector2 axis)
        {
            ActiveScheme = InputScheme.TouchDualStick;
            _virtualMove = ApplyRadialDeadzone(axis, StickDeadzone);
        }

        public void SetVirtualRightStick(Vector2 axis, bool firing)
        {
            ActiveScheme = InputScheme.TouchDualStick;
            _virtualAim = ApplyRadialDeadzone(axis, StickDeadzone);
            _virtualFire = firing;
        }

        public void TriggerVirtualDodgeRoll() => _rollBufferRemaining = RollBufferSeconds;
        public void SetVirtualRescue(bool held) => _virtualRescue = held;

        public PlayerInputFrame SampleFrame(Camera mainCamera, Vector3 playerWorldPos, float dt)
        {
            if (_rollBufferRemaining > 0f)
                _rollBufferRemaining = Mathf.Max(0f, _rollBufferRemaining - dt);

            var frame = new PlayerInputFrame();

            if (ActiveScheme == InputScheme.TouchDualStick)
            {
                frame.Move = _virtualMove;
                frame.Aim = _virtualAim.sqrMagnitude > 0.01f ? _virtualAim.normalized : _virtualMove.normalized;
                frame.Fire = _virtualFire;
                frame.Rescue = _virtualRescue;
            }
            else
            {
                var move = new Vector2(UnityEngine.Input.GetAxisRaw("Horizontal"), UnityEngine.Input.GetAxisRaw("Vertical"));
                move = ApplyRadialDeadzone(move, StickDeadzone);
                if (move.sqrMagnitude > 1f) move.Normalize();
                frame.Move = move;

                if (mainCamera != null)
                {
                    var mouseScreen = UnityEngine.Input.mousePosition;
                    var world = mainCamera.ScreenToWorldPoint(new Vector3(mouseScreen.x, mouseScreen.y, Mathf.Abs(mainCamera.transform.position.z)));
                    var aimDir = new Vector2(world.x - playerWorldPos.x, world.y - playerWorldPos.y);
                    frame.Aim = aimDir.sqrMagnitude > 0.001f ? aimDir.normalized : Vector2.up;
                }

                frame.Fire = UnityEngine.Input.GetMouseButton(0) || UnityEngine.Input.GetKey(KeyCode.J);
                frame.Rescue = UnityEngine.Input.GetKey(KeyCode.E) || UnityEngine.Input.GetKey(KeyCode.JoystickButton2);
                if (UnityEngine.Input.GetKeyDown(KeyCode.Space) || UnityEngine.Input.GetMouseButtonDown(1) || UnityEngine.Input.GetKeyDown(KeyCode.JoystickButton0))
                {
                    _rollBufferRemaining = RollBufferSeconds;
                }
                if (UnityEngine.Input.GetKeyDown(KeyCode.Q)) frame.SwitchWeaponDelta = -1;
                if (UnityEngine.Input.GetKeyDown(KeyCode.R)) frame.SwitchWeaponDelta = 1;
            }

            if (_rollBufferRemaining > 0f)
            {
                frame.DodgeRoll = true;
                _rollBufferRemaining = 0f;
            }
            return frame;
        }

        public static Vector2 ApplyRadialDeadzone(Vector2 raw, float deadzone)
        {
            float mag = raw.magnitude;
            if (mag < deadzone) return Vector2.zero;
            float scaled = Mathf.Clamp01((mag - deadzone) / (1f - deadzone));
            return raw.normalized * scaled;
        }
    }
}
