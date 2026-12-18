using Acrux.Controls;
using Acrux.Core;
using Acrux.Layout;

namespace LcdMod.Client.Extensions
{
    public static class ControlExtensions
    {
        // Acrux's Classes is not a collection, so object initializers cannot use Avalonia's Classes = { "name" }.
        public static T WithClass<T>(this T control, string name) where T : Control
        {
            control.Classes.Add(name);
            return control;
        }

        public static T InCell<T>(this T element, int column, int row) where T : VisualElement
        {
            Grid.SetColumn(element, column);
            Grid.SetRow(element, row);
            return element;
        }

        public static string ClassNames(this Control control)
        {
            Classes classes = control.Classes;
            if (classes.Count == 0)
                return string.Empty;
            var names = new string[classes.Count];
            for (int i = 0; i < names.Length; i++)
                names[i] = classes[i];
            return string.Join(" ", names);
        }
    }
}
