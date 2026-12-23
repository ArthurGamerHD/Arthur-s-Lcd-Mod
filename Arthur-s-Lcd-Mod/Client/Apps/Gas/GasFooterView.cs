using System;
using Acrux.Controls;
using Acrux.Extensions.SpaceEngineers;
using VRageMath;

namespace LcdMod.Client.Apps.Gas
{
    internal sealed partial class GasFooterView : UserControl
    {
        const float MIN_WIDTH = 64f;
        const float TEXT_PADDING = 34f;
        const float MIN_HEIGHT = 28f;

        public GasFooterView()
        {
            InitializeComponent();
            SpaceEngineersComboBox.SetOpenDirection(GroupByComboBox, ComboBoxOpenDirection.Up);
        }

        protected override Vector2 MeasureOverride(Vector2 availableSize)
        {
            var viewModel = DataContext as GasViewModel;
            if (viewModel != null)
                ApplyScale(viewModel);
            return base.MeasureOverride(availableSize);
        }

        void ApplyScale(GasViewModel viewModel)
        {
            float fontSize = viewModel.FontScale * 0.72f;
            GroupByLabel.FontSize = fontSize;
            SpaceEngineersComboBox.SetTextScale(GroupByComboBox, fontSize);
            if (TextMetrics == null)
                return;

            float width = 0f, height = 0f;
            foreach (string option in viewModel.GroupByOptions)
            {
                Vector2 size = TextMetrics.Measure("White", option, fontSize);
                width = Math.Max(width, size.X);
                height = Math.Max(height, size.Y);
            }
            GroupByComboBox.Width = Math.Max(MIN_WIDTH, width + TEXT_PADDING);
            GroupByComboBox.Height = Math.Max(MIN_HEIGHT, height + 10f);
        }
    }
}
