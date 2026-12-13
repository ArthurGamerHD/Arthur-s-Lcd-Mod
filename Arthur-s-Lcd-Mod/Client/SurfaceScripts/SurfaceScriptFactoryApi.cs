using System;
using System.Collections.Generic;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.ModAPI;
using VRageMath;
using IMyTextSurface = Sandbox.ModAPI.Ingame.IMyTextSurface;
using IngameCubeBlock = VRage.Game.ModAPI.Ingame.IMyCubeBlock;

namespace LcdMod.Client.SurfaceScripts
{
    /// <summary>
    /// Hands this mod's surface scripts to mods that register the same script ids (Minimap's map screens). The game
    /// keeps one script per id, the one of the mod loaded last; when that is the other mod, its script creates this
    /// mod's script through these factories, so this mod's version shows whatever the load order.
    /// A mod sends its private reply channel (long) on <see cref="RequestChannel"/> and gets a
    /// Dictionary&lt;string, Func&lt;IMyTextSurface, IMyCubeBlock, Vector2, IMyTextSurfaceScript&gt;&gt; (Ingame
    /// surface and block) keyed by script id; mods that asked before this mod loaded get it on
    /// <see cref="BroadcastChannel"/>.
    /// </summary>
    internal static class SurfaceScriptFactoryApi
    {
        public const long RequestChannel = (LcdMod.Common.Helpers.Constants.WORKSHOP_ID << 8) | 0x51L;
        public const long BroadcastChannel = (LcdMod.Common.Helpers.Constants.WORKSHOP_ID << 8) | 0x52L;

        static Dictionary<string, Func<IMyTextSurface, IngameCubeBlock, Vector2, IMyTextSurfaceScript>> _factories;

        public static void Load()
        {
            _factories = new Dictionary<string, Func<IMyTextSurface, IngameCubeBlock, Vector2, IMyTextSurfaceScript>>
            {
                [PlanetaryMapSurfaceScript.ID] = (surface, block, size) =>
                    new PlanetaryMapSurfaceScript(surface, (VRage.Game.ModAPI.IMyCubeBlock)block, size),
                [StarMapSurfaceScript.ID] = (surface, block, size) =>
                    new StarMapSurfaceScript((Sandbox.ModAPI.IMyTextSurface)surface,
                        (VRage.Game.ModAPI.IMyCubeBlock)block, size)
            };
            MyAPIGateway.Utilities.RegisterMessageHandler(RequestChannel, OnRequest);
            MyAPIGateway.Utilities.SendModMessage(BroadcastChannel, _factories);
        }

        public static void Unload()
        {
            if (_factories == null)
                return;
            MyAPIGateway.Utilities.UnregisterMessageHandler(RequestChannel, OnRequest);
            _factories = null;
        }

        static void OnRequest(object message)
        {
            if (!(message is long) || _factories == null)
                return;
            long reply = (long)message;
            if (reply == RequestChannel || reply == BroadcastChannel)
                return;
            MyAPIGateway.Utilities.SendModMessage(reply, _factories);
        }
    }
}
