using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BetterJoyForCemu.Controller;

namespace BetterJoyForCemu {
    /// <summary>
    /// WPF front-end for WoWJoy. The controller/pedometer engine still lives in
    /// the existing classes; this window only presents state and tuning.
    /// </summary>
    public sealed class WoWJoyUi {
        public Window Window { get; private set; }

        private readonly PedometerService pedometer;
        private DispatcherTimer pedometerTimer;
        private DispatcherTimer controllerTimer;

        private TextBlock txtNameL;
        private TextBlock txtStateL;
        private TextBlock txtBatteryL;
        private ProgressBar barBatteryL;
        private TextBlock txtNameR;
        private TextBlock txtStateR;
        private TextBlock txtBatteryR;
        private ProgressBar barBatteryR;

        private TextBlock txtAction;
        private TextBlock txtImu;
        private TextBlock txtG;
        private Slider sldThreshold;
        private Slider sldHold;
        private TextBlock txtThreshold;
        private TextBlock txtHold;
        private ComboBox cboAxisX;
        private ComboBox cboAxisY;
        private Grid waveHost;
        private WoWJoyWaveform waveform;

        private bool syncingControls;

        private static readonly Brush AccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(79, 195, 247)));
        private static readonly Brush MutedBrush = Freeze(new SolidColorBrush(Color.FromRgb(154, 164, 178)));
        private static readonly Brush ValueBrush = Freeze(new SolidColorBrush(Color.FromRgb(232, 235, 240)));
        private static readonly Brush DangerBrush = Freeze(new SolidColorBrush(Color.FromRgb(226, 92, 92)));
        private static readonly Brush AmberBrush = Freeze(new SolidColorBrush(Color.FromRgb(224, 163, 58)));
        private static readonly Brush OkBrush = Freeze(new SolidColorBrush(Color.FromRgb(79, 195, 247)));

        public WoWJoyUi() {
            pedometer = Program.pedometer;
            LoadWindow();
            FindControls();
            SetupControls();

            pedometerTimer = new DispatcherTimer(DispatcherPriority.Render);
            pedometerTimer.Interval = TimeSpan.FromMilliseconds(33);
            pedometerTimer.Tick += delegate { UpdatePedometer(); };

            controllerTimer = new DispatcherTimer(DispatcherPriority.Background);
            controllerTimer.Interval = TimeSpan.FromMilliseconds(500);
            controllerTimer.Tick += delegate { UpdateControllers(); };

            Window.Closed += delegate {
                try { pedometerTimer.Stop(); } catch { }
                try { controllerTimer.Stop(); } catch { }
                try { if (pedometer != null) pedometer.SaveConfig(); } catch { }
            };

            UpdateControllers();
            UpdatePedometer();
            controllerTimer.Start();
            pedometerTimer.Start();
        }

        private static Brush Freeze(Brush brush) {
            if (brush.CanFreeze) brush.Freeze();
            return brush;
        }

        private void LoadWindow() {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WoWJoyWindow.xaml");
            if (!File.Exists(path))
                throw new FileNotFoundException("WoWJoyWindow.xaml was not copied beside WoWJoy.exe.", path);

            using (FileStream stream = File.OpenRead(path)) {
                Window = (Window)XamlReader.Load(stream);
            }

            Window.Title = "WoWJoy";
            Window.SourceInitialized += delegate { ApplyDarkTitleBar(); };
            try {
                using (System.Drawing.Icon icon = Properties.Resources.betterjoyforcemu_icon) {
                    Window.Icon = Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                }
            } catch { }
        }

        private void FindControls() {
            txtNameL = Find<TextBlock>("txtNameL");
            txtStateL = Find<TextBlock>("txtStateL");
            txtBatteryL = Find<TextBlock>("txtBatteryL");
            barBatteryL = Find<ProgressBar>("barBatteryL");
            txtNameR = Find<TextBlock>("txtNameR");
            txtStateR = Find<TextBlock>("txtStateR");
            txtBatteryR = Find<TextBlock>("txtBatteryR");
            barBatteryR = Find<ProgressBar>("barBatteryR");

            txtAction = Find<TextBlock>("txtAction");
            txtImu = Find<TextBlock>("txtImu");
            txtG = Find<TextBlock>("txtG");
            sldThreshold = Find<Slider>("sldThreshold");
            sldHold = Find<Slider>("sldHold");
            txtThreshold = Find<TextBlock>("txtThreshold");
            txtHold = Find<TextBlock>("txtHold");
            cboAxisX = Find<ComboBox>("cboAxisX");
            cboAxisY = Find<ComboBox>("cboAxisY");
            waveHost = Find<Grid>("WaveHost");
        }

        private T Find<T>(string name) where T : class {
            T value = Window.FindName(name) as T;
            if (value == null)
                throw new InvalidOperationException("WoWJoyWindow.xaml is missing element: " + name);
            return value;
        }

        private void SetupControls() {
            waveform = new WoWJoyWaveform();
            waveform.HorizontalAlignment = HorizontalAlignment.Stretch;
            waveform.VerticalAlignment = VerticalAlignment.Stretch;
            waveHost.Children.Add(waveform);

            sldThreshold.Minimum = PedometerService.MinThresholdG;
            sldThreshold.Maximum = PedometerService.MaxThresholdG;
            sldThreshold.SmallChange = 0.01;
            sldThreshold.LargeChange = 0.05;
            sldThreshold.TickFrequency = 0.01;
            sldThreshold.IsSnapToTickEnabled = true;
            sldThreshold.Value = pedometer != null ? pedometer.ThresholdG : PedometerService.DefaultThresholdG;
            txtThreshold.Text = sldThreshold.Value.ToString("0.00") + " G";
            sldThreshold.ValueChanged += delegate {
                if (pedometer != null) {
                    pedometer.ThresholdG = (float)sldThreshold.Value;
                    pedometer.SaveConfig();
                }
                txtThreshold.Text = sldThreshold.Value.ToString("0.00") + " G";
            };

            sldHold.Minimum = PedometerService.MinHoldSeconds;
            sldHold.Maximum = PedometerService.MaxHoldSeconds;
            sldHold.SmallChange = 0.01;
            sldHold.LargeChange = 0.05;
            sldHold.TickFrequency = 0.01;
            sldHold.IsSnapToTickEnabled = true;
            sldHold.Value = pedometer != null ? pedometer.HoldSeconds : PedometerService.DefaultHoldSeconds;
            txtHold.Text = sldHold.Value.ToString("0.00") + " s";
            sldHold.ValueChanged += delegate {
                if (pedometer != null) {
                    pedometer.HoldSeconds = (float)sldHold.Value;
                    pedometer.SaveConfig();
                }
                txtHold.Text = sldHold.Value.ToString("0.00") + " s";
            };

            cboAxisX.Items.Add("Left stick X");
            cboAxisX.Items.Add("Left stick Y");
            cboAxisX.Items.Add("Right stick X");
            cboAxisX.Items.Add("Right stick Y");
            cboAxisX.SelectedIndex = pedometer != null ? (int)pedometer.LeftStickXTarget : 0;
            cboAxisX.SelectionChanged += delegate {
                if (syncingControls || pedometer == null) return;
                if (cboAxisX.SelectedIndex < 0 || cboAxisX.SelectedIndex > 3) return;
                pedometer.LeftStickXTarget = (StickAxisTarget)cboAxisX.SelectedIndex;
                pedometer.SaveConfig();
            };

            cboAxisY.Items.Add("Left stick X");
            cboAxisY.Items.Add("Left stick Y");
            cboAxisY.Items.Add("Right stick X");
            cboAxisY.Items.Add("Right stick Y");
            cboAxisY.SelectedIndex = pedometer != null ? (int)pedometer.LeftStickYTarget : 1;
            cboAxisY.SelectionChanged += delegate {
                if (syncingControls || pedometer == null) return;
                if (cboAxisY.SelectedIndex < 0 || cboAxisY.SelectedIndex > 3) return;
                pedometer.LeftStickYTarget = (StickAxisTarget)cboAxisY.SelectedIndex;
                pedometer.SaveConfig();
            };
        }

        private void UpdatePedometer() {
            if (pedometer == null) return;

            PedometerSnapshot snap = pedometer.GetSnapshot();

            txtAction.Text = snap.Moving ? "Running - Left Stick Y = 1.0" : "Idle";
            txtAction.Foreground = snap.Moving ? AccentBrush : ValueBrush;
            txtImu.Text = BuildImuText(snap);
            txtImu.Foreground = snap.ImuStatus == PedometerImuStatus.Stale ? DangerBrush : MutedBrush;
            txtG.Text = String.Format("{0:0.00} G", snap.DynamicG);

            waveform.Snapshot = snap;
            waveform.ThresholdG = snap.ThresholdG;

            // Keep the controls in sync if the service was changed elsewhere.
            syncingControls = true;
            try {
                int sx = (int)pedometer.LeftStickXTarget;
                if (sx >= 0 && sx < cboAxisX.Items.Count && cboAxisX.SelectedIndex != sx)
                    cboAxisX.SelectedIndex = sx;
                int sy = (int)pedometer.LeftStickYTarget;
                if (sy >= 0 && sy < cboAxisY.Items.Count && cboAxisY.SelectedIndex != sy)
                    cboAxisY.SelectedIndex = sy;
            } finally {
                syncingControls = false;
            }
        }

        private void UpdateControllers() {
            Joycon left = null;
            Joycon right = null;
            Joycon pro = null;

            if (Program.mgr != null) {
                Joycon[] snapshot;
                try {
                    snapshot = new Joycon[Program.mgr.j.Count];
                    Program.mgr.j.CopyTo(snapshot, 0);
                } catch {
                    snapshot = new Joycon[0];
                }

                for (int i = 0; i < snapshot.Length; i++) {
                    Joycon jc = snapshot[i];
                    if (jc == null || !jc.IsAttached) continue;
                    if (jc.isPro) pro = jc;
                    else if (jc.isLeft) left = jc;
                    else right = jc;
                }
            }

            if (left == null && pro != null) left = pro;

            UpdateCard(left, "Left Joy-Con", txtNameL, txtStateL, txtBatteryL, barBatteryL);
            UpdateCard(right, "Right Joy-Con", txtNameR, txtStateR, txtBatteryR, barBatteryR);
        }

        private static void UpdateCard(Joycon jc, string fallbackName, TextBlock name, TextBlock state, TextBlock battery, ProgressBar bar) {
            name.Text = fallbackName;

            if (jc == null) {
                state.Text = "Not connected";
                state.Foreground = MutedBrush;
                battery.Text = "--";
                battery.Foreground = MutedBrush;
                bar.Value = 0;
                bar.Foreground = MutedBrush;
                return;
            }

            if (jc.isPro) name.Text = "Pro Controller";
            else name.Text = jc.isLeft ? "Left Joy-Con" : "Right Joy-Con";

            bool paired = jc.other != null && jc.other != jc;
            state.Text = paired ? "Connected / Paired" : "Connected";
            state.Foreground = AccentBrush;

            int percent = BatteryPercent(jc);
            if (percent < 0) {
                battery.Text = "--";
                battery.Foreground = MutedBrush;
                bar.Value = 0;
                bar.Foreground = MutedBrush;
            } else {
                battery.Text = percent + "%";
                battery.Foreground = ValueBrush;
                bar.Value = percent;
                bar.Foreground = BatteryBrush(percent);
            }
        }

        private static int BatteryPercent(Joycon jc) {
            if (jc == null || jc.battery < 0) return -1;
            int percent = jc.battery * 25; // BetterJoy reports levels 0..4
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            return percent;
        }

        private static Brush BatteryBrush(int percent) {
            if (percent <= 25) return DangerBrush;
            if (percent <= 50) return AmberBrush;
            return OkBrush;
        }

        private static string BuildImuText(PedometerSnapshot snap) {
            string owner = String.IsNullOrEmpty(snap.OwnerName) ? "no controller" : snap.OwnerName;
            switch (snap.ImuStatus) {
                case PedometerImuStatus.NoController:
                    return "IMU: no controller connected";
                case PedometerImuStatus.Unsupported:
                    return "IMU: unsupported controller (SNES/N64)";
                case PedometerImuStatus.Disabled:
                    return "IMU: disabled (EnableIMU=false)";
                case PedometerImuStatus.XInputDisabled:
                    return "IMU: ready, but XInput output is disabled";
                case PedometerImuStatus.Waiting:
                    return "IMU: waiting for data - " + owner;
                case PedometerImuStatus.Stale:
                    return String.Format("IMU: stale ({0:0} ms) - {1}", snap.LastSampleAgeMs, owner);
                default:
                    return String.Format("IMU: live - {0}  ({1:0.00} G)", owner, snap.DynamicG);
            }
        }

        private void ApplyDarkTitleBar() {
            try {
                IntPtr hwnd = new WindowInteropHelper(Window).Handle;
                int enabled = 1;
                // DWMWA_USE_IMMERSIVE_DARK_MODE (20 on Win10 2004+, 19 on older)
                DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int));
                DwmSetWindowAttribute(hwnd, 19, ref enabled, sizeof(int));
            } catch { }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
