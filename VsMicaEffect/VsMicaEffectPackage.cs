using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace VsMicaEffect
{
    [ProvideAutoLoad(VSConstants.UICONTEXT.ShellInitialized_string, PackageAutoLoadFlags.BackgroundLoad)]
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [Guid(VsMicaEffectPackage.PackageGuidString)]
    public sealed class VsMicaEffectPackage : AsyncPackage
    {
        public const string PackageGuidString = "b1b0bd43-83e2-4f79-aa08-74d99c4c692e";

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS { public int Left, Right, Top, Bottom; }

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

        private static void ApplyDwm(IntPtr hwnd)
        {
            int dark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE

            int backdrop = 2;
            DwmSetWindowAttribute(hwnd, 38, ref backdrop, sizeof(int)); // DWMWA_SYSTEMBACKDROP_TYPE = Mica

            var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);
        }

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // WM_SETTINGCHANGE, WM_THEMECHANGED, WM_DWMCOMPOSITIONCHANGED
            if (msg == 0x001A || msg == 0x031A || msg == 0x031E)
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => ApplyDwm(hwnd)));
            return IntPtr.Zero;
        }

        private static readonly Color[] Targets =
        {
            Color.FromRgb(0x1C, 0x1C, 0x1C),
            Color.FromRgb(0x28, 0x28, 0x28),
            Color.FromRgb(0x1F, 0x1F, 0x1F),
            Color.FromRgb(0x1E, 0x1E, 0x1E)
        };

        private bool _dirty = true;

        private static void ClearBackgrounds(DependencyObject node)
        {
            var dp = node is Control ? Control.BackgroundProperty
                   : node is Panel ? Panel.BackgroundProperty
                   : node is Border ? Border.BackgroundProperty
                   : null;

            if (dp != null && node.GetValue(dp) is SolidColorBrush b && Array.IndexOf(Targets, b.Color) >= 0)
                node.SetValue(dp, Brushes.Transparent);

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                ClearBackgrounds(VisualTreeHelper.GetChild(node, i));
        }

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

            var window = System.Windows.Application.Current.MainWindow;
            var hwnd = new WindowInteropHelper(window).Handle;

            ApplyDwm(hwnd);

            window.Background = Brushes.Transparent;
            var source = HwndSource.FromHwnd(hwnd);
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
            source.AddHook(WndProc);

            int backdrop = 2; // DWMSBT_MAINWINDOW = Mica
            int hr = DwmSetWindowAttribute(hwnd, 38, ref backdrop, sizeof(int)); // 38 = DWMWA_SYSTEMBACKDROP_TYPE
            Debug.WriteLine($"VsMica DWM hr: {hr}");

            window.Background = Brushes.Transparent;
            HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;

            var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);

            window.LayoutUpdated += (s, e) => _dirty = true;

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (s, e) =>
            {
                if (!_dirty) return;
                _dirty = false;
                ClearBackgrounds(window);
            };
            timer.Start();
        }
    }
}