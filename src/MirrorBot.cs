// MirrorBot.cs - drives one bot so it mirrors a target player's body + stick every tick.
//
// Attached to the bot's PlayerBody GameObject (server-side). It:
//   * disables the bot's locomotion components and makes the body/stick rigidbodies
//     kinematic, so nothing fights the pose we write,
//   * each FixedUpdate reads the target's live body + stick world pose, mirrors it,
//     and MovePosition/MoveRotation's the bot's rigidbodies there (kinematic bodies
//     still sweep-collide, so the mirror physically blocks/strikes the puck),
//   * mirrors the blade angle (rotationContainer + replicated input) and handedness.
//
// Because every frame the bot's pose is computed purely from the source, it can never
// accumulate desync.

using System;
using System.Reflection;
using Unity.Netcode;
using UnityEngine;

namespace BlackMirror
{
    public class MirrorBot : MonoBehaviour
    {
        public Player BotPlayer;
        public ulong TargetClientId;          // resolved fresh each tick (survives reconnects)
        public Player TargetFallback;         // direct ref as a backup

        private PlayerBody _body;
        private Rigidbody _bodyRb;
        private Stick _stick;
        private Rigidbody _stickRb;
        private GameObject _rotationContainer;
        private static FieldInfo _rotationContainerField;

        private bool _ready;
        private sbyte _lastBlade = 0;
        private PlayerHandedness _lastHand = PlayerHandedness.None;

        private const float BladeAngleStep = 12.5f; // matches Stick.bladeAngleStep

        public Player Target
        {
            get
            {
                var pm = MonoBehaviourSingleton<PlayerManager>.Instance;
                if (pm != null)
                {
                    var p = pm.GetPlayerByClientId(TargetClientId);
                    if (p != null) return p;
                }
                if (TargetFallback != null && TargetFallback.gameObject != null) return TargetFallback;
                return null;
            }
        }

        private void Start()
        {
            try { Resolve(); } catch (Exception e) { Debug.LogError("[BlackMirror] MirrorBot.Start: " + e); }
        }

        private void Resolve()
        {
            if (BotPlayer == null) { Destroy(this); return; }
            _body = BotPlayer.PlayerBody;
            _stick = BotPlayer.Stick;
            if (_body == null) return;           // try again next frame via Update guard
            _bodyRb = _body.Rigidbody;
            if (_stick != null) _stickRb = _stick.Rigidbody;

            NeutralizeBot();
            TryGetRotationContainer();
            _ready = _bodyRb != null;
        }

        // Turn the bot from a self-driven skater into a puppet we position directly.
        private void NeutralizeBot()
        {
            try
            {
                // Disable locomotion behaviours. Their force/torque output would be ignored by a
                // kinematic body anyway, but disabling stops them from leaning/stamina-draining and
                // saves CPU. PlayerBody itself stays enabled so its colliders keep hitting the puck.
                if (_body.Movement) _body.Movement.enabled = false;
                if (_body.VelocityLean) _body.VelocityLean.enabled = false;
                if (_body.Hover) _body.Hover.enabled = false;
                if (_body.Skate) _body.Skate.enabled = false;
                if (_body.KeepUpright) _body.KeepUpright.enabled = false;

                if (_bodyRb != null)
                {
                    _bodyRb.isKinematic = true;
                    _bodyRb.useGravity = false;
                    _bodyRb.interpolation = RigidbodyInterpolation.Interpolate;
                }

                // The game's Stick component runs a PID that chases the StickPositioner; disable both
                // on the server so our direct pose wins. (Clients keep them enabled and reconstruct
                // the stick from the synced NetworkTransform + replicated blade-angle input.)
                if (BotPlayer.StickPositioner) BotPlayer.StickPositioner.enabled = false;
                if (_stick != null)
                {
                    _stick.enabled = false;
                    if (_stickRb != null)
                    {
                        _stickRb.isKinematic = true;
                        _stickRb.useGravity = false;
                        _stickRb.interpolation = RigidbodyInterpolation.Interpolate;
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("[BlackMirror] NeutralizeBot: " + e.Message); }
        }

        private void TryGetRotationContainer()
        {
            if (_rotationContainer != null || _stick == null) return;
            try
            {
                _rotationContainerField ??= typeof(Stick).GetField("rotationContainer",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                if (_rotationContainerField != null)
                    _rotationContainer = _rotationContainerField.GetValue(_stick) as GameObject;
            }
            catch { }
        }

        private void FixedUpdate()
        {
            if (!_ready)
            {
                // Body may not have existed at Start (character spawns a frame later).
                if (BotPlayer != null && BotPlayer.PlayerBody != null) { try { Resolve(); } catch { } }
                return;
            }
            if (BotPlayer == null || _body == null || _bodyRb == null) { Destroy(this); return; }

            var target = Target;
            if (target == null || target.PlayerBody == null) return; // hold last pose while target gone
            var tBody = target.PlayerBody;
            var tStick = target.Stick;

            try
            {
                // ---- Body ----
                Vector3 bodyPos = MirrorMath.MirrorPosition(tBody.transform.position);
                Quaternion bodyRot = MirrorMath.MirrorRotation(tBody.transform.rotation);
                _bodyRb.MovePosition(bodyPos);
                _bodyRb.MoveRotation(bodyRot);

                // ---- Stick ----
                if (_stick != null && _stickRb != null && tStick != null)
                {
                    Vector3 stickPos = MirrorMath.MirrorPosition(tStick.transform.position);
                    Quaternion stickRot = MirrorMath.MirrorRotation(tStick.transform.rotation);
                    _stickRb.MovePosition(stickPos);
                    _stickRb.MoveRotation(stickRot);
                }

                // ---- Blade angle ----
                if (target.PlayerInput != null && BotPlayer.PlayerInput != null)
                {
                    sbyte srcBlade = 0;
                    try { srcBlade = target.PlayerInput.BladeAngleInput.ServerValue; } catch { }
                    sbyte mirrored = MirrorMath.MirrorBladeAngle(srcBlade);
                    if (mirrored != _lastBlade)
                    {
                        _lastBlade = mirrored;
                        try
                        {
                            BotPlayer.PlayerInput.BladeAngleInput.ServerValue = mirrored;
                            // Replicate to clients so their (still-enabled) Stick renders the blade.
                            BotPlayer.PlayerInput.Server_BladeAngleInputRpc(
                                mirrored, BotPlayer.PlayerInput.RpcTarget.NotServer);
                        }
                        catch { }
                    }
                }

                // ---- Handedness ----
                PlayerHandedness srcHand = target.Handedness != null ? target.Handedness.Value : PlayerHandedness.Right;
                PlayerHandedness mirroredHand = MirrorMath.MirrorHandedness(srcHand);
                if (mirroredHand != _lastHand && BotPlayer.Handedness != null)
                {
                    _lastHand = mirroredHand;
                    try { BotPlayer.Handedness.Value = mirroredHand; } catch { }
                }
            }
            catch (Exception e)
            {
                if (Time.frameCount % 300 == 0)
                    Debug.LogWarning("[BlackMirror] MirrorBot tick: " + e.Message);
            }
        }

        private void LateUpdate()
        {
            if (!_ready) return;

            // Blade visual: the server's Stick is disabled, so set its rotationContainer ourselves.
            if (_rotationContainer == null) TryGetRotationContainer();
            if (_rotationContainer != null)
            {
                try
                {
                    _rotationContainer.transform.localRotation =
                        Quaternion.AngleAxis(_lastBlade * BladeAngleStep, Vector3.forward);
                }
                catch { }
            }

            // Head free-look: the bot has no camera, so the game's free-look branch never fires for
            // it. Drive the mesh directly here, after the bot's PlayerBody.FixedUpdate has (by
            // default) pointed the head at the stick. A big deltaTime snaps it, so this only takes
            // over while the target is actually free-looking.
            if (MirrorCfg.Config.MirrorFreeLook) TryMirrorHead();
        }

        private void TryMirrorHead()
        {
            try
            {
                if (_body == null || _body.PlayerMesh == null) return;
                var target = Target;
                if (target == null || target.PlayerBody == null || target.PlayerInput == null) return;

                bool freeLook = false;
                try { freeLook = target.PlayerInput.LookInput.ServerValue || target.PlayerInput.TrackInput.ServerValue; }
                catch { }
                if (!freeLook) return; // head follows the (already mirrored) stick via the bot's own FixedUpdate

                Vector3 lookPoint;
                var cam = target.PlayerCamera;
                if (cam != null)
                {
                    lookPoint = cam.transform.position + cam.transform.forward * 10f;
                }
                else
                {
                    // Fallback (e.g. mirroring a remote player with no server-side camera): reconstruct
                    // the look ray from the networked look angle.
                    Vector2 a = target.PlayerInput.LookAngleInput.ServerValue;
                    Quaternion lookRot = target.PlayerBody.transform.rotation * Quaternion.Euler(a.x, a.y, 0f);
                    lookPoint = target.PlayerBody.transform.position + Vector3.up * 1.5f + lookRot * Vector3.forward * 10f;
                }

                Vector3 mirrored = MirrorMath.MirrorPosition(lookPoint);
                _body.PlayerMesh.LookAt(mirrored, 50f, true, true); // big dt => snap, beats the stick pull
            }
            catch { }
        }
    }
}
