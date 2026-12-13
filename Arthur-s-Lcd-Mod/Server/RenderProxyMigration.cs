using System;
using System.Collections.Generic;
using Acrux.Lcd;
using LcdMod.Common.Config;
using LcdMod.Common.Config.Components;
using LcdMod.Common.Config.Models;
using LcdMod.Common.Helpers;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRage.Utils;

namespace LcdMod.Server
{
    /// <summary>
    /// The Render Proxy moved from this mod (LcdMod_RenderProxy, app 25) to Acrux UI (Acrux_RenderProxy). Proxy panels
    /// in older worlds and pasted blueprints keep their host and offset: the server copies them into Acrux UI's settings
    /// and switches the panel's script. The old settings stay in this mod's config, untouched.
    /// The script name cannot be relied on: a client that finds no script for an id sets the panel's script to none
    /// (MyTextPanelComponent.SelectScriptToDraw, synced and saved), and in single player that happens while the world
    /// loads, before BeforeStart. So a panel is migrated from this mod's config (a surface that ran app 25) when Acrux
    /// UI has no proxy settings for it yet, and its script is the old one, none, or already Acrux's.
    /// </summary>
    internal static class RenderProxyMigration
    {
        const string LEGACY_SCRIPT_ID = "LcdMod_RenderProxy";
        const int LEGACY_APP_TYPE_ID = 25;
        // Acrux UI's Render Proxy settings (RenderProxySettingsStore there); present once a panel was set up.
        static readonly Guid AcruxProxySettingsGuid = new Guid("0a69f110-99ef-4fe0-9cc7-7dc848f7833f");

        static readonly List<IMySlimBlock> Blocks = new List<IMySlimBlock>();
        static bool _warnedMissingToolkit;

        public static void MigrateGrid(IMyCubeGrid grid)
        {
            if (grid == null || grid.MarkedForClose)
                return;
            Blocks.Clear();
            grid.GetBlocks(Blocks, block => block.FatBlock is IMyTextPanel);
            try
            {
                for (int i = 0; i < Blocks.Count; i++)
                    Migrate((IMyTextPanel)Blocks[i].FatBlock);
            }
            finally
            {
                Blocks.Clear();
            }
        }

        static void Migrate(IMyTextPanel panel)
        {
            if (panel == null || panel.MarkedForClose || !MayNeedMigration(panel))
                return;
            SurfaceConfig surface = FindProxySurface(ScreenProviderConfigStorage.TryLoad(panel));
            if (surface == null)
                return;
            if (!Acrux.Toolkit.Ui.IsLoaded)
            {
                if (!_warnedMissingToolkit)
                    LogHelper.Log(MyLogSeverity.Warning,
                        "Acrux UI is not loaded; Render Proxy panels keep the retired LcdMod_RenderProxy script.");
                _warnedMissingToolkit = true;
                return;
            }

            long host = 0L;
            int x = 0;
            int y = 0;
            bool autoAdjust = true;
            {
                var reference = surface.TryGet<BlockReferenceConfigComponent>(Constants.RENDER_PROXY_REFERENCE);
                var proxy = surface.TryGetComponent<RenderProxyConfigComponent>();
                if (reference != null)
                    host = reference.EntityId;
                if (proxy != null)
                {
                    x = proxy.XAxisOffset;
                    y = proxy.YAxisOffset;
                    autoAdjust = proxy.EnableAutoAdjust;
                }
            }

            LcdRenderProxy.Configure(panel, host, x, y, autoAdjust);
            LogHelper.LogInfo("Moved Render Proxy " + panel.EntityId + " (host " + host + ", " + x + ", " + y +
                              ") to Acrux UI.");
        }

        static bool MayNeedMigration(IMyTextPanel panel)
        {
            string value;
            if (panel.Storage != null && panel.Storage.TryGetValue(AcruxProxySettingsGuid, out value) &&
                !string.IsNullOrEmpty(value))
                return false;
            string script = panel.Script ?? string.Empty;
            if (string.Equals(script, LEGACY_SCRIPT_ID, StringComparison.Ordinal) ||
                string.Equals(script, LcdRenderProxy.ScriptId, StringComparison.Ordinal))
                return true;
            return script.Length == 0 && panel.ContentType == ContentType.SCRIPT;
        }

        // The proxy's surface config is the one that ran app 25; the LCD mod kept a proxy's settings on surface 0.
        static SurfaceConfig FindProxySurface(ScreenProviderConfig provider)
        {
            if (provider == null || provider.Surfaces == null)
                return null;
            SurfaceConfig found = null;
            for (int i = 0; i < provider.Surfaces.Count; i++)
            {
                SurfaceConfig surface = provider.Surfaces[i];
                if (surface == null || surface.AppTypeId != LEGACY_APP_TYPE_ID)
                    continue;
                if (found == null || surface.SurfaceIndex == 0)
                    found = surface;
            }
            return found;
        }
    }
}
