// MirrorManager.cs - lifecycle + chat control for the mirror bot.
//
// Chat (server-side, host types in chat):
//   /mirror            toggle the mirror on/off, mirroring whoever typed it
//   /mirror on|off     explicit
//   /mirror <name>     mirror that player instead (substring match)
//   /mirror mode plane|point
//   /mirror puck on|off    lock the puck to the mirror line (Plane mode)
//   /mirror reload         reload config from disk
//   /mirror status

using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace BlackMirror
{
    public class MirrorManager : MonoBehaviour
    {
        public static MirrorManager Instance { get; private set; }

        // Fake client id for the bot. Kept well clear of MaxPractice's bot ids.
        public const ulong BotClientId = 2222220UL;

        public static Player Bot { get; private set; }
        private MirrorBot _botComp;

        private bool _enabled;
        private ulong _targetClientId;
        private bool _puckLock = true;

        private Action<Dictionary<string, object>> _onChatCommand;
        private float _nextHealthCheck;
        private bool _spawning;
        private bool _autoStarted;
        private string _botName = "Mirror";

        public static bool IsMirrorBot(Player p) => p != null && Bot != null && p == Bot;
        public static bool IsMirrorBotClientId(ulong id) => id == BotClientId;

        // State for the UI / chat status.
        public static string BotDisplayName { get; private set; } = "Mirror";
        public bool Enabled => _enabled;
        public bool PuckLock => _puckLock;
        public string TargetName { get; private set; } = "";

        private void Awake()
        {
            Instance = this;
            _puckLock = MirrorCfg.Config.LockPuckToMirrorPlane;
        }

        private void OnEnable()
        {
            _onChatCommand = OnChatCommand;
            EventManager.AddEventListener("Event_Server_OnChatCommand", _onChatCommand);
        }

        private void OnDisable()
        {
            if (_onChatCommand != null)
                EventManager.RemoveEventListener("Event_Server_OnChatCommand", _onChatCommand);
        }

        private void OnDestroy()
        {
            DespawnBot();
        }

        // ---------------- Chat ----------------

        private void OnChatCommand(Dictionary<string, object> msg)
        {
            try
            {
                if (msg == null) return;
                if (!msg.TryGetValue("command", out var cmdObj)) return;
                string command = cmdObj as string;
                if (command == null || !command.Equals("/mirror", StringComparison.OrdinalIgnoreCase)) return;

                ulong sender = msg.TryGetValue("clientId", out var idObj) && idObj is ulong id ? id : 0UL;
                string[] args = msg.TryGetValue("args", out var aObj) && aObj is string[] arr ? arr : Array.Empty<string>();

                if (!NetworkManager.Singleton || !NetworkManager.Singleton.IsServer)
                {
                    Reply(sender, "BlackMirror only runs on the host/server.");
                    return;
                }
                if (MirrorCfg.Config.AdminOnly && !IsAdmin(sender))
                {
                    Reply(sender, "BlackMirror: admin only.");
                    return;
                }

                string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "";

                switch (sub)
                {
                    case "":
                        if (_enabled) { DisableMirror(); Reply(sender, "Mirror OFF."); }
                        else EnableMirrorFor(sender, sender, null);
                        break;

                    case "on":
                        EnableMirrorFor(sender, sender, null);
                        break;

                    case "off":
                        DisableMirror();
                        Reply(sender, "Mirror OFF.");
                        break;

                    case "mode":
                        if (args.Length >= 2) SetMode(sender, args[1]);
                        else Reply(sender, "Mode is " + MirrorCfg.Mode + ". Use /mirror mode plane|point");
                        break;

                    case "puck":
                        if (args.Length >= 2) SetPuckLock(sender, args[1]);
                        else Reply(sender, "Puck lock is " + (_puckLock ? "ON" : "OFF") + ". Use /mirror puck on|off");
                        break;

                    case "reload":
                        MirrorCfg.Reload();
                        _puckLock = MirrorCfg.Config.LockPuckToMirrorPlane;
                        Reply(sender, "Config reloaded. Mode=" + MirrorCfg.Mode);
                        break;

                    case "status":
                        Reply(sender, Status());
                        break;

                    default:
                        // /mirror <name>
                        EnableMirrorByName(sender, string.Join(" ", args));
                        break;
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[BlackMirror] OnChatCommand: " + e);
            }
        }

        private void SetMode(ulong sender, string mode)
        {
            mode = mode.Trim().ToLowerInvariant();
            if (mode != "plane" && mode != "point") { Reply(sender, "Use /mirror mode plane|point"); return; }
            MirrorCfg.Config.MirrorMode = mode == "point" ? "Point" : "Plane";
            MirrorCfg.Save();
            Reply(sender, "Mirror mode -> " + MirrorCfg.Mode +
                (MirrorCfg.Mode == MirrorMode.Point ? " (puck lock ignored in Point mode)." : "."));
        }

        private void SetPuckLock(ulong sender, string v)
        {
            v = v.Trim().ToLowerInvariant();
            _puckLock = (v == "on" || v == "true" || v == "1");
            MirrorCfg.Config.LockPuckToMirrorPlane = _puckLock;
            MirrorCfg.Save();
            Reply(sender, "Puck lock -> " + (_puckLock ? "ON (puck rides the mirror line)" : "OFF"));
        }

        // ---------------- Enable / disable ----------------

        private void EnableMirrorFor(ulong sender, ulong targetClientId, Player targetDirect)
        {
            var pm = MonoBehaviourSingleton<PlayerManager>.Instance;
            Player target = targetDirect ?? pm?.GetPlayerByClientId(targetClientId);
            if (target == null) { Reply(sender, "BlackMirror: couldn't find a player to mirror."); return; }
            if (IsMirrorBot(target)) { Reply(sender, "BlackMirror: can't mirror the mirror."); return; }
            if (target.PlayerBody == null) { Reply(sender, "BlackMirror: that player isn't on the ice yet."); return; }

            _targetClientId = target.NetworkObject != null ? target.NetworkObject.OwnerClientId : targetClientId;
            _enabled = true;
            TargetName = Name(target);

            if (Bot == null) StartCoroutine(SpawnBot(target));
            else { _botComp.TargetClientId = _targetClientId; _botComp.TargetFallback = target; }

            Reply(sender, "Mirror ON -> mirroring " + Name(target) + " (" + MirrorCfg.Mode + ").");
        }

        private void EnableMirrorByName(ulong sender, string needle)
        {
            var pm = MonoBehaviourSingleton<PlayerManager>.Instance;
            if (pm == null) { Reply(sender, "BlackMirror: PlayerManager unavailable."); return; }
            Player target = pm.GetPlayerByNeedle(needle, false);
            if (target == null) { Reply(sender, "BlackMirror: no player matching '" + needle + "'."); return; }
            EnableMirrorFor(sender, target.NetworkObject != null ? target.NetworkObject.OwnerClientId : 0UL, target);
        }

        private void DisableMirror()
        {
            _enabled = false;
            DespawnBot();
        }

        private IEnumerator SpawnBot(Player target)
        {
            if (_spawning) yield break;
            _spawning = true;
            try
            {
                PlayerTeam botTeam = Opposite(target.Team);

                var pm = MonoBehaviourSingleton<PlayerManager>.Instance;
                if (pm == null) yield break;

                // Clone the target's identity + cosmetics so the mirror looks like them. The bot is on
                // the opposite team, so its PlayerMesh picks that team's variant out of the cloned
                // (per-team/role) cosmetic set — i.e. the target's loadout in the bot's colours.
                bool clone = MirrorCfg.Config.CloneAppearance;
                PlayerCustomizationState custom = (clone && target.CustomizationState != null)
                    ? target.CustomizationState.Value : StockCustomization();
                PlayerHandedness hand = target.Handedness != null ? target.Handedness.Value : PlayerHandedness.Right;
                string uname = (clone && target.Username != null) ? target.Username.Value.ToString() : MirrorCfg.Config.BotName;
                if (string.IsNullOrEmpty(uname)) uname = MirrorCfg.Config.BotName;
                int number = (clone && target.Number != null) ? target.Number.Value : MirrorCfg.Config.BotNumber;
                _botName = uname;
                BotDisplayName = uname;

                // Reuse the bot if we already have one (e.g. re-spawning its character after a
                // phase change). Once Bot is set, the GetPlayers hide-patch filters it out of
                // GetPlayerByClientId, so trust the cached ref and only look it up while Bot is null.
                Player existing = Bot;
                if (existing == null) existing = pm.GetPlayerByClientId(BotClientId);
                if (existing == null)
                {
                    var gameState = new PlayerGameState
                    {
                        Phase = PlayerPhase.Play,
                        Team = botTeam,
                        Role = PlayerRole.Attacker
                    };
                    pm.Server_SpawnPlayer(
                        BotClientId, gameState, custom,
                        MirrorMath.MirrorHandedness(hand), "0", uname,
                        number, 0, 0, false, false);
                    existing = pm.GetPlayerByClientId(BotClientId);
                }

                if (existing == null) { Debug.LogError("[BlackMirror] Failed to spawn bot player"); yield break; }
                Bot = existing;

                // Spawn the character at the target's mirrored pose.
                Vector3 pos = MirrorMath.MirrorPosition(target.PlayerBody.transform.position);
                Quaternion rot = MirrorMath.MirrorRotation(target.PlayerBody.transform.rotation);
                if (!Bot.IsCharacterSpawned)
                    Bot.Server_SpawnCharacter(pos, rot, PlayerRole.Attacker);

                // PlayerBody exists right after Server_SpawnCharacter, but give it a frame to settle.
                yield return null;
                if (Bot == null || Bot.PlayerBody == null) { Debug.LogError("[BlackMirror] Bot body missing post-spawn"); yield break; }

                if (_botComp != null) { Destroy(_botComp); _botComp = null; }
                _botComp = Bot.PlayerBody.gameObject.AddComponent<MirrorBot>();
                _botComp.BotPlayer = Bot;
                _botComp.TargetClientId = _targetClientId;
                _botComp.TargetFallback = target;
                MirrorCfg.Log("Bot spawned on team " + botTeam + " mirroring " + Name(target));
            }
            finally
            {
                _spawning = false;
            }
        }

        private void DespawnBot()
        {
            try
            {
                if (_botComp != null) { Destroy(_botComp); _botComp = null; }
                if (Bot != null)
                {
                    if (Bot.IsCharacterSpawned) Bot.Server_DespawnCharacter();
                    if (Bot.NetworkObject != null && Bot.NetworkObject.IsSpawned)
                        Bot.NetworkObject.Despawn(true);
                }
            }
            catch (Exception e) { Debug.LogWarning("[BlackMirror] DespawnBot: " + e.Message); }
            finally { Bot = null; }
        }

        // ---------------- Per-frame upkeep ----------------

        private void Update()
        {
            FlushChat();

            // Default-on: auto-enable once, mirroring the host's local player as soon as it's on the
            // ice. Only on a host with a local player (skips dedicated servers). Turning it off keeps
            // it off because _autoStarted stays set.
            if (MirrorCfg.Config.StartEnabled && !_autoStarted && !_enabled && !_spawning &&
                NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
            {
                var lp = LocalPlayer();
                if (lp != null && lp.PlayerBody != null && !IsMirrorBot(lp))
                {
                    _autoStarted = true;
                    EnableMirrorFor(LocalClientId(), LocalClientId(), lp);
                }
            }

            if (!_enabled) return;

            // Light health check: if the game despawned the bot's character (phase change etc.),
            // bring it back at the current mirrored pose.
            if (Time.time >= _nextHealthCheck && !_spawning)
            {
                _nextHealthCheck = Time.time + 1f;
                try
                {
                    if (Bot == null || Bot.NetworkObject == null || !Bot.NetworkObject.IsSpawned)
                    {
                        var t = MonoBehaviourSingleton<PlayerManager>.Instance?.GetPlayerByClientId(_targetClientId);
                        if (t != null && t.PlayerBody != null) StartCoroutine(SpawnBot(t));
                    }
                    else if (!Bot.IsCharacterSpawned)
                    {
                        var t = MonoBehaviourSingleton<PlayerManager>.Instance?.GetPlayerByClientId(_targetClientId);
                        if (t != null && t.PlayerBody != null) StartCoroutine(SpawnBot(t));
                    }
                }
                catch { }
            }
        }

        // THE MIRROR PARADOX: cancel the puck's mirror-normal (Z) momentum so it can never make
        // net forward/back progress, and ease it onto the mirror line. Plane mode only.
        private void FixedUpdate()
        {
            if (!_enabled || !_puckLock || MirrorCfg.Mode != MirrorMode.Plane) return;
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) return;

            var puckMgr = MonoBehaviourSingleton<PuckManager>.Instance;
            if (puckMgr == null) return;

            float planeZ = MirrorCfg.Config.MirrorPlaneZ;
            float pull = Mathf.Clamp01(MirrorCfg.Config.PuckPlanePull);

            var pucks = puckMgr.GetPucks(false);
            if (pucks == null) return;
            foreach (var puck in pucks)
            {
                if (puck == null) continue;
                var rb = puck.Rigidbody;
                if (rb == null || rb.isKinematic) continue;

                // Kill forward/back momentum.
                Vector3 v = rb.linearVelocity;
                if (v.z != 0f) { v.z = 0f; rb.linearVelocity = v; }

                // Draw it back onto the mirror line.
                Vector3 p = rb.position;
                float dz = planeZ - p.z;
                if (Mathf.Abs(dz) > 0.0005f)
                {
                    p.z += dz * pull;
                    rb.position = p;
                }
            }
        }

        // ---------------- UI-facing API (host client) ----------------

        public void UiToggle() { if (_enabled) UiDisable(); else UiEnable(); }

        public void UiEnable()
        {
            _autoStarted = true; // a manual toggle counts as the auto-start
            EnableMirrorFor(LocalClientId(), LocalClientId(), LocalPlayer());
        }

        public void UiDisable() { _autoStarted = true; DisableMirror(); }

        public void UiSetMode(MirrorMode m) => SetMode(LocalClientId(), m == MirrorMode.Point ? "point" : "plane");

        public void UiSetPuckLock(bool on) => SetPuckLock(LocalClientId(), on ? "on" : "off");

        public void UiSetTargetByName(string n) => EnableMirrorByName(LocalClientId(), n);

        // ---------------- Helpers ----------------

        private static ulong LocalClientId()
            => NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0UL;

        private static Player LocalPlayer()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null) return null;
            try
            {
                var po = nm.LocalClient != null ? nm.LocalClient.PlayerObject : null;
                if (po != null) { var p = po.GetComponent<Player>(); if (p != null) return p; }
            }
            catch { }
            return MonoBehaviourSingleton<PlayerManager>.Instance?.GetPlayerByClientId(nm.LocalClientId);
        }

        private static PlayerTeam Opposite(PlayerTeam t)
        {
            if (t == PlayerTeam.Red) return PlayerTeam.Blue;
            if (t == PlayerTeam.Blue) return PlayerTeam.Red;
            return PlayerTeam.Blue; // target has no team -> put the bot on Blue
        }

        private static string Name(Player p)
        {
            try { return p?.Username != null ? p.Username.Value.ToString() : "player"; }
            catch { return "player"; }
        }

        private static bool IsAdmin(ulong clientId)
        {
            try
            {
                var p = MonoBehaviourSingleton<PlayerManager>.Instance?.GetPlayerByClientId(clientId);
                if (p == null) return false;
                // AdminLevel is a NetworkVariable<int> on Player in B897; >0 means staff.
                return p.AdminLevel != null && p.AdminLevel.Value > 0;
            }
            catch { return false; }
        }

        private string Status()
        {
            return "BlackMirror: " + (_enabled ? "ON" : "OFF") +
                   " | mode=" + MirrorCfg.Mode +
                   " | puckLock=" + (_puckLock ? "on" : "off") +
                   " | bot=" + (Bot != null ? "alive" : "none");
        }

        private static PlayerCustomizationState StockCustomization()
        {
            // Stock catalog IDs so the bot isn't a blank white model. -1 = "use server default".
            return new PlayerCustomizationState
            {
                FlagID = -1, MustacheID = -1, BeardID = -1,
                HeadgearIDBlueAttacker = 513, HeadgearIDRedAttacker = 513,
                HeadgearIDBlueGoalie = 526, HeadgearIDRedGoalie = 526,
                JerseyIDBlueAttacker = 2048, JerseyIDRedAttacker = 2048,
                JerseyIDBlueGoalie = 2048, JerseyIDRedGoalie = 2048,
                StickSkinIDBlueAttacker = 2621, StickSkinIDRedAttacker = 2621,
                StickSkinIDBlueGoalie = 2621, StickSkinIDRedGoalie = 2621,
                StickShaftTapeIDBlueAttacker = -1, StickShaftTapeIDRedAttacker = -1,
                StickShaftTapeIDBlueGoalie = -1, StickShaftTapeIDRedGoalie = -1,
                StickBladeTapeIDBlueAttacker = -1, StickBladeTapeIDRedAttacker = -1,
                StickBladeTapeIDBlueGoalie = -1, StickBladeTapeIDRedGoalie = -1,
            };
        }

        // ---- system chat (queued, drained on the main thread once a frame) ----

        private struct Pending { public ulong ClientId; public string Text; }
        private readonly Queue<Pending> _chatQueue = new Queue<Pending>();

        private void Reply(ulong clientId, string text)
        {
            _chatQueue.Enqueue(new Pending { ClientId = clientId, Text = "<size=70%><color=#9b59ff>[Mirror]</color> " + text + "</size>" });
        }

        private void FlushChat()
        {
            if (_chatQueue.Count == 0) return;
            var chat = NetworkBehaviourSingleton<ChatManager>.Instance;
            if (chat == null) return;
            while (_chatQueue.Count > 0)
            {
                var m = _chatQueue.Dequeue();
                try
                {
                    if (m.ClientId == 0UL) chat.Server_BroadcastChatMessage(m.Text, null);
                    else chat.Server_SendChatMessage(m.Text, null, new ulong[] { m.ClientId });
                }
                catch { }
            }
        }
    }
}
