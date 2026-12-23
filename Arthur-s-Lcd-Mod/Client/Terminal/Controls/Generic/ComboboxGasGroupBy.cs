using System.Collections.Generic;
using LcdMod.Client.Config;
using LcdMod.Common.Config.Components;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.ModAPI;
using VRage.Utils;
using static LcdMod.Common.Helpers.Constants;

namespace LcdMod.Client.Terminal.Controls.Generic
{
    public sealed partial class ComboboxGasGroupBy : TerminalControlsWrapper
    {
        public override IMyTerminalControl TerminalControl { get; }

        public ComboboxGasGroupBy()
        {
            var combo = CreateControl<IMyTerminalControlCombobox>("GasGroupByCombo");
            combo.Getter = Getter;
            combo.Setter = Setter;
            combo.ComboBoxContent = Content;
            combo.Visible = Visible;
            combo.Title = MyStringId.GetOrCompute(MOD_PREFIX + "Gas_GroupBy");
            TerminalControl = combo;
        }

        static void Content(List<MyTerminalControlComboBoxItem> list)
        {
            list.Add(new MyTerminalControlComboBoxItem { Key = 0, Value = MyStringId.GetOrCompute(MOD_PREFIX + "Gas_GroupBy_Block") });
            list.Add(new MyTerminalControlComboBoxItem { Key = 1, Value = MyStringId.GetOrCompute(MOD_PREFIX + "Gas_GroupBy_Subtype") });
            list.Add(new MyTerminalControlComboBoxItem { Key = 2, Value = MyStringId.GetOrCompute(MOD_PREFIX + "Gas_GroupBy_Gas") });
        }

        static long Getter(IMyTerminalBlock block)
        {
            var config = ConfigManager.GetComponentForTerminalApp<GasConfigComponent>(block);
            if (config == null || config.GroupByInternal < 0 || config.GroupByInternal > 2)
                return 0;
            return config.GroupByInternal;
        }

        static void Setter(IMyTerminalBlock block, long value)
        {
            if (value < 0 || value > 2)
                return;
            ConfigManager.ModifyComponentForTerminalApp<GasConfigComponent>(
                block,
                config => config.GroupByInternal = (int)value);
        }
    }
}
