// BotHidePatches.cs - keep the mirror bot from being treated as a real player.
//
// The bot is a fake networked Player on a fake client id. Left unfiltered the game would
// count it for team balance / votes / faceoff management and attribute puck touches to it.
// These patches (same approach MaxPractice uses for its AI goalies) hide it from the
// player lists, fix the "server full" slot accounting, suppress its join/leave chat, and
// drop it from puck-touch attribution. Physics/colliders are untouched, so it still
// blocks the puck.

using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Unity.Netcode;

namespace BlackMirror
{
    [HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.GetPlayers))]
    public static class HideBotFromGetPlayers
    {
        [HarmonyPostfix]
        public static void Postfix(ref List<Player> __result)
        {
            if (MirrorManager.Bot == null || __result == null) return;
            __result = __result.Where(p => !MirrorManager.IsMirrorBot(p)).ToList();
        }
    }

    [HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.GetSpawnedPlayers))]
    public static class HideBotFromGetSpawnedPlayers
    {
        [HarmonyPostfix]
        public static void Postfix(ref List<Player> __result)
        {
            if (MirrorManager.Bot == null || __result == null) return;
            __result = __result.Where(p => !MirrorManager.IsMirrorBot(p)).ToList();
        }
    }

    // Suppress "<bot> has joined/left the server" system chat.
    [HarmonyPatch(typeof(ChatManager), nameof(ChatManager.Server_BroadcastChatMessage), new[] { typeof(string), typeof(string) })]
    public static class SuppressBotJoinLeave
    {
        [HarmonyPrefix]
        public static bool Prefix(string content)
        {
            if (content == null || MirrorManager.Bot == null) return true;
            string bot = MirrorManager.BotDisplayName;
            if (!string.IsNullOrEmpty(bot) && content.Contains(bot) &&
                (content.Contains("has joined the server") || content.Contains("has left the server")))
                return false; // swallow
            return true;
        }
    }

    // A NetworkObject.Despawn() on the fake client leaves its entry in ConnectedClientsList
    // (no transport connection to close), so the slot stays consumed. Don't let that wrongly
    // reject real players with "server full".
    [HarmonyPatch(typeof(ConnectionApprovalManager), nameof(ConnectionApprovalManager.GetConnectionRejectionCode))]
    public static class FixServerFullForBot
    {
        [HarmonyPostfix]
        public static void Postfix(ConnectionApprovalManager __instance, ConnectionApproval connectionApproval, ref ConnectionRejectionCode? __result)
        {
            if (__result != ConnectionRejectionCode.ServerFull) return;
            try
            {
                var cfg = __instance.ServerManager.ServerConfig;
                int realCount = NetworkManager.Singleton.ConnectedClientsList.Count(c =>
                    c.ClientId != connectionApproval.ClientID && !MirrorManager.IsMirrorBotClientId(c.ClientId));
                if (realCount < cfg.maxPlayers) __result = null; // approve
            }
            catch { }
        }
    }

    // Don't attribute puck touches (last-touch / assists) to the mirror.
    [HarmonyPatch(typeof(Puck), nameof(Puck.GetPlayerCollisions))]
    public static class FilterBotFromCollisions
    {
        [HarmonyPostfix]
        public static void Postfix(ref List<KeyValuePair<Player, float>> __result)
        {
            if (MirrorManager.Bot == null || __result == null) return;
            __result = __result.Where(kvp => !MirrorManager.IsMirrorBot(kvp.Key)).ToList();
        }
    }
}
