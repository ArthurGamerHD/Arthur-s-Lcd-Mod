using Acrux.Dialogs;
using Generated;
using LcdMod.ChatCommandsGenerated;
using LcdMod.Client.Helpers;

namespace LcdMod.Client.ChatCommands
{
    internal static class MetaChatCommands
    {
        /// <summary>
        /// Shows the list of available chat commands.
        /// </summary>
        /// <loc>LcdMod_ChatCommand_Help_Summary</loc>
        [ChatCommand("Help")]
        public static void CommandHelp()
        {
            NativeDialogs.OpenNativeTextBox(
                LocHelper.GetLoc("LcdMod_ChatCommand_Help_Title"),
                LocHelper.GetLoc("LcdMod_ChatCommand_Help_Subtitle"),
                CommandManager.GetReport(),
                null,
                true);
        }
    }
}
