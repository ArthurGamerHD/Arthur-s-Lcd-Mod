using Acrux.Styling;
using LcdMod.Client.Apps.Views;
using LcdMod.Client.Games.ManagedDoom;

namespace LcdMod.Client.Apps.Games
{
    internal sealed partial class GamesView : SpriteAppView
    {
        public GamesView()
        {
            InitializeComponent();
            Styles = StyleSheet.LoadFromSource("/Data/Gui/Styles/Fluent/Controls/Games.xaml");
            AddOverlay(new DoomFrameView());
            AddOverlay(new GameInputLayer());
        }
    }
}
