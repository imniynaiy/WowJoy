using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace BetterJoyForCemu.Controller {
    public enum PedometerImuStatus {
        NoController,
        Unsupported,
        Disabled,
        XInputDisabled,
        Waiting,
        Stale,
        Ok
    }

    public sealed class PedometerSnapshot {
        public bool Enabled;
        public bool Moving;
        public bool Learning;
        public bool OverrideOutstanding;
        public float DynamicG;
        public float ThresholdG;
        public float HoldSeconds;
        public double LastSampleAgeMs;
        public PedometerImuStatus ImuStatus;
        public int OwnerPadId = -1;
        public string OwnerName = String.Empty;
        public float[] Waveform = new float[0];
        public float WaveformMaxG = 1.6f;
        public float WaveformWindowSeconds = 5f;
    }

    public sealed class PedometerConfigDto {
        public float ThresholdG { get; set; }
        public float HoldSeconds { get; set; }
        public bool BeepEnabled { get; set; }
        public int ToggleButton { get; set; }
    }

    /// <summary>
    /// UI-agnostic pedometer engine. Feed it accelerometer samples and button
    /// edges from the poll thread, and it tells the Joycon when to force the
    /// virtual left stick to full up. It also provides a thread-safe snapshot
    /// for a UI timer and an independent watchdog that releases the stick even
    /// if the poll thread stalls or dies.
    /// </summary>
    public sealed class PedometerService : IDisposable {
        public const float MinThresholdG = 0.10f;
        public const float MaxThresholdG = 1.50f;
        public const float MinHoldSeconds = 0.20f;
        public const float MaxHoldSeconds = 1.50f;
        public const float DefaultThresholdG = 0.35f;
        public const float DefaultHoldSeconds = 0.65f;

        private const int WaveCapacity = 1200;              // ~6 s at 200 Hz
        private const float WaveWindowSeconds = 5f;
        private const double SampleStaleMs = 300.0;
        private const double LearnTimeoutMs = 10000.0;
        private const double ToggleDebounceMs = 200.0;
        private const int WatchdogIntervalMs = 100;
        private const float EmaAlpha = 5f / 35f;            // 5 ms sample, 30 ms time constant

        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        private readonly object _sync = new object();
        private readonly float[] _waveValues = new float[WaveCapacity];
        private readonly long[] _waveTicks = new long[WaveCapacity];
        private readonly string _settingsPath;
        private readonly string _fallbackSettingsPath;
        private Timer _watchdogTimer;
        private int _beepBusy;

        private float _thresholdG = DefaultThresholdG;
        private float _holdSeconds = DefaultHoldSeconds;
        private bool _beepEnabled = true;
        private Joycon.Button _toggleButton = Joycon.Button.CAPTURE;

        private bool _enabled;
        private bool _learning;
        private bool _shutdown;
        private bool _disposed;
        private Joycon _owner;
        private PedometerImuStatus _statusWithoutOwner = PedometerImuStatus.NoController;

        private double _lastStepMs;
        private double _lastSampleMs;
        private DateTime _lastSampleUtc = DateTime.MinValue;
        private float _smoothedG;
        private bool _hasSample;
        private bool _overrideOutstanding;

        private double _learnStartedMs;
        private long _armedAfterTs;
        private long _lastAcceptedEdgeTs;
        private double _lastToggleMs = -10000.0;
        private int _waveHead;
        private int _waveCount;

        public PedometerService() {
            _settingsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "pedometer.json");
            _fallbackSettingsPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BetterJoy", "pedometer.json");
            LoadConfig();
            _watchdogTimer = new Timer(WatchdogTimerTick, null, WatchdogIntervalMs, WatchdogIntervalMs);
        }

        public bool Enabled {
            get { lock (_sync) { return _enabled; } }
        }

        public bool Learning {
            get { lock (_sync) { return _learning; } }
        }

        public bool IsShuttingDown {
            get { lock (_sync) { return _shutdown; } }
        }

        public float ThresholdG {
            get { lock (_sync) { return _thresholdG; } }
            set {
                float clamped = Clamp(value, MinThresholdG, MaxThresholdG);
                lock (_sync) { _thresholdG = clamped; }
            }
        }

        public float HoldSeconds {
            get { lock (_sync) { return _holdSeconds; } }
            set {
                float clamped = Clamp(value, MinHoldSeconds, MaxHoldSeconds);
                lock (_sync) { _holdSeconds = clamped; }
            }
        }

        public bool BeepEnabled {
            get { lock (_sync) { return _beepEnabled; } }
            set { lock (_sync) { _beepEnabled = value; } }
        }

        public Joycon.Button ToggleButton {
            get { lock (_sync) { return _toggleButton; } }
            set {
                int v = (int)value;
                if (v < 0 || v > 19) return;
                lock (_sync) { _toggleButton = value; }
            }
        }

        private static double NowMs() {
            return Clock.Elapsed.TotalMilliseconds;
        }

        private static float Clamp(float value, float min, float max) {
            if (Single.IsNaN(value) || Single.IsInfinity(value)) return min;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static List<Joycon> SnapshotControllers(IList<Joycon> controllers) {
            List<Joycon> result = new List<Joycon>();
            if (controllers == null) return result;

            try {
                Joycon[] arr = new Joycon[controllers.Count];
                controllers.CopyTo(arr, 0);
                for (int i = 0; i < arr.Length; i++) {
                    if (arr[i] != null) result.Add(arr[i]);
                }
                return result;
            } catch {
                result.Clear();
                for (int i = 0; i < controllers.Count; i++) {
                    try {
                        Joycon j = controllers[i];
                        if (j != null) result.Add(j);
                    } catch { }
                }
                return result;
            }
        }

        public void RefreshOwner(IList<Joycon> controllers) {
            List<Joycon> snapshot = SnapshotControllers(controllers);

            Joycon next = null;
            bool any = false;
            bool anyImu = false;
            bool anyImuEnabled = false;
            bool anyXInput = false;

            for (int i = 0; i < snapshot.Count; i++) {
                Joycon j = snapshot[i];
                if (!j.IsAttached) continue;
                any = true;
                if (!j.HasImuHardware) continue;
                anyImu = true;
                if (!j.ImuEnabled) continue;
                anyImuEnabled = true;
                if (j.out_xbox == null) continue;
                anyXInput = true;
                if (next == null || j.PadId < next.PadId) next = j;
            }

            PedometerImuStatus status;
            if (!any) status = PedometerImuStatus.NoController;
            else if (!anyImu) status = PedometerImuStatus.Unsupported;
            else if (!anyImuEnabled) status = PedometerImuStatus.Disabled;
            else if (!anyXInput) status = PedometerImuStatus.XInputDisabled;
            else status = PedometerImuStatus.Waiting;

            Joycon oldOwner;
            lock (_sync) {
                _statusWithoutOwner = status;
                oldOwner = _owner;
                if (ReferenceEquals(oldOwner, next)) return;
                _owner = next;
                ResetMotionLocked();
                _armedAfterTs = Stopwatch.GetTimestamp();
                _lastAcceptedEdgeTs = 0;
                _overrideOutstanding = false;
            }

            if (oldOwner != null) {
                try { oldOwner.SubmitNeutralXbox(); } catch { }
            }
        }

        public void FeedAccel(Joycon controller, float x, float y, float z) {
            if (controller == null) return;

            lock (_sync) {
                if (_shutdown || !ReferenceEquals(controller, _owner)) return;
                if (!controller.IsAttached || !controller.HasImuHardware || !controller.ImuEnabled) return;

                double mag = Math.Sqrt((double)x * x + (double)y * y + (double)z * z);
                if (Double.IsNaN(mag) || Double.IsInfinity(mag)) return;

                float raw = (float)Math.Abs(mag - 1.0);
                if (Single.IsNaN(raw) || Single.IsInfinity(raw)) return;
                if (raw > 8f) raw = 8f;

                if (!_hasSample) {
                    _smoothedG = raw;
                    _hasSample = true;
                } else {
                    _smoothedG += (raw - _smoothedG) * EmaAlpha;
                }

                _lastSampleMs = NowMs();
                _lastSampleUtc = DateTime.UtcNow;
                PushWaveLocked(_lastSampleMs, _smoothedG);

                if (_enabled && _smoothedG > _thresholdG) {
                    _lastStepMs = _lastSampleMs;
                }
            }
        }

        public bool ShouldOverrideLeftStick(Joycon controller) {
            lock (_sync) {
                if (_shutdown || !_enabled || !ReferenceEquals(controller, _owner)) return false;
                return ComputeMovingLocked(NowMs());
            }
        }

        public void NoteXboxEmission(bool overridden, bool submitted) {
            lock (_sync) {
                if (_shutdown) return;
                if (overridden) _overrideOutstanding = true;
                else if (submitted) _overrideOutstanding = false;
            }
        }

        /// <summary>
        /// Called by the owner's poll thread after every ReceiveRaw, including
        /// timeouts. Pushes a mapped release when the hold has expired.
        /// </summary>
        public void PollWatchdog(Joycon controller) {
            Joycon owner;
            bool release = false;

            lock (_sync) {
                if (_shutdown) return;
                owner = _owner;
                if (owner == null || !ReferenceEquals(controller, owner)) {
                    return;
                }
                if (!_overrideOutstanding) return;
                release = !ComputeMovingLocked(NowMs());
            }

            if (release) {
                try { owner.ReleaseLeftStickXbox(); } catch { }
                lock (_sync) { _overrideOutstanding = false; }
            }
        }

        public void ProcessButtons(Joycon controller) {
            if (controller == null) return;

            Joycon owner;
            bool learning;
            double now;

            lock (_sync) {
                if (_shutdown) return;
                owner = _owner;
                if (!ReferenceEquals(controller, owner) || !controller.IsAttached) return;

                now = NowMs();
                learning = _learning;
                if (learning && (now - _learnStartedMs) > LearnTimeoutMs) {
                    _learning = false;
                    learning = false;
                }
            }

            if (learning) {
                Joycon.Button captured;
                if (TryCaptureButton(owner, out captured)) {
                    lock (_sync) {
                        _toggleButton = captured;
                        _learning = false;
                        _lastAcceptedEdgeTs = Stopwatch.GetTimestamp();
                    }
                    SaveConfig();
                }
                return;
            }

            Joycon.Button bound;
            lock (_sync) { bound = _toggleButton; }

            long edgeTs;
            bool hasEdge = TryButtonPress(owner, bound, out edgeTs);
            Joycon partner = owner.other;
            if (partner != null && !ReferenceEquals(partner, owner)) {
                long partnerTs;
                if (TryButtonPress(partner, bound, out partnerTs) && (!hasEdge || partnerTs > edgeTs)) {
                    hasEdge = true;
                    edgeTs = partnerTs;
                }
            }
            if (!hasEdge) return;

            bool accept;
            lock (_sync) {
                now = NowMs();
                accept = edgeTs > _armedAfterTs && edgeTs > _lastAcceptedEdgeTs &&
                         (now - _lastToggleMs) > ToggleDebounceMs;
                if (accept) {
                    _lastAcceptedEdgeTs = edgeTs;
                    _lastToggleMs = now;
                }
            }
            if (accept) ToggleEnabled();
        }

        private static bool TryButtonPress(Joycon jc, Joycon.Button button, out long timestamp) {
            timestamp = 0;
            if (jc == null || !jc.GetButton(button)) return false;

            // The timestamp stays at the press time while the button is held,
            // so this works across threads even after the one-report edge pulse.
            timestamp = jc.GetButtonDownTimestamp(button);
            return timestamp > 0;
        }

        private bool TryCaptureButton(Joycon owner, out Joycon.Button captured) {
            long armed;
            lock (_sync) { armed = _armedAfterTs; }

            captured = Joycon.Button.CAPTURE;
            bool found = false;
            long best = Int64.MaxValue;
            int bestIndex = Int32.MaxValue;

            // Owner's merged view. BetterJoy may report a partner DPAD as ABXY
            // when paired; that is documented and the dropdown remains reliable.
            for (int i = 0; i < 20; i++) {
                Joycon.Button b = (Joycon.Button)i;
                if (!owner.GetButton(b)) continue;
                long ts = owner.GetButtonDownTimestamp(b);
                if (ts <= armed) continue;
                if (!found || ts < best || (ts == best && i < bestIndex)) {
                    found = true;
                    best = ts;
                    bestIndex = i;
                    captured = b;
                }
            }

            // The left Joy-Con's Capture/SL/SR are not mirrored into the right
            // half's merged view. Scan the partner for those specific buttons.
            Joycon partner = owner.other;
            if (partner != null && !ReferenceEquals(partner, owner)) {
                Joycon.Button[] extra = new Joycon.Button[] {
                    Joycon.Button.CAPTURE, Joycon.Button.SL, Joycon.Button.SR
                };
                for (int i = 0; i < extra.Length; i++) {
                    Joycon.Button b = extra[i];
                    if (!partner.GetButton(b)) continue;
                    long ts = partner.GetButtonDownTimestamp(b);
                    if (ts <= armed) continue;
                    if (!found || ts < best) {
                        found = true;
                        best = ts;
                        bestIndex = (int)b;
                        captured = b;
                    }
                }
            }

            return found;
        }

        public void SetEnabled(bool enabled) {
            Joycon owner;
            bool beep;

            lock (_sync) {
                if (_shutdown || _enabled == enabled) return;
                _enabled = enabled;
                _learning = false;
                _lastStepMs = 0;
                _armedAfterTs = Stopwatch.GetTimestamp();
                _lastAcceptedEdgeTs = 0;
                _lastToggleMs = NowMs();
                owner = _owner;
                beep = _beepEnabled;
            }

            if (!enabled && owner != null) {
                // Release immediately from the output's cached state, which
                // keeps the player's other inputs intact.
                try { owner.ReleaseLeftStickXbox(); } catch { }
            }

            if (beep) PlayBeep(enabled);
        }

        public void ToggleEnabled() {
            bool enabled;
            lock (_sync) {
                if (_shutdown) return;
                enabled = _enabled;
            }
            SetEnabled(!enabled);
        }

        public void BeginLearn() {
            lock (_sync) {
                if (_shutdown) return;
                _learning = true;
                _learnStartedMs = NowMs();
                _armedAfterTs = Stopwatch.GetTimestamp();
                _lastAcceptedEdgeTs = 0;
            }
        }

        public void CancelLearn() {
            lock (_sync) { _learning = false; }
        }

        public void BeforeOutputDisconnect(Joycon controller) {
            if (controller == null) return;

            lock (_sync) {
                if (!ReferenceEquals(controller, _owner)) return;
                _owner = null;
                _overrideOutstanding = false;
                ResetMotionLocked();
                _armedAfterTs = Stopwatch.GetTimestamp();
            }

            try { controller.SubmitNeutralXbox(); } catch { }
        }

        public void OnPollStopped(Joycon controller) {
            if (controller == null) return;

            lock (_sync) {
                if (!ReferenceEquals(controller, _owner)) return;
                _owner = null;
                _overrideOutstanding = false;
                ResetMotionLocked();
            }

            try { controller.SubmitNeutralXbox(); } catch { }
        }

        public PedometerSnapshot GetSnapshot() {
            PedometerSnapshot snap = new PedometerSnapshot();

            lock (_sync) {
                double now = NowMs();
                Joycon owner = _owner;

                snap.Enabled = _enabled;
                snap.Moving = ComputeMovingLocked(now);
                snap.Learning = _learning;
                snap.OverrideOutstanding = _overrideOutstanding;
                snap.DynamicG = _smoothedG;
                snap.ThresholdG = _thresholdG;
                snap.HoldSeconds = _holdSeconds;
                snap.LastSampleAgeMs = _lastSampleMs > 0 ? now - _lastSampleMs : 9999.0;
                snap.WaveformMaxG = 1.6f;
                snap.WaveformWindowSeconds = WaveWindowSeconds;

                if (owner == null) {
                    snap.ImuStatus = _statusWithoutOwner;
                    snap.OwnerPadId = -1;
                    snap.OwnerName = String.Empty;
                } else {
                    snap.OwnerPadId = owner.PadId;
                    snap.OwnerName = DescribeController(owner);
                    if (_lastSampleMs <= 0) snap.ImuStatus = PedometerImuStatus.Waiting;
                    else if (snap.LastSampleAgeMs > SampleStaleMs || WallClockStaleLocked()) snap.ImuStatus = PedometerImuStatus.Stale;
                    else snap.ImuStatus = PedometerImuStatus.Ok;
                }

                snap.Waveform = CopyWaveformLocked();
            }

            return snap;
        }

        private bool ComputeMovingLocked(double nowMs) {
            if (!_enabled || _owner == null) return false;
            if (_lastSampleMs <= 0 || _lastStepMs <= 0) return false;
            if (nowMs - _lastSampleMs > SampleStaleMs) return false;
            if (WallClockStaleLocked()) return false;
            return (nowMs - _lastStepMs) <= (double)_holdSeconds * 1000.0;
        }

        private bool WallClockStaleLocked() {
            if (_lastSampleUtc == DateTime.MinValue) return true;
            return (DateTime.UtcNow - _lastSampleUtc).TotalMilliseconds > 1000.0;
        }

        private void PushWaveLocked(double nowMs, float value) {
            _waveValues[_waveHead] = value;
            _waveTicks[_waveHead] = Stopwatch.GetTimestamp();
            _waveHead = (_waveHead + 1) % WaveCapacity;
            if (_waveCount < WaveCapacity) _waveCount++;
        }

        private float[] CopyWaveformLocked() {
            if (_waveCount <= 0) return new float[0];

            long nowTicks = Stopwatch.GetTimestamp();
            long windowTicks = (long)((double)WaveWindowSeconds * Stopwatch.Frequency);
            int start = (_waveHead - _waveCount + WaveCapacity) % WaveCapacity;

            float[] values = new float[_waveCount];
            int count = 0;
            for (int i = 0; i < _waveCount; i++) {
                int idx = (start + i) % WaveCapacity;
                if (nowTicks - _waveTicks[idx] <= windowTicks) {
                    values[count++] = _waveValues[idx];
                }
            }

            if (count != values.Length) Array.Resize(ref values, count);
            return values;
        }

        private void ResetMotionLocked() {
            _lastStepMs = 0;
            _lastSampleMs = 0;
            _lastSampleUtc = DateTime.MinValue;
            _smoothedG = 0;
            _hasSample = false;
            _waveHead = 0;
            _waveCount = 0;
        }

        private static string DescribeController(Joycon j) {
            string kind;
            if (j.isPro) kind = "Pro Controller";
            else if (j.isSnes) kind = "SNES Controller";
            else if (j.is64) kind = "N64 Controller";
            else kind = j.isLeft ? "Joy-Con (L)" : "Joy-Con (R)";
            return kind + " #" + j.PadId;
        }

        private void PlayBeep(bool enabled) {
            if (Interlocked.CompareExchange(ref _beepBusy, 1, 0) != 0) return;
            int frequency = enabled ? 1200 : 600;
            Task.Run(() => {
                try { Console.Beep(frequency, 80); } catch { }
                finally { Interlocked.Exchange(ref _beepBusy, 0); }
            });
        }

        private void WatchdogTimerTick(object state) {
            try {
                Joycon owner;
                bool outstanding;
                bool moving;
                double ageMs;

                lock (_sync) {
                    if (_shutdown || _disposed) return;
                    owner = _owner;
                    outstanding = _overrideOutstanding;
                    if (!outstanding) return;
                    double now = NowMs();
                    ageMs = _lastSampleMs > 0 ? now - _lastSampleMs : Double.MaxValue;
                    moving = ComputeMovingLocked(now);
                }

                if (owner == null) {
                    lock (_sync) { _overrideOutstanding = false; }
                    return;
                }

                if (ageMs > SampleStaleMs) {
                    // The poll thread is not producing fresh data; zero the pad.
                    try { owner.SubmitNeutralXbox(); } catch { }
                    lock (_sync) { _overrideOutstanding = false; }
                } else if (!moving) {
                    // Data is fresh but the hold expired; release the stick
                    // while keeping the player's other mapped inputs.
                    try { owner.ReleaseLeftStickXbox(); } catch { }
                    lock (_sync) { _overrideOutstanding = false; }
                }
            } catch {
                // Never let the watchdog take down the process.
            }
        }

        public void Shutdown() {
            Joycon owner;
            Timer timer;

            lock (_sync) {
                if (_shutdown) return;
                _shutdown = true;
                _enabled = false;
                _learning = false;
                owner = _owner;
                _owner = null;
                _overrideOutstanding = false;
                ResetMotionLocked();
                timer = _watchdogTimer;
                _watchdogTimer = null;
            }

            try { if (owner != null) owner.ReleaseLeftStickXbox(); } catch { }

            if (timer != null) {
                try { timer.Dispose(); } catch { }
            }

            SaveConfig();
        }

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;
            Shutdown();
        }

        private void LoadConfig() {
            string json = null;
            try {
                if (File.Exists(_settingsPath)) json = File.ReadAllText(_settingsPath);
                else if (File.Exists(_fallbackSettingsPath)) json = File.ReadAllText(_fallbackSettingsPath);
            } catch {
                json = null;
            }

            if (String.IsNullOrEmpty(json)) return;

            try {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                PedometerConfigDto dto = serializer.Deserialize<PedometerConfigDto>(json);
                if (dto == null) return;

                _thresholdG = Clamp(dto.ThresholdG, MinThresholdG, MaxThresholdG);
                _holdSeconds = Clamp(dto.HoldSeconds, MinHoldSeconds, MaxHoldSeconds);
                _beepEnabled = dto.BeepEnabled;
                if (dto.ToggleButton >= 0 && dto.ToggleButton <= 19) {
                    _toggleButton = (Joycon.Button)dto.ToggleButton;
                }
            } catch {
                // Corrupt config: keep defaults.
            }
        }

        public void SaveConfig() {
            PedometerConfigDto dto = new PedometerConfigDto();
            lock (_sync) {
                dto.ThresholdG = _thresholdG;
                dto.HoldSeconds = _holdSeconds;
                dto.BeepEnabled = _beepEnabled;
                dto.ToggleButton = (int)_toggleButton;
            }

            string json;
            try {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                json = serializer.Serialize(dto);
            } catch {
                return;
            }

            if (TryWriteSettings(_settingsPath, json)) return;
            TryWriteSettings(_fallbackSettingsPath, json);
        }

        private static bool TryWriteSettings(string path, string json) {
            try {
                string directory = Path.GetDirectoryName(path);
                if (!String.IsNullOrEmpty(directory) && !Directory.Exists(directory)) {
                    Directory.CreateDirectory(directory);
                }

                string temp = path + ".tmp";
                File.WriteAllText(temp, json);
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
                return true;
            } catch {
                try {
                    string temp = path + ".tmp";
                    if (File.Exists(temp)) File.Delete(temp);
                } catch { }
                return false;
            }
        }
    }
}
