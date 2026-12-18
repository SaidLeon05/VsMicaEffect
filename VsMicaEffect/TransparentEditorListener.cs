using System.Windows;
using System.Windows.Media;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace VsMicaEffect
{
    [System.ComponentModel.Composition.Export(typeof(IWpfTextViewCreationListener))]
    [ContentType("text")]
    [TextViewRole(PredefinedTextViewRoles.Document)]
    internal sealed class TransparentEditorListener : IWpfTextViewCreationListener
    {
        public void TextViewCreated(IWpfTextView textView)
        {
            var element = textView.VisualElement;
            if (element.IsLoaded)
                Apply(textView);
            else
                element.Loaded += (s, e) => Apply(textView);
        }

        private static void Apply(IWpfTextView textView)
        {
            if (textView.Properties.ContainsProperty(typeof(TransparentEditorListener)))
                return;

            var source = PresentationSource.FromVisual(textView.VisualElement);
            var main = PresentationSource.FromVisual(System.Windows.Application.Current.MainWindow);
            if (source == null || source != main)
                return;

            textView.Properties.AddProperty(typeof(TransparentEditorListener), true);
            textView.Background = Brushes.Transparent;
            textView.BackgroundBrushChanged += (s, e) =>
            {
                if (e.NewBackgroundBrush != Brushes.Transparent)
                    textView.Background = Brushes.Transparent;
            };
        }
    }
}