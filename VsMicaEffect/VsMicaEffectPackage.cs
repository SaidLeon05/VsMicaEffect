using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using System;
using System.Collections.Generic;
using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Task = System.Threading.Tasks.Task;

namespace VsMicaEffect
{
    [ProvideAutoLoad(VSConstants.UICONTEXT.ShellInitialized_string, PackageAutoLoadFlags.BackgroundLoad)]
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [Guid(PackageGuidString)]
    public sealed class VsMicaEffectPackage : AsyncPackage
    {
        public const string PackageGuidString = "b1b0bd43-83e2-4f79-aa08-74d99c4c692e";
        private static readonly Guid CommandSet = new Guid("6f1c2a9e-3b7d-4c55-9a1e-2d8f4b6c7e31");
        private const int ToggleCommandId = 0x0100;

        // Estado global, lo consulta TransparentEditorListener
        public static bool Enabled { get; private set; } = true;
        public static event Action StateChanged;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS { public int Left, Right, Top, Bottom; }

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

        private sealed class WindowState
        {
            public object OriginalBackground;
            public Color OriginalCompositionColor;
            public bool Dirty = true;
        }

        private static readonly Dictionary<Window, WindowState> Windows = new Dictionary<Window, WindowState>();
        private static readonly List<(WeakReference<DependencyObject> Element, DependencyProperty Property, object Original)> Cleared =
            new List<(WeakReference<DependencyObject>, DependencyProperty, object)>();

        private MenuCommand _toggle;
        private DispatcherTimer _timer;

        public static bool IsMicaWindow(Window w) => w != null && Windows.ContainsKey(w);

        // Pendiente 1: cualquier gris neutro entre #181818 y #2E2E2E
        private static bool IsTarget(Color c) =>
            c.A == 255 && c.R == c.G && c.G == c.B && c.R >= 0x18 && c.R <= 0x2E;

        // Pendiente 3: ventana principal y ventanas flotantes de VS (no dialogos)
        private static bool IsCandidate(Window w) =>
            w == System.Windows.Application.Current.MainWindow || w.GetType().Name == "FloatingWindow";

        private static void ApplyDwm(IntPtr hwnd, bool on)
        {
            if (on)
            {
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            }

            int backdrop = on ? 2 : 1; // 2 = Mica, 1 = ninguno
            DwmSetWindowAttribute(hwnd, 38, ref backdrop, sizeof(int)); // DWMWA_SYSTEMBACKDROP_TYPE

            int m = on ? -1 : 0;
            var margins = new MARGINS { Left = m, Right = m, Top = m, Bottom = m };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);
        }

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // WM_SETTINGCHANGE, WM_THEMECHANGED, WM_DWMCOMPOSITIONCHANGED
            if (Enabled && (msg == 0x001A || msg == 0x031A || msg == 0x031E))
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => ApplyDwm(hwnd, true)));
            return IntPtr.Zero;
        }

        private static void ApplyWindow(Window w, WindowState st, bool on)
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            var source = HwndSource.FromHwnd(hwnd);
            if (source == null) return;

            ApplyDwm(hwnd, on);

            if (on)
            {
                w.Background = Brushes.Transparent;
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
                st.Dirty = true;
            }
            else
            {
                if (st.OriginalBackground == DependencyProperty.UnsetValue)
                    w.ClearValue(Control.BackgroundProperty);
                else
                    w.SetValue(Control.BackgroundProperty, st.OriginalBackground);
                source.CompositionTarget.BackgroundColor = st.OriginalCompositionColor;
            }
        }

        private static void Attach(Window w)
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;
            var source = HwndSource.FromHwnd(hwnd);
            if (source == null) return;

            var st = new WindowState
            {
                OriginalBackground = w.ReadLocalValue(Control.BackgroundProperty),
                OriginalCompositionColor = source.CompositionTarget.BackgroundColor
            };
            Windows[w] = st;

            source.AddHook(WndProc);
            w.LayoutUpdated += (s, e) => st.Dirty = true;
            w.Closed += (s, e) => Windows.Remove(w);

            if (Enabled) ApplyWindow(w, st, true);
            StateChanged?.Invoke();
        }

        private static void ClearBackgrounds(DependencyObject node)
        {
            var dp = node is Control ? Control.BackgroundProperty
                   : node is Panel ? Panel.BackgroundProperty
                   : node is Border ? Border.BackgroundProperty
                   : null;

            if (dp != null && node.GetValue(dp) is SolidColorBrush b && IsTarget(b.Color))
            {
                Cleared.Add((new WeakReference<DependencyObject>(node), dp, node.ReadLocalValue(dp)));
                node.SetValue(dp, Brushes.Transparent);
            }

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                ClearBackgrounds(VisualTreeHelper.GetChild(node, i));
        }

        private static void RestoreBackgrounds()
        {
            foreach (var (element, property, original) in Cleared)
            {
                if (!element.TryGetTarget(out var node)) continue;
                if (original == DependencyProperty.UnsetValue)
                    node.ClearValue(property);
                else
                    node.SetValue(property, original);
            }
            Cleared.Clear();
        }

        private static void Tick()
        {
            if (!Enabled) return;

            foreach (Window w in System.Windows.Application.Current.Windows)
                if (!Windows.ContainsKey(w) && w.IsLoaded && IsCandidate(w))
                    Attach(w);

            foreach (var kv in Windows)
            {
                if (!kv.Value.Dirty) continue;
                kv.Value.Dirty = false;
                ClearBackgrounds(kv.Key);
            }
        }

        // Pendiente 4: Herramientas > Alternar Mica
        private void Toggle()
        {
            Enabled = !Enabled;
            _toggle.Checked = Enabled;

            foreach (var kv in Windows)
                ApplyWindow(kv.Key, kv.Value, Enabled);

            if (!Enabled) RestoreBackgrounds();

            StateChanged?.Invoke();
        }

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

            if (await GetServiceAsync(typeof(IMenuCommandService)) is IMenuCommandService mcs)
            {
                _toggle = new MenuCommand((s, e) => Toggle(), new CommandID(CommandSet, ToggleCommandId)) { Checked = Enabled };
                mcs.AddCommand(_toggle);
            }

            Attach(System.Windows.Application.Current.MainWindow);

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _timer.Tick += (s, e) => Tick();
            _timer.Start();
        }
    }
}