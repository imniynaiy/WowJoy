using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Configuration;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;

namespace BetterJoyForCemu {
    public partial class MainForm : Form {
        public bool allowCalibration = Boolean.Parse(ConfigurationManager.AppSettings["AllowCalibration"]);
        public List<Button> con, loc;
        public bool calibrate;
        public List<KeyValuePair<string, float[]>> caliData;
        private Timer countDown;
        private int count;
        public List<int> xG, yG, zG, xA, yA, zA;
        public bool shakeInputEnabled = Boolean.Parse(ConfigurationManager.AppSettings["EnableShakeInput"]);
        public float shakeSesitivity = float.Parse(ConfigurationManager.AppSettings["ShakeInputSensitivity"]);
        public float shakeDelay = float.Parse(ConfigurationManager.AppSettings["ShakeInputDelay"]);
        private PedometerForm pedometerForm;
        public bool Headless;

        public enum NonOriginalController : int {
            Disabled = 0,
            DefaultCalibration = 1,
            ControllerCalibration = 2,
        }

        public MainForm() {
            xG = new List<int>(); yG = new List<int>(); zG = new List<int>();
            xA = new List<int>(); yA = new List<int>(); zA = new List<int>();
            caliData = new List<KeyValuePair<string, float[]>> {
                new KeyValuePair<string, float[]>("0", new float[6] {0,0,0,-710,0,0})
            };

            InitializeComponent();

            if (!allowCalibration)
                AutoCalibrate.Hide();

            con = new List<Button> { con1, con2 };
            loc = new List<Button> { loc1, loc2 };
        }

        private void BuildSettingsRows() {
            int availableWidth = groupBox1.ClientSize.Width - 8;
            if (availableWidth > 0) settingsTable.Width = availableWidth;
            int availableHeight = groupBox1.ClientSize.Height - 20;
            if (availableHeight > 0) settingsTable.Height = availableHeight;

            string[] myConfigs = ConfigurationManager.AppSettings.AllKeys;
            int width = settingsTable.ClientSize.Width;
            if (width <= 0) width = settingsTable.Width;
            if (width <= 0) width = 300;

            int col0 = (int)(width * 0.5890411);
            int col1 = width - col0;
            int rowHeight = Math.Max(20, Font.Height + 8);
            Size labelSize = new Size(Math.Max(40, col0 - 20), rowHeight);
            Size editSize = new Size(Math.Max(40, col1 - 20), rowHeight);

            for (int i = 0; i != myConfigs.Length; i++) {
                settingsTable.RowCount++;

                Label label = new Label();
                label.Text = myConfigs[i];
                label.TextAlign = ContentAlignment.BottomLeft;
                label.AutoEllipsis = true;
                label.AutoSize = false;
                label.Size = labelSize;
                label.Margin = new Padding(3, 1, 3, 1);
                settingsTable.Controls.Add(label, 0, i);

                var value = ConfigurationManager.AppSettings[myConfigs[i]];
                Control childControl;
                if (value == "true" || value == "false") {
                    childControl = new CheckBox() { Checked = Boolean.Parse(value), AutoSize = true };
                } else {
                    childControl = new TextBox() { Text = value, AutoSize = false, Size = editSize };
                }

                childControl.Margin = new Padding(3, 1, 3, 1);
                childControl.MouseClick += cbBox_Changed;
                settingsTable.Controls.Add(childControl, 1, i);
            }
        }

        private void HideToTray() {
            this.WindowState = FormWindowState.Minimized;
            notifyIcon.Visible = true;
            notifyIcon.BalloonTipText = "Double click the tray icon to maximise!";
            notifyIcon.ShowBalloonTip(0);
            this.ShowInTaskbar = false;
            this.Hide();
        }

        private void ShowFromTray() {
            this.Show();
            this.WindowState = FormWindowState.Normal;
            this.ShowInTaskbar = true;
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.Icon = Properties.Resources.betterjoyforcemu_icon;
            notifyIcon.Visible = false;
        }

        private void MainForm_Resize(object sender, EventArgs e) {
            if (this.WindowState == FormWindowState.Minimized) {
                HideToTray();
            }
        }

        private void notifyIcon_MouseDoubleClick(object sender, MouseEventArgs e) {
            ShowFromTray();
        }

        // WPF migration: keep the core alive without showing the legacy
        // WinForms shell. All UI logging/controller-slot painting is skipped.
        public void InitializeCoreForWpf() {
            Headless = true;
            IntPtr handle = this.Handle;
            if (notifyIcon != null)
                notifyIcon.Visible = false;
            Config.Init(caliData);
            Program.Start();
        }

        private void MainForm_Load(object sender, EventArgs e) {
            BuildSettingsRows();
            Config.Init(caliData);

            Program.Start();

            passiveScanBox.Checked = Config.IntValue("ProgressiveScan") == 1;
            startInTrayBox.Checked = Config.IntValue("StartInTray") == 1;

            if (Config.IntValue("StartInTray") == 1) {
                HideToTray();
            } else {
                ShowFromTray();
            }
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e) {
            try {
                if (pedometerForm != null) {
                    pedometerForm.ShutdownAndClose();
                    pedometerForm = null;
                }
                Program.Stop();
                Environment.Exit(0);
            } catch { }
        }

        private void exitToolStripMenuItem_Click(object sender, EventArgs e) { // this does not work, for some reason. Fix before release
            try {
                Program.Stop();
                Close();
                Environment.Exit(0);
            } catch { }
        }

        private void linkLabel1_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e) {
            donationLink.LinkVisited = true;
            System.Diagnostics.Process.Start("http://paypal.me/DavidKhachaturov/5");
        }

        private void passiveScanBox_CheckedChanged(object sender, EventArgs e) {
            Config.SetValue("ProgressiveScan", passiveScanBox.Checked ? "1" : "0");
            Config.Save();
        }

        public void AppendTextBox(string value) { // https://stackoverflow.com/questions/519233/writing-to-a-textbox-from-another-thread
            if (Headless) return;
            if (InvokeRequired) {
                this.Invoke(new Action<string>(AppendTextBox), new object[] { value });
                return;
            }
            console.AppendText(value);
        }

        public async void locBtnClickAsync(object sender, EventArgs e) {
            Button bb = sender as Button;
            if (bb == null || bb.Tag == null || !(bb.Tag is Button)) return;

            Button button = bb.Tag as Button;
            if (button == null || button.Tag == null || !(button.Tag is Joycon)) return;

            Joycon v = (Joycon)button.Tag;
            v.SetRumble(160.0f, 320.0f, 1.0f);
            await Task.Delay(300);
            v.SetRumble(160.0f, 320.0f, 0);
        }

        public void RefreshControllerSlots() {
            if (Headless) return;
            if (InvokeRequired) {
                try { Invoke(new Action(RefreshControllerSlots)); } catch { }
                return;
            }
            if (con == null || loc == null) return;

            List<Joycon> list = new List<Joycon>();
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
                    if (jc != null && jc.IsAttached) list.Add(jc);
                }
            }

            list.Sort(delegate(Joycon a, Joycon b) {
                int ra = DisplayRank(a);
                int rb = DisplayRank(b);
                if (ra != rb) return ra.CompareTo(rb);
                return a.PadId.CompareTo(b.PadId);
            });

            for (int i = 0; i < con.Count; i++) {
                Button button = con[i];
                Button locate = loc[i];

                if (i < list.Count) {
                    Joycon jc = list[i];
                    button.Tag = jc;
                    button.Enabled = true;
                    button.BackgroundImage = ControllerImage(jc);
                    locate.Tag = button;
                } else {
                    button.Tag = null;
                    button.Enabled = false;
                    button.BackgroundImage = Properties.Resources.cross;
                    locate.Tag = null;
                }
            }
        }

        private static int DisplayRank(Joycon jc) {
            if (jc.isPro || jc.isSnes || jc.is64) return 2;
            return jc.isLeft ? 0 : 1;
        }

        private static System.Drawing.Image ControllerImage(Joycon jc) {
            if (jc.isPro) return Properties.Resources.pro;
            if (jc.isSnes) return Properties.Resources.snes;
            if (jc.is64) return Properties.Resources.ultra;

            bool paired = jc.other != null && jc.other != jc;
            if (jc.isLeft)
                return paired ? Properties.Resources.jc_left : Properties.Resources.jc_left_s;
            return paired ? Properties.Resources.jc_right : Properties.Resources.jc_right_s;
        }

        private void btn_pedometer_Click(object sender, EventArgs e) {
            if (Program.pedometer == null) return;

            if (pedometerForm == null || pedometerForm.IsDisposed)
                pedometerForm = new PedometerForm(Program.pedometer);

            if (pedometerForm.Visible)
                pedometerForm.Activate();
            else
                pedometerForm.Show();
        }

        private void startInTrayBox_CheckedChanged(object sender, EventArgs e) {
            Config.SetValue("StartInTray", startInTrayBox.Checked ? "1" : "0");
            Config.Save();
        }

        private void btn_open3rdP_Click(object sender, EventArgs e) {
            _3rdPartyControllers partyForm = new _3rdPartyControllers();
            partyForm.ShowDialog();
        }

        private void settingsApply_Click(object sender, EventArgs e) {
            var configFile = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.None);
            var settings = configFile.AppSettings.Settings;

            for (int row = 0; row < ConfigurationManager.AppSettings.AllKeys.Length; row++) {
                var valCtl = settingsTable.GetControlFromPosition(1, row);
                var KeyCtl = settingsTable.GetControlFromPosition(0, row).Text;

                if (valCtl.GetType() == typeof(CheckBox) && settings[KeyCtl] != null) {
                    settings[KeyCtl].Value = ((CheckBox)valCtl).Checked.ToString().ToLower();
                } else if (valCtl.GetType() == typeof(TextBox) && settings[KeyCtl] != null) {
                    settings[KeyCtl].Value = ((TextBox)valCtl).Text.ToLower();
                }
            }

            try {
                configFile.Save(ConfigurationSaveMode.Modified);
            } catch (ConfigurationErrorsException) {
                AppendTextBox("Error writing app settings.\r\n");
            }

            ConfigurationManager.AppSettings["AutoPowerOff"] = "false";  // Prevent joycons poweroff when applying settings

            if (Program.pedometer != null) {
                try { Program.pedometer.Shutdown(); } catch { }
            }
            if (pedometerForm != null) {
                pedometerForm.ShutdownAndClose();
                pedometerForm = null;
            }

            Application.Restart();
            Environment.Exit(0);
        }

        private void foldLbl_Click(object sender, EventArgs e) {
            rightPanel.Visible = !rightPanel.Visible;
            foldLbl.Text = rightPanel.Visible ? "<" : ">";
        }

        private void cbBox_Changed(object sender, EventArgs e) {
            var coord = settingsTable.GetPositionFromControl(sender as Control);

            var valCtl = settingsTable.GetControlFromPosition(coord.Column, coord.Row);
            var KeyCtl = settingsTable.GetControlFromPosition(coord.Column - 1, coord.Row).Text;

            try {
                var configFile = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.None);
                var settings = configFile.AppSettings.Settings;
                if (valCtl.GetType() == typeof(CheckBox) && settings[KeyCtl] != null) {
                    settings[KeyCtl].Value = ((CheckBox)valCtl).Checked.ToString().ToLower();
                } else if (valCtl.GetType() == typeof(TextBox) && settings[KeyCtl] != null) {
                    settings[KeyCtl].Value = ((TextBox)valCtl).Text.ToLower();
                }

                if (KeyCtl == "HomeLEDOn") {
                    bool on = settings[KeyCtl].Value.ToLower() == "true";
                    foreach (Joycon j in Program.mgr.j) {
                        j.SetHomeLight(on);
                    }
                }

                configFile.Save(ConfigurationSaveMode.Modified);
                ConfigurationManager.RefreshSection(configFile.AppSettings.SectionInformation.Name);
            } catch (ConfigurationErrorsException) {
                AppendTextBox("Error writing app settings\r\n");
                Trace.WriteLine(String.Format("rw {0}, column {1}, {2}, {3}", coord.Row, coord.Column, sender.GetType(), KeyCtl));
            }
        }
        private void StartCalibrate(object sender, EventArgs e) {
            if (Program.mgr.j.Count == 0) {
                this.console.Text = "Please connect a single pro controller.";
                return;
            }
            if (Program.mgr.j.Count > 1) {
                this.console.Text = "Please calibrate one controller at a time (disconnect others).";
                return;
            }
            this.AutoCalibrate.Enabled = false;
            countDown = new Timer();
            this.count = 4;
            this.CountDown(null, null);
            countDown.Tick += new EventHandler(CountDown);
            countDown.Interval = 1000;
            countDown.Enabled = true;
        }

        private void StartGetData() {
            this.xG.Clear(); this.yG.Clear(); this.zG.Clear();
            this.xA.Clear(); this.yA.Clear(); this.zA.Clear();
            countDown = new Timer();
            this.count = 3;
            this.calibrate = true;
            countDown.Tick += new EventHandler(CalcData);
            countDown.Interval = 1000;
            countDown.Enabled = true;
        }

        private void btn_reassign_open_Click(object sender, EventArgs e) {
            Reassign mapForm = new Reassign();
            mapForm.ShowDialog();
        }

        private void CountDown(object sender, EventArgs e) {
            if (this.count == 0) {
                this.console.Text = "Calibrating...";
                countDown.Stop();
                this.StartGetData();
            } else {
                this.console.Text = "Plese keep the controller flat." + "\r\n";
                this.console.Text += "Calibration will start in " + this.count + " seconds.";
                this.count--;
            }
        }
        private void CalcData(object sender, EventArgs e) {
            if (this.count == 0) {
                countDown.Stop();
                this.calibrate = false;
                string serNum = Program.mgr.j.First().serial_number;
                int serIndex = this.findSer(serNum);
                float[] Arr = new float[6] { 0, 0, 0, 0, 0, 0 };
                if (serIndex == -1) {
                    this.caliData.Add(new KeyValuePair<string, float[]>(
                         serNum,
                         Arr
                    ));
                } else {
                    Arr = this.caliData[serIndex].Value;
                }
                Random rnd = new Random();
                Arr[0] = (float)quickselect_median(this.xG, rnd.Next);
                Arr[1] = (float)quickselect_median(this.yG, rnd.Next);
                Arr[2] = (float)quickselect_median(this.zG, rnd.Next);
                Arr[3] = (float)quickselect_median(this.xA, rnd.Next);
                Arr[4] = (float)quickselect_median(this.yA, rnd.Next);
                Arr[5] = (float)quickselect_median(this.zA, rnd.Next) - 4010; //Joycon.cs acc_sen 16384
                this.console.Text += "Calibration completed!!!" + "\r\n";
                Config.SaveCaliData(this.caliData);
                Program.mgr.j.First().getActiveData();
                this.AutoCalibrate.Enabled = true;
            } else {
                this.count--;
            }

        }
        private double quickselect_median(List<int> l, Func<int, int> pivot_fn) {
            int ll = l.Count;
            if (ll % 2 == 1) {
                return this.quickselect(l, ll / 2, pivot_fn);
            } else {
                return 0.5 * (quickselect(l, ll / 2 - 1, pivot_fn) + quickselect(l, ll / 2, pivot_fn));
            }
        }

        private int quickselect(List<int> l, int k, Func<int, int> pivot_fn) {
            if (l.Count == 1 && k == 0) {
                return l[0];
            }
            int pivot = l[pivot_fn(l.Count)];
            List<int> lows = l.Where(x => x < pivot).ToList();
            List<int> highs = l.Where(x => x > pivot).ToList();
            List<int> pivots = l.Where(x => x == pivot).ToList();
            if (k < lows.Count) {
                return quickselect(lows, k, pivot_fn);
            } else if (k < (lows.Count + pivots.Count)) {
                return pivots[0];
            } else {
                return quickselect(highs, k - lows.Count - pivots.Count, pivot_fn);
            }
        }

        public float[] activeCaliData(string serNum) {
            for (int i = 0; i < this.caliData.Count; i++) {
                if (this.caliData[i].Key == serNum) {
                    return this.caliData[i].Value;
                }
            }
            return this.caliData[0].Value;
        }

        private int findSer(string serNum) {
            for (int i = 0; i < this.caliData.Count; i++) {
                if (this.caliData[i].Key == serNum) {
                    return i;
                }
            }
            return -1;
        }
    }
}
