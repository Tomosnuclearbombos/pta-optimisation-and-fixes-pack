using HarmonyLib;
using NO_OPT.Modules;
using NuclearOption.Chat;
using NuclearOption.Networking;

namespace NO_OPT.Client;

// The game's text to speech reads the name as chat shows it: "[player number][rank] Name said: ...". This gives it the
// name alone. Only what the game put in front is dropped, so a clan tag in someone's own Steam name is still read.
[Part(Side.Client, "--- Client - Sound ---", "Voice Skips Rank And Number", true,
    "Chat text to speech says only the player's name before the message, not their rank or player number.")]
internal sealed class ClientChatVoice : Part
{
    private static string NameOnly(string shown)
    {
        foreach (var player in UnitRegistry.playerLookup.Values)
        {
            var name = player?.GetPlayerName();
            if (name == null || name.GetDisplayName(PlayerNameContext.ChatOrLeaderboard).ProfanityFilter() != shown)
                continue;
            var alone = (PlayerSettings.chatFilter ? name.GetCensoredName() : name.SanitizedName).ProfanityFilter();
            return string.IsNullOrWhiteSpace(alone) ? shown : alone;
        }
        return shown;   // server messages, and anyone who has just left
    }

    [HarmonyPatch]
    private static class Patches
    {
        [HarmonyPatch(typeof(ChatManager), nameof(ChatManager.RunTTS))]
        [HarmonyPrefix]
        private static void BeforeSpeaking(ref string playerName)
        {
            try { playerName = NameOnly(playerName); }
            catch (System.Exception e) { Plugin.LogError($"Chat voice name left as it was: {e.Message}"); }
        }
    }
}
