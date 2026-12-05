using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using BetterJoyForCemu.Controller;

namespace BetterJoyForCemu {
    internal static class PedometerTheme {
        public static readonly Color Background = Color.FromArgb(24, 26, 30);
        public static readonly Color Panel = Color.FromArgb(34, 37, 43);
        public static readonly Color PanelAlt = Color.FromArgb(43, 48, 56);
        public static readonly Color Border = Color.FromArgb(66, 72, 82);
        public static readonly Color Text = Color.FromArgb(232, 235, 240);
        public static readonly Color Muted = Color.FromArgb(158, 167, 180);
        public static readonly Color Accent = Color.FromArgb(79, 195, 247);
        public static readonly Color Enabled = Color.FromArgb(31, 122, 58);
        public static readonly Color DisabledCard = Color.FromArgb(58, 63, 70);
        public static readonly Color Danger = Color.FromArgb(226, 92, 92);
    }

    public sealed class PedometerForm : Form {
        private readonly PedometerService service;
        private readonly Timer uiTimer;
        private bool shuttingDown;
        private bool syncingControls;

        private TableLayoutPanel root;
        private Panel statusCard;
        private Label lblStatusTitle;
        private Label lblStatusValue;
        private Button btnToggle;
        private Label lblAction;
        private Label lblImu;
        private PedometerWaveform waveform;
        private PedometerSlider sliderThreshold;
        private PedometerSlider sliderHold;
        private Label lblThresholdValue;
        private Label lblHoldValue;
        private ComboBox cboButton;
        private Button btnLearn;
        private Button btnCancelLearn;
        private Label lblLearn;
        private CheckBox chkBeep;
        private Label lblHint;

        public PedometerForm(PedometerService service) {
            if (service == null) throw new ArgumentNullException("service");
            this.service = service;

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = PedometerTheme.Background;
            ForeColor = PedometerTheme.Text;
            Text = "BetterJoy Pedometer";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;

            BuildUi();
            ApplyDpiMetrics();

            uiTimer = new Timer();
            uiTimer.Interval = 33;
            uiTimer.Tick += delegate { UpdateUi(); };

            Load += delegate {
                ApplyDpiMetrics();
                UpdateUi();
            };
            Shown += delegate { uiTimer.Start(); };
            VisibleChanged += delegate {
                if (Visible) uiTimer.Start();
                else uiTimer.Stop();
            };
            DpiChanged += delegate { ApplyDpiMetrics(); };
            DpiChangedAfterParent += delegate { ApplyDpiMetrics(); };
        }

        public void ShutdownAndClose() {
            shuttingDown = true;
            try { service.SaveConfig(); } catch { }
            try { uiTimer.Stop(); } catch { }
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e) {
            if (!shuttingDown) {
                try { service.SaveConfig(); } catch { }
                e.Cancel = true;
                Hide();
                return;
            }
            uiTimer.Stop();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                if (uiTimer != null) uiTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        private int Dpi(int logical) {
            int dpi = DeviceDpi;
            if (dpi <= 0) dpi = 96;
            return (int)Math.Round(logical * dpi / 96.0);
        }

        private void ApplyDpiMetrics() {
            if (IsDisposed) return;

            SuspendLayout();
            try {
                ClientSize = new Size(Dpi(520), Dpi(640));
                MinimumSize = new Size(Dpi(460), Dpi(580));

                root.Padding = new Padding(Dpi(16), Dpi(14), Dpi(16), Dpi(12));
                if (root.RowStyles.Count >= 9) {
                    root.RowStyles[0].Height = Dpi(88);   // status card
                    root.RowStyles[1].Height = Dpi(44);   // enable button
                    root.RowStyles[3].Height = 100f;      // waveform (percent)
                    root.RowStyles[4].Height = Dpi(38);   // threshold
                    root.RowStyles[5].Height = Dpi(38);   // hold
                    root.RowStyles[6].Height = Dpi(38);   // bind
                }

                if (sliderThreshold != null) sliderThreshold.Height = Dpi(30);
                if (sliderHold != null) sliderHold.Height = Dpi(30);
                if (waveform != null) waveform.MinimumSize = new Size(0, Dpi(150));
                if (statusCard != null) statusCard.Padding = new Padding(Dpi(16), Dpi(10), Dpi(16), Dpi(10));
                if (lblStatusTitle != null) lblStatusTitle.Location = new Point(Dpi(16), Dpi(10));
                if (lblStatusValue != null) lblStatusValue.Location = new Point(Dpi(14), Dpi(28));
                if (btnToggle != null) btnToggle.Height = Dpi(34);
                if (cboButton != null) cboButton.Height = Dpi(26);
                if (btnLearn != null) btnLearn.Height = Dpi(28);
                if (btnCancelLearn != null) btnCancelLearn.Height = Dpi(28);
                if (lblHint != null) lblHint.MaximumSize = new Size(Dpi(470), 0);

                lblStatusValue.Font = new Font(Font.FontFamily, 18F, FontStyle.Bold);
                lblAction.Font = new Font(Font.FontFamily, 11F, FontStyle.Bold);
                lblHint.Font = new Font(Font.FontFamily, 8F, FontStyle.Regular);
                lblLearn.Font = new Font(Font.FontFamily, 9F, FontStyle.Italic);
            } finally {
                ResumeLayout(true);
            }
        }

        private void BuildUi() {
            root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 10;
            root.BackColor = PedometerTheme.Background;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 88F));  // card
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));  // enable
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // action + imu
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // waveform
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));  // threshold
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));  // hold
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));  // bind
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // learn prompt
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // beep
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // hint
            Controls.Add(root);

            // Status card.
            statusCard = new Panel();
            statusCard.Dock = DockStyle.Fill;
            statusCard.Margin = new Padding(0, 0, 0, Dpi(8));
            statusCard.BackColor = PedometerTheme.DisabledCard;

            lblStatusTitle = new Label();
            lblStatusTitle.Text = "PEDOMETER";
            lblStatusTitle.ForeColor = PedometerTheme.Muted;
            lblStatusTitle.Font = new Font(Font.FontFamily, 8F, FontStyle.Bold);
            lblStatusTitle.AutoSize = true;
            lblStatusTitle.Location = new Point(Dpi(16), Dpi(10));

            lblStatusValue = new Label();
            lblStatusValue.Text = "PAUSED";
            lblStatusValue.ForeColor = PedometerTheme.Muted;
            lblStatusValue.Font = new Font(Font.FontFamily, 18F, FontStyle.Bold);
            lblStatusValue.AutoSize = true;
            lblStatusValue.Location = new Point(Dpi(14), Dpi(30));

            statusCard.Controls.Add(lblStatusTitle);
            statusCard.Controls.Add(lblStatusValue);
            root.Controls.Add(statusCard, 0, 0);

            // Enable / pause.
            btnToggle = MakeButton("Enable Pedometer");
            btnToggle.Dock = DockStyle.Fill;
            btnToggle.Margin = new Padding(0, 0, 0, Dpi(6));
            btnToggle.Click += delegate {
                service.ToggleEnabled();
                UpdateUi();
            };
            root.Controls.Add(btnToggle, 0, 1);

            // Action + IMU status.
            FlowLayoutPanel statusFlow = new FlowLayoutPanel();
            statusFlow.Dock = DockStyle.Fill;
            statusFlow.FlowDirection = FlowDirection.TopDown;
            statusFlow.WrapContents = false;
            statusFlow.AutoSize = true;
            statusFlow.Margin = new Padding(0, 0, 0, Dpi(6));
            statusFlow.BackColor = PedometerTheme.Background;

            lblAction = new Label();
            lblAction.Text = "Idle";
            lblAction.AutoSize = true;
            lblAction.Font = new Font(Font.FontFamily, 11F, FontStyle.Bold);
            lblAction.Margin = new Padding(0, 0, 0, Dpi(2));

            lblImu = new Label();
            lblImu.Text = "IMU: no controller";
            lblImu.AutoSize = true;
            lblImu.ForeColor = PedometerTheme.Muted;
            lblImu.Margin = new Padding(0);

            statusFlow.Controls.Add(lblAction);
            statusFlow.Controls.Add(lblImu);
            root.Controls.Add(statusFlow, 0, 2);

            // Waveform.
            waveform = new PedometerWaveform();
            waveform.Dock = DockStyle.Fill;
            waveform.Margin = new Padding(0, 0, 0, Dpi(8));
            waveform.MinimumSize = new Size(0, 150);
            root.Controls.Add(waveform, 0, 3);

            // Threshold.
            sliderThreshold = new PedometerSlider();
            sliderThreshold.Minimum = PedometerService.MinThresholdG;
            sliderThreshold.Maximum = PedometerService.MaxThresholdG;
            sliderThreshold.Step = 0.01f;
            sliderThreshold.Value = service.ThresholdG;
            sliderThreshold.Height = 30;
            lblThresholdValue = MakeValueLabel(service.ThresholdG.ToString("0.00") + " G");
            sliderThreshold.ValueChanged += delegate {
                service.ThresholdG = sliderThreshold.Value;
                lblThresholdValue.Text = sliderThreshold.Value.ToString("0.00") + " G";
            };
            sliderThreshold.ValueCommitted += delegate { service.SaveConfig(); };
            root.Controls.Add(MakeSliderRow("Step threshold", sliderThreshold, lblThresholdValue), 0, 4);

            // Hold.
            sliderHold = new PedometerSlider();
            sliderHold.Minimum = PedometerService.MinHoldSeconds;
            sliderHold.Maximum = PedometerService.MaxHoldSeconds;
            sliderHold.Step = 0.01f;
            sliderHold.Value = service.HoldSeconds;
            sliderHold.Height = 30;
            lblHoldValue = MakeValueLabel(service.HoldSeconds.ToString("0.00") + " s");
            sliderHold.ValueChanged += delegate {
                service.HoldSeconds = sliderHold.Value;
                lblHoldValue.Text = sliderHold.Value.ToString("0.00") + " s";
            };
            sliderHold.ValueCommitted += delegate { service.SaveConfig(); };
            root.Controls.Add(MakeSliderRow("Hold time", sliderHold, lblHoldValue), 0, 5);

            // Toggle button binding.
            TableLayoutPanel bindRow = new TableLayoutPanel();
            bindRow.Dock = DockStyle.Fill;
            bindRow.ColumnCount = 4;
            bindRow.RowCount = 1;
            bindRow.Margin = new Padding(0, 0, 0, Dpi(4));
            bindRow.BackColor = PedometerTheme.Background;
            bindRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
            bindRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72F));
            bindRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bindRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            Label lblBind = MakeCaption("Toggle button");
            lblBind.Margin = new Padding(0, 0, Dpi(8), 0);
            lblBind.TextAlign = ContentAlignment.MiddleLeft;
            lblBind.Dock = DockStyle.Fill;

            cboButton = new ComboBox();
            cboButton.DropDownStyle = ComboBoxStyle.DropDownList;
            cboButton.FlatStyle = FlatStyle.Flat;
            cboButton.BackColor = PedometerTheme.PanelAlt;
            cboButton.ForeColor = PedometerTheme.Text;
            cboButton.Dock = DockStyle.Fill;
            cboButton.Margin = new Padding(0, 0, Dpi(6), 0);
            for (int i = 0; i < 20; i++) {
                cboButton.Items.Add(ButtonDisplayName((Joycon.Button)i));
            }
            cboButton.SelectedIndex = (int)service.ToggleButton;
            cboButton.SelectedIndexChanged += delegate {
                if (syncingControls) return;
                service.ToggleButton = (Joycon.Button)cboButton.SelectedIndex;
                service.SaveConfig();
            };

            btnLearn = MakeButton("Detect");
            btnLearn.AutoSize = true;
            btnLearn.Margin = new Padding(0, 0, Dpi(4), 0);
            btnLearn.Click += delegate {
                service.BeginLearn();
                UpdateUi();
            };

            btnCancelLearn = MakeButton("Cancel");
            btnCancelLearn.AutoSize = true;
            btnCancelLearn.Visible = false;
            btnCancelLearn.Margin = new Padding(0);
            btnCancelLearn.Click += delegate {
                service.CancelLearn();
                UpdateUi();
            };

            bindRow.Controls.Add(lblBind, 0, 0);
            bindRow.Controls.Add(cboButton, 1, 0);
            bindRow.Controls.Add(btnLearn, 2, 0);
            bindRow.Controls.Add(btnCancelLearn, 3, 0);
            root.Controls.Add(bindRow, 0, 6);

            // Learn prompt.
            lblLearn = new Label();
            lblLearn.Text = "Press any Joy-Con button…";
            lblLearn.AutoSize = true;
            lblLearn.Visible = false;
            lblLearn.ForeColor = PedometerTheme.Accent;
            lblLearn.Font = new Font(Font.FontFamily, 9F, FontStyle.Italic);
            lblLearn.Margin = new Padding(0, 0, 0, Dpi(2));
            root.Controls.Add(lblLearn, 0, 7);
            root.RowStyles[7].Height = 0F;

            // Beep.
            chkBeep = new CheckBox();
            chkBeep.Text = "Beep when enabled or paused";
            chkBeep.AutoSize = true;
            chkBeep.Checked = service.BeepEnabled;
            chkBeep.ForeColor = PedometerTheme.Text;
            chkBeep.Margin = new Padding(0, 0, 0, Dpi(4));
            chkBeep.CheckedChanged += delegate {
                if (syncingControls) return;
                service.BeepEnabled = chkBeep.Checked;
                service.SaveConfig();
            };
            root.Controls.Add(chkBeep, 0, 8);

            // Footer hint (spans the last row's space via a separate panel added
            // to the form, because the root is full).
            lblHint = new Label();
            lblHint.Text = "Closing this window keeps the pedometer running. Pair L+R Joy-Cons in BetterJoy for one controller. The bound button also performs its normal BetterJoy mapping.";
            lblHint.AutoSize = true;
            lblHint.MaximumSize = new Size(Dpi(470), 0);
            lblHint.ForeColor = PedometerTheme.Muted;
            lblHint.Font = new Font(Font.FontFamily, 8F, FontStyle.Regular);
            lblHint.Margin = new Padding(0, Dpi(4), 0, 0);
            root.Controls.Add(lblHint, 0, 9);
        }

        private Button MakeButton(string text) {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = PedometerTheme.Border;
            b.FlatAppearance.BorderSize = 1;
            b.BackColor = PedometerTheme.PanelAlt;
            b.ForeColor = PedometerTheme.Text;
            b.UseVisualStyleBackColor = false;
            b.Cursor = Cursors.Hand;
            return b;
        }

        private Label MakeCaption(string text) {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = PedometerTheme.Muted;
            return l;
        }

        private Label MakeValueLabel(string text) {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Right;
            l.TextAlign = ContentAlignment.MiddleRight;
            l.ForeColor = PedometerTheme.Text;
            l.Margin = new Padding(Dpi(8), 0, 0, 0);
            return l;
        }

        private TableLayoutPanel MakeSliderRow(string caption, PedometerSlider slider, Label valueLabel) {
            TableLayoutPanel row = new TableLayoutPanel();
            row.Dock = DockStyle.Fill;
            row.ColumnCount = 3;
            row.RowCount = 1;
            row.Margin = new Padding(0, 0, 0, Dpi(4));
            row.BackColor = PedometerTheme.Background;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 76F));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            Label captionLabel = MakeCaption(caption);
            captionLabel.Dock = DockStyle.Fill;
            captionLabel.TextAlign = ContentAlignment.MiddleLeft;
            captionLabel.Margin = new Padding(0, 0, Dpi(8), 0);

            slider.Dock = DockStyle.Fill;
            slider.Margin = new Padding(0);
            valueLabel.Dock = DockStyle.Fill;

            row.Controls.Add(captionLabel, 0, 0);
            row.Controls.Add(slider, 1, 0);
            row.Controls.Add(valueLabel, 2, 0);
            return row;
        }

        private void UpdateUi() {
            PedometerSnapshot snap = service.GetSnapshot();

            statusCard.BackColor = snap.Enabled ? PedometerTheme.Enabled : PedometerTheme.DisabledCard;
            lblStatusValue.Text = snap.Enabled ? "ENABLED" : "PAUSED";
            lblStatusValue.ForeColor = snap.Enabled ? Color.White : PedometerTheme.Muted;
            btnToggle.Text = snap.Enabled ? "Pause Pedometer" : "Enable Pedometer";

            lblAction.Text = snap.Moving ? "Running  (Left Stick Y = 1.0)" : "Idle";
            lblAction.ForeColor = snap.Moving ? PedometerTheme.Accent : PedometerTheme.Text;

            lblImu.Text = BuildImuText(snap);
            if (snap.ImuStatus == PedometerImuStatus.Stale) lblImu.ForeColor = PedometerTheme.Danger;
            else if (snap.ImuStatus == PedometerImuStatus.Ok) lblImu.ForeColor = PedometerTheme.Muted;
            else lblImu.ForeColor = PedometerTheme.Muted;

            bool learning = snap.Learning;
            lblLearn.Visible = learning;
            btnCancelLearn.Visible = learning;
            btnLearn.Enabled = !learning;
            cboButton.Enabled = !learning;

            if (!learning) {
                syncingControls = true;
                int idx = (int)service.ToggleButton;
                if (idx >= 0 && idx < cboButton.Items.Count && cboButton.SelectedIndex != idx) {
                    cboButton.SelectedIndex = idx;
                }
                syncingControls = false;
            }

            waveform.Snapshot = snap;
            waveform.ThresholdG = snap.ThresholdG;
        }

        private static string BuildImuText(PedometerSnapshot snap) {
            string owner = String.IsNullOrEmpty(snap.OwnerName) ? "no controller" : snap.OwnerName;
            switch (snap.ImuStatus) {
                case PedometerImuStatus.NoController:
                    return "IMU: no controller connected";
                case PedometerImuStatus.Unsupported:
                    return "IMU: unsupported controller (SNES/N64)";
                case PedometerImuStatus.Disabled:
                    return "IMU: disabled (set EnableIMU=true in Config)";
                case PedometerImuStatus.XInputDisabled:
                    return "IMU: ready, but XInput output is disabled (ShowAsXInput=false)";
                case PedometerImuStatus.Waiting:
                    return "IMU: waiting for data — " + owner;
                case PedometerImuStatus.Stale:
                    return String.Format("IMU: stale ({0:0} ms) — {1}", snap.LastSampleAgeMs, owner);
                default:
                    return String.Format("IMU: live — {0}  ({1:0.00} G)", owner, snap.DynamicG);
            }
        }

        internal static string ButtonDisplayName(Joycon.Button b) {
            switch (b) {
                case Joycon.Button.DPAD_UP: return "D-Pad Up (L)";
                case Joycon.Button.DPAD_DOWN: return "D-Pad Down (L)";
                case Joycon.Button.DPAD_LEFT: return "D-Pad Left (L)";
                case Joycon.Button.DPAD_RIGHT: return "D-Pad Right (L)";
                case Joycon.Button.SL: return "SL (L)";
                case Joycon.Button.SR: return "SR (L)";
                case Joycon.Button.MINUS: return "Minus (L)";
                case Joycon.Button.HOME: return "Home (R)";
                case Joycon.Button.PLUS: return "Plus (R)";
                case Joycon.Button.CAPTURE: return "Capture (L)";
                case Joycon.Button.STICK: return "L3 (Left Stick)";
                case Joycon.Button.SHOULDER_1: return "L";
                case Joycon.Button.SHOULDER_2: return "ZL";
                case Joycon.Button.B: return "B (R)";
                case Joycon.Button.A: return "A (R)";
                case Joycon.Button.Y: return "Y (R)";
                case Joycon.Button.X: return "X (R)";
                case Joycon.Button.STICK2: return "R3 (Right Stick)";
                case Joycon.Button.SHOULDER2_1: return "R";
                case Joycon.Button.SHOULDER2_2: return "ZR";
                default: return b.ToString();
            }
        }
    }

    internal sealed class PedometerSlider : Control {
        private float minimum;
        private float maximum = 1f;
        private float step = 0.01f;
        private float value;
        private bool dragging;

        public event EventHandler ValueChanged;
        public event EventHandler ValueCommitted;

        public PedometerSlider() {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.Slider;
            BackColor = PedometerTheme.Background;
            Height = 30;
        }

        public float Minimum {
            get { return minimum; }
            set { minimum = value; AlignValue(); }
        }

        public float Maximum {
            get { return maximum; }
            set { maximum = value; AlignValue(); }
        }

        public float Step {
            get { return step; }
            set { step = Math.Max(0.0001f, value); }
        }

        public float Value {
            get { return value; }
            set {
                float v = Clamp(value);
                if (Math.Abs(v - this.value) < 0.00001f) return;
                this.value = v;
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                Invalidate();
            }
        }

        public bool IsDragging {
            get { return dragging; }
        }

        private int Scale(int logical) {
            int dpi = DeviceDpi;
            if (dpi <= 0) dpi = 96;
            return (int)Math.Round(logical * dpi / 96.0);
        }

        private float Clamp(float v) {
            if (Single.IsNaN(v) || Single.IsInfinity(v)) return minimum;
            if (v < minimum) v = minimum;
            if (v > maximum) v = maximum;
            if (step > 0f) v = (float)(Math.Round((v - minimum) / step) * step + minimum);
            if (v < minimum) v = minimum;
            if (v > maximum) v = maximum;
            return v;
        }

        private void AlignValue() {
            if (maximum <= minimum) return;
            float v = Clamp(value);
            if (Math.Abs(v - value) > 0.00001f) {
                value = v;
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
            Invalidate();
        }

        private float ValueFromX(int x) {
            int thumb = Scale(8);
            int left = thumb + Scale(2);
            int right = Width - thumb - Scale(2);
            if (right <= left) return minimum;
            float t = (float)(x - left) / (right - left);
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return minimum + t * (maximum - minimum);
        }

        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            dragging = true;
            Capture = true;
            Value = ValueFromX(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if (dragging) Value = ValueFromX(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            dragging = false;
            Capture = false;
            if (ValueCommitted != null) ValueCommitted(this, EventArgs.Empty);
        }

        protected override void OnMouseWheel(MouseEventArgs e) {
            base.OnMouseWheel(e);
            Value = Clamp(value + (e.Delta > 0 ? step : -step));
            if (ValueCommitted != null) ValueCommitted(this, EventArgs.Empty);
        }

        protected override bool IsInputKey(Keys keyData) {
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down ||
                key == Keys.Home || key == Keys.End || key == Keys.PageUp || key == Keys.PageDown) {
                return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e) {
            base.OnKeyDown(e);
            float delta = step;
            if ((e.Modifiers & Keys.Shift) != 0) delta *= 10f;
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) Value = Clamp(value - delta);
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) Value = Clamp(value + delta);
            else if (e.KeyCode == Keys.Home) Value = Clamp(minimum);
            else if (e.KeyCode == Keys.End) Value = Clamp(maximum);
            else if (e.KeyCode == Keys.PageDown) Value = Clamp(value - delta * 10f);
            else if (e.KeyCode == Keys.PageUp) Value = Clamp(value + delta * 10f);
            else return;

            e.Handled = true;
            if (ValueCommitted != null) ValueCommitted(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int thumb = Scale(8);
            int left = thumb + Scale(2);
            int right = Width - thumb - Scale(2);
            int cy = Height / 2;
            int trackH = Math.Max(2, Scale(4));

            if (right <= left + 1) return;

            Rectangle track = new Rectangle(left, cy - trackH / 2, right - left, trackH);
            using (SolidBrush bg = new SolidBrush(PedometerTheme.PanelAlt)) {
                g.FillRectangle(bg, track);
            }

            float t = maximum > minimum ? (value - minimum) / (maximum - minimum) : 0f;
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            int filled = (int)Math.Round(t * track.Width);
            if (filled > 0) {
                using (SolidBrush accent = new SolidBrush(PedometerTheme.Accent)) {
                    g.FillRectangle(accent, new Rectangle(track.X, track.Y, filled, track.Height));
                }
            }

            int cx = left + filled;
            Rectangle thumbRect = new Rectangle(cx - thumb, cy - thumb, thumb * 2, thumb * 2);
            using (SolidBrush thumbBrush = new SolidBrush(Focused ? Color.White : PedometerTheme.Text)) {
                g.FillEllipse(thumbBrush, thumbRect);
            }
            using (Pen outline = new Pen(PedometerTheme.Accent, Math.Max(1f, Scale(1)))) {
                g.DrawEllipse(outline, thumbRect);
            }

            if (Focused) {
                ControlPaint.DrawFocusRectangle(g, new Rectangle(0, 0, Width - 1, Height - 1));
            }
        }
    }

    internal sealed class PedometerWaveform : Control {
        private PedometerSnapshot snapshot;
        private float thresholdG = PedometerService.DefaultThresholdG;

        public PedometerWaveform() {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw, true);
            BackColor = PedometerTheme.Background;
            MinimumSize = new Size(0, 150);
        }

        public PedometerSnapshot Snapshot {
            get { return snapshot; }
            set {
                snapshot = value;
                if (value != null) thresholdG = value.ThresholdG;
                Invalidate();
            }
        }

        public float ThresholdG {
            get { return thresholdG; }
            set {
                if (Math.Abs(thresholdG - value) < 0.00001f) return;
                thresholdG = value;
                Invalidate();
            }
        }

        private int Scale(int logical) {
            int dpi = DeviceDpi;
            if (dpi <= 0) dpi = 96;
            return (int)Math.Round(logical * dpi / 96.0);
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Rectangle plot = new Rectangle(Scale(8), Scale(24), Width - Scale(16), Height - Scale(40));
            if (plot.Width <= 4 || plot.Height <= 4) return;

            using (SolidBrush bg = new SolidBrush(Color.FromArgb(20, 22, 26))) {
                g.FillRectangle(bg, plot);
            }

            float maxG = snapshot != null && snapshot.WaveformMaxG > 0f ? snapshot.WaveformMaxG : 1.6f;
            using (Pen grid = new Pen(Color.FromArgb(38, 42, 49), Math.Max(1f, Scale(1)))) {
                for (int i = 1; i < 10; i++) {
                    int x = plot.Left + plot.Width * i / 10;
                    g.DrawLine(grid, x, plot.Top, x, plot.Bottom);
                }
                for (int i = 1; i < 4; i++) {
                    int y = plot.Bottom - plot.Height * i / 4;
                    g.DrawLine(grid, plot.Left, y, plot.Right, y);
                }
            }

            // Threshold line.
            float ty = plot.Bottom - (thresholdG / maxG) * plot.Height;
            if (ty < plot.Top) ty = plot.Top;
            if (ty > plot.Bottom) ty = plot.Bottom;
            using (Pen thresholdPen = new Pen(PedometerTheme.Danger, Math.Max(1f, Scale(1)))) {
                thresholdPen.DashStyle = DashStyle.Dash;
                g.DrawLine(thresholdPen, plot.Left, ty, plot.Right, ty);
            }
            using (SolidBrush thresholdText = new SolidBrush(PedometerTheme.Danger)) {
                string label = thresholdG.ToString("0.00") + " G";
                SizeF size = g.MeasureString(label, Font);
                float lx = plot.Right - size.Width - Scale(4);
                float ly = ty - size.Height - Scale(1);
                if (ly < plot.Top) ly = plot.Top;
                g.DrawString(label, Font, thresholdText, lx, ly);
            }

            float[] values = snapshot != null ? snapshot.Waveform : null;
            if (values != null && values.Length > 1) {
                PointF[] points = new PointF[values.Length];
                for (int i = 0; i < values.Length; i++) {
                    float x = plot.Left + (float)i / (values.Length - 1) * plot.Width;
                    float v = values[i];
                    if (v < 0f) v = 0f;
                    if (v > maxG) v = maxG;
                    float y = plot.Bottom - (v / maxG) * plot.Height;
                    points[i] = new PointF(x, y);
                }

                PointF[] area = new PointF[points.Length + 2];
                Array.Copy(points, area, points.Length);
                area[points.Length] = new PointF(plot.Right, plot.Bottom);
                area[points.Length + 1] = new PointF(plot.Left, plot.Bottom);

                using (SolidBrush fill = new SolidBrush(Color.FromArgb(40, PedometerTheme.Accent))) {
                    g.FillPolygon(fill, area);
                }
                using (Pen trace = new Pen(PedometerTheme.Accent, Math.Max(1.5f, Scale(2)))) {
                    g.DrawLines(trace, points);
                }
            } else {
                using (SolidBrush empty = new SolidBrush(PedometerTheme.Muted)) {
                    string message = "Waiting for IMU data…";
                    SizeF size = g.MeasureString(message, Font);
                    g.DrawString(message, Font, empty,
                        plot.Left + (plot.Width - size.Width) / 2f,
                        plot.Top + (plot.Height - size.Height) / 2f);
                }
            }

            using (SolidBrush axis = new SolidBrush(PedometerTheme.Muted)) {
                g.DrawString("5 s", Font, axis, plot.Right - g.MeasureString("5 s", Font).Width, plot.Bottom + Scale(3));
                g.DrawString(maxG.ToString("0.0") + " G", Font, axis, plot.Left, plot.Top - g.MeasureString("G", Font).Height);
            }

            using (Pen border = new Pen(PedometerTheme.Border, Math.Max(1f, Scale(1)))) {
                g.DrawRectangle(border, plot);
            }
        }
    }
}
