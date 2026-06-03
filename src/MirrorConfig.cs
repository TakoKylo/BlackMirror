// MirrorConfig.cs - configuration for the BlackMirror mod.
//
// BlackMirror spawns a bot on the opposing team and, every physics tick, copies
// the *mirrored live pose* of a target player onto the bot's body + stick. Because
// the bot's pose is re-derived from the source each FixedUpdate (it never integrates
// its own physics), it cannot drift out of sync with the player it mirrors.

using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace BlackMirror
{
    public enum MirrorMode
    {
        // True reflection across the centre line (plane normal = world Z).
        // Flips left/right (chirality): your right-hand move shows as the bot's left.
        Plane,
        // 180 degrees rotation about centre ice. A "shadow" opponent always directly
        // across the centre dot. Chirality preserved; physically the cleanest.
        Point
    }

    [Serializable]
    public class MirrorConfig
    {
        public int ConfigVersion = 1;

        // Auto-enable the mirror on load, mirroring the host's local player. Turning it off
        // in-game (or here) keeps it off for the session.
        public bool StartEnabled = true;

        // Mirror the target's head free-look (where they're looking with the look button).
        public bool MirrorFreeLook = true;

        // Clone the target's name, number, handedness and full cosmetic loadout onto the bot.
        public bool CloneAppearance = true;

        // "Plane" (true reflection, default) or "Point".
        public string MirrorMode = "Plane";

        // Centre of the rink. Puck/net axis runs along Z (nets near z = +/-40.23),
        // so the mirror plane is z = MirrorPlaneZ. Centre ice is the world origin.
        public float MirrorPlaneZ = 0f;
        public float MirrorCenterX = 0f;   // only used by Point mode

        // Plane mirror flips the stick to the opposite hand + flips blade-angle sign so
        // the reflection reads correctly. Disable to keep the bot same-handed as you.
        public bool FlipHandednessInPlaneMode = true;

        // THE MIRROR PARADOX: in a true reflection the bot imparts the equal-and-opposite
        // Z (toward/away-from-net) force on the puck, so net forward/back progress cancels
        // and the puck can only travel left<->right along the mirror line. We enforce that
        // here by zeroing the puck's mirror-normal (Z) velocity and easing it onto the
        // mirror plane. Only applies in Plane mode.
        public bool LockPuckToMirrorPlane = true;
        // How quickly the puck is drawn back onto the mirror line (0 = never, 1 = instant).
        public float PuckPlanePull = 0.12f;

        // Bot identity. A fake client id well clear of MaxPractice's bots
        // (1111111/1111112 goalies, 3333333+/4444444+ traffic/passers).
        public string BotName = "Mirror";
        public int BotNumber = 87;

        // Restrict /mirror to server admins. When false, anyone on the server may toggle it
        // (fine for a solo host). Admin level is read from Player.AdminLevel when available.
        public bool AdminOnly = false;
    }

    public static class MirrorCfg
    {
        public static MirrorConfig Config { get; private set; } = new MirrorConfig();

        private static string _dir;
        private static string _file;

        private static string Dir
        {
            get
            {
                if (_dir != null) return _dir;
                // Standard Puck-mod convention: <install>/config
                _dir = Path.Combine(Path.GetFullPath("."), "config");
                if (!Directory.Exists(_dir)) Directory.CreateDirectory(_dir);
                return _dir;
            }
        }

        private static string File_ => _file ??= Path.Combine(Dir, "blackmirror.json");

        public static MirrorMode Mode =>
            string.Equals(Config.MirrorMode, "Point", StringComparison.OrdinalIgnoreCase)
                ? MirrorMode.Point
                : MirrorMode.Plane;

        public static void Initialize()
        {
            try
            {
                if (!File.Exists(File_))
                {
                    File.WriteAllText(File_, JsonUtility.ToJson(new MirrorConfig(), true));
                    Log("Created config at " + File_);
                }
                Reload();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[BlackMirror] Config init failed: " + ex.Message);
                Config = new MirrorConfig();
            }
        }

        public static void Reload()
        {
            try
            {
                if (!File.Exists(File_)) { Config = new MirrorConfig(); return; }
                string raw = File.ReadAllText(File_);
                // Tolerate // comments, /* */ comments and trailing commas.
                string clean = Regex.Replace(
                    Regex.Replace(
                        Regex.Replace(raw, @"//.*?$", "", RegexOptions.Multiline),
                        @"/\*.*?\*/", "", RegexOptions.Singleline),
                    @",\s*(\}|\])", "$1");
                var cfg = new MirrorConfig();
                JsonUtility.FromJsonOverwrite(clean, cfg);
                Config = cfg;
                Log("Config loaded");
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[BlackMirror] Config load failed: " + ex.Message);
                Config = new MirrorConfig();
            }
        }

        public static void Save()
        {
            try { File.WriteAllText(File_, JsonUtility.ToJson(Config, true)); }
            catch (Exception ex) { Debug.LogWarning("[BlackMirror] Config save failed: " + ex.Message); }
        }

        public static void Log(string m) => Debug.Log("[BlackMirror] " + m);
    }
}
