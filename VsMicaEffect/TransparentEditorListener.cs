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
        private sealed class State
        {
            public Brush Original;
            public bool Applied;
        }

        public void TextViewCreated(IWpfTextView textView)
        {
            var state = new State();
            var element = textView.VisualElement;

            // Transparente solo si el editor vive directamente en una ventana con Mica.
            // Si se mueve a una ventana hija o sin Mica, recupera su fondo original.
            void Evaluate()
            {
                var source = PresentationSource.FromVisual(element);
                bool should = VsMicaEffectPackage.Enabled
                    && source?.RootVisual is Window w
                    && VsMicaEffectPackage.IsMicaWindow(w);

                if (should && !state.Applied)
                {
                    state.Original = textView.Background;
                    state.Applied = true;
                    textView.Background = Brushes.Transparent;
                }
                else if (!should && state.Applied)
                {
                    state.Applied = false;
                    textView.Background = state.Original;
                }
            }

            void OnSourceChanged(object s, SourceChangedEventArgs e) => Evaluate();
            System.Action onState = Evaluate;

            // VS vuelve a poner el fondo al cambiar tema o colores: se guarda como nuevo original
            textView.BackgroundBrushChanged += (s, e) =>
            {
                if (state.Applied && e.NewBackgroundBrush != Brushes.Transparent)
                {
                    state.Original = e.NewBackgroundBrush;
                    textView.Background = Brushes.Transparent;
                }
            };

            PresentationSource.AddSourceChangedHandler(element, OnSourceChanged);
            element.Loaded += (s, e) => Evaluate();
            VsMicaEffectPackage.StateChanged += onState;

            textView.Closed += (s, e) =>
            {
                VsMicaEffectPackage.StateChanged -= onState;
                PresentationSource.RemoveSourceChangedHandler(element, OnSourceChanged);
            };

            Evaluate();
        }
    }
}