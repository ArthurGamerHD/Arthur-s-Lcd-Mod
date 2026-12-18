using System;
using System.Collections.Generic;
using Acrux.Controls;
using Acrux.Core.Input;
using Acrux.Core.Invalidation;
using Acrux.Core.PropertySystem;
using LcdMod.Client.Extensions;
using VRageMath;

namespace LcdMod.Client.Games
{
    /// <summary>The games' menu bar: an ADK <see cref="Menu"/> rebuilt from <see cref="GlobalMenuEntry"/> data.</summary>
    internal sealed class GameMenuBar : Menu
    {
        public static readonly StyledProperty<IReadOnlyList<GlobalMenuEntry>> EntriesProperty =
            StyledProperty.Register<GameMenuBar, IReadOnlyList<GlobalMenuEntry>>(nameof(Entries), null, UiInvalidation.Measure);
        public static readonly StyledProperty<int> VersionProperty =
            StyledProperty.Register<GameMenuBar, int>(nameof(Version), 0, UiInvalidation.Measure);

        IReadOnlyList<GlobalMenuEntry> _built;
        int _builtVersion = -1;

        // The toolkit's menu sizes are fixed; these follow the surface's Scale and font size. Dropdowns are overlays,
        // outside this element's children, so they reach these resources and the game-menu styles through their owner.
        public GameMenuBar()
        {
            Resources.Add("gameMenuFontSize", (Func<float>)(() => .58f * LayoutScale * FontScale));
            Resources.Add("gameMenuItemPadding", (Func<Vector4>)(() => new Vector4(12f, 5f, 12f, 5f) * LayoutScale));
            Resources.Add("gameMenuIconSize", (Func<float>)(() => 16f * LayoutScale));
            Resources.Add("gameMenuIconMargin", (Func<Vector4>)(() => new Vector4(0f, 0f, 8f, 0f) * LayoutScale));
            Resources.Add("gameMenuArrowSize", (Func<float>)(() => 10f * LayoutScale));
            Resources.Add("gameMenuArrowMargin", (Func<Vector4>)(() => new Vector4(12f, 0f, 0f, 0f) * LayoutScale));
        }

        float LayoutScale
        {
            get { float value; return TryFindResource("layoutScale", out value) && value > 0f ? value : 1f; }
        }

        float FontScale
        {
            get { float value; return TryFindResource("fontScale", out value) && value > 0f ? value : 1f; }
        }

        public IReadOnlyList<GlobalMenuEntry> Entries
        {
            get { return GetValue(EntriesProperty); }
            set { SetValue(EntriesProperty, value); }
        }

        public int Version
        {
            get { return GetValue(VersionProperty); }
            set { SetValue(VersionProperty, value); }
        }

        protected override void OnPropertyChanged(IStyledProperty property)
        {
            base.OnPropertyChanged(property);
            if (property == EntriesProperty || property == VersionProperty)
                Rebuild();
        }

        void Rebuild()
        {
            IReadOnlyList<GlobalMenuEntry> entries = Entries;
            if (ReferenceEquals(entries, _built) && Version == _builtVersion)
                return;
            _built = entries;
            _builtVersion = Version;
            Close();
            Items.Clear();
            if (entries == null)
                return;
            for (int i = 0; i < entries.Count; i++)
                Items.Add(Create(entries[i]));
        }

        static MenuItem Create(GlobalMenuEntry entry)
        {
            var item = new MenuItem { Header = entry.MenuItem, Icon = entry.Icon }.WithClass("game-menu");
            if (entry.HasChildren)
            {
                for (int i = 0; i < entry.Children.Count; i++)
                    item.Items.Add(Create(entry.Children[i]));
            }
            else if (entry.OnClick != null)
            {
                item.Command = new DelegateCommand(_ => entry.OnClick(entry.DataContext ?? entry, item));
            }
            return item;
        }
    }
}
