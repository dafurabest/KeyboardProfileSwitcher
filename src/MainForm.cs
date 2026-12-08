using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using CancellationToken = System.Threading.CancellationToken;
using CancellationTokenSource = System.Threading.CancellationTokenSource;

namespace Shine60Switcher
{
    public sealed class MainForm : Form
    {
        private readonly IProfileDeviceClient client;
        private readonly bool preview;
        private readonly NativeForeground foreground = new NativeForeground();
        private readonly Timer timer = new Timer();
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly Button connectButton = new Button();
        private readonly Button manualButton = new Button();
        private readonly Button autoButton = new Button();
        private readonly Button saveButton = new Button();
        private readonly ComboBox manualProfile = new ComboBox();
        private readonly NumericUpDown defaultProfile = new NumericUpDown();
        private readonly DataGridView ruleGrid = new DataGridView();
        private readonly FlowLayoutPanel ruleActions = new FlowLayoutPanel();
        private readonly TextBox logBox = new TextBox();
        private readonly Label stateLabel = new Label();
        private readonly Label deviceLabel = new Label();
        private readonly Label layerLabel = new Label();
        private readonly Label foregroundLabel = new Label();
        private readonly Label decisionLabel = new Label();
        private readonly string dataDirectory;
        private readonly string logPath;
        private readonly string settingsPath;
        private readonly string previousSettingsPath;
        private ProfileRules appliedRules = ProfileRules.FromSingleRule(ProfileSettings.StarterExecutable);
        private DeviceInfo device;
        private int currentLayer;
        private bool busy;
        private bool autoEnabled;
        private bool touched;
        private bool closing;
        private bool canClose;
        private FocusPolicy policy;
        private string lastForegroundLog;
        private string lastDecisionLog;
        private string lastTimerError;
        private DateTime nextDecisionLog;
        private DateTime keyWaitSince;
        private CancellationTokenSource activeSwitch;
        private int activeSwitchLayer;
        private string switchCancelReason;

        public MainForm(IProfileDeviceClient connection, bool isPreview)
        {
            client = connection;
            preview = isPreview;
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            dataDirectory = Path.Combine(appData, ProfileSettings.DataFolderName);
            logPath = Path.Combine(dataDirectory, "switcher.log");
            settingsPath = Path.Combine(dataDirectory, "settings.xml");
            previousSettingsPath = Path.Combine(appData, "Shine60Switcher", "settings.xml");
            BuildUi();
            HidProfileClient hid = client as HidProfileClient;
            if (hid != null)
                hid.Diagnostic += LogFromWorker;
            LoadSettings();
            UpdateControls();
            timer.Interval = 100;
            timer.Tick += OnTimer;
            if (!preview)
            {
                Shown += async delegate { await ConnectAsync(); };
                timer.Start();
            }
            FormClosing += OnClosing;
            Log("v" + Program.Version + " USB直接接続版を起動しました。");
        }

        private static Label TextLabel(string text, float size, FontStyle style)
        {
            return new Label { Text = text, AutoSize = true,
                Font = new Font("Yu Gothic UI", size, style),
                ForeColor = Color.FromArgb(36, 48, 69),
                Margin = new Padding(0, 0, 0, 8) };
        }

        private void ConfigureButton(Button button, string text, bool accent)
        {
            button.Text = text;
            button.AutoSize = true;
            button.MinimumSize = new Size(150, 39);
            button.Padding = new Padding(10, 3, 10, 3);
            button.Margin = new Padding(0, 0, 10, 5);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Color.FromArgb(206, 214, 227);
            button.BackColor = accent ? Color.FromArgb(41, 94, 208) : Color.White;
            button.ForeColor = accent ? Color.White : Color.FromArgb(36, 48, 69);
            button.Cursor = Cursors.Hand;
        }

        private void BuildUi()
        {
            Text = "Keyboard Profile Switcher " + Program.PreviewVersion;
            Icon = SystemIcons.Application;
            Font = new Font("Yu Gothic UI", 10F);
            BackColor = Color.FromArgb(246, 248, 252);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(768, 718);
            MinimumSize = new Size(664, 669);
            AutoScaleMode = AutoScaleMode.Dpi;

            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 11, Padding = new Padding(22, 18, 22, 16), AutoScroll = true };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int row = 0; row < 11; row++)
                root.RowStyles.Add(new RowStyle(row == 9 ? SizeType.Percent : SizeType.AutoSize, row == 9 ? 100 : 0));
            Controls.Add(root);

            root.Controls.Add(TextLabel("Keyboard Profile Switcher", 21, FontStyle.Bold), 0, 0);

            TableLayoutPanel status = new TableLayoutPanel { ColumnCount = 2, RowCount = 3, AutoSize = true,
                Dock = DockStyle.Fill, Padding = new Padding(13, 9, 13, 8), BackColor = Color.FromArgb(230, 237, 252),
                Margin = new Padding(0, 4, 0, 8) };
            status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
            status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            stateLabel.Text = "自動連動 OFF";
            stateLabel.Font = new Font(Font, FontStyle.Bold);
            deviceLabel.Text = "Shine60をUSBケーブルで接続してください。";
            layerLabel.Text = "現在のプロファイル：未確認";
            foregroundLabel.Text = "操作中のアプリ：—";
            decisionLabel.Text = "自動判定：自動連動はOFFです。";
            foreach (Label label in new Label[] { stateLabel, deviceLabel, layerLabel, foregroundLabel, decisionLabel })
            {
                label.AutoSize = true;
                label.Margin = new Padding(0, 2, 0, 4);
            }
            status.Controls.Add(deviceLabel, 0, 0);
            status.Controls.Add(stateLabel, 1, 0);
            status.Controls.Add(foregroundLabel, 0, 1);
            status.Controls.Add(layerLabel, 1, 1);
            status.Controls.Add(decisionLabel, 0, 2);
            status.SetColumnSpan(decisionLabel, 2);
            root.Controls.Add(status, 0, 1);

            FlowLayoutPanel deviceActions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
            ConfigureButton(connectButton, "接続を確認", false);
            connectButton.Click += async delegate { await ConnectAsync(); };
            deviceActions.Controls.Add(connectButton);
            manualProfile.DropDownStyle = ComboBoxStyle.DropDownList;
            manualProfile.Width = 111;
            manualProfile.AccessibleName = "手動で選ぶプロファイル";
            manualProfile.Margin = new Padding(5, 7, 7, 3);
            for (int index = 1; index <= ProfileRules.ProfileCount; index++)
                manualProfile.Items.Add("Profile " + index);
            manualProfile.SelectedIndex = 0;
            deviceActions.Controls.Add(manualProfile);
            ConfigureButton(manualButton, "手動で切り替え", false);
            manualButton.Click += async delegate { await SwitchAsync(manualProfile.SelectedIndex + 1, true); };
            deviceActions.Controls.Add(manualButton);
            root.Controls.Add(deviceActions, 0, 2);

            root.Controls.Add(TextLabel("アプリ別ルール", 11, FontStyle.Bold), 0, 3);
            ConfigureRuleGrid();
            root.Controls.Add(ruleGrid, 0, 4);
            ruleActions.AutoSize = true;
            ruleActions.Dock = DockStyle.Fill;
            ruleActions.Margin = new Padding(0, 2, 0, 4);
            Button addRule = new Button();
            ConfigureButton(addRule, "行を追加", false);
            addRule.Click += delegate { AddRule("", 0); };
            Button pickApp = new Button();
            ConfigureButton(pickApp, "起動中のアプリから追加", false);
            pickApp.Click += delegate { SelectProcess(); };
            Button removeRule = new Button();
            ConfigureButton(removeRule, "選択行を削除", false);
            removeRule.Click += delegate
            {
                DataGridViewRow row = ruleGrid.CurrentRow;
                if (row != null)
                {
                    ruleGrid.CancelEdit();
                    ruleGrid.Rows.Remove(row);
                }
            };
            ruleActions.Controls.AddRange(new Control[] { addRule, pickApp, removeRule });
            root.Controls.Add(ruleActions, 0, 5);

            FlowLayoutPanel defaults = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
            Label defaultLabel = TextLabel("未登録のアプリで使う Profile", 10, FontStyle.Regular);
            defaultLabel.Margin = new Padding(0, 10, 9, 0);
            defaults.Controls.Add(defaultLabel);
            defaultProfile.Minimum = 1;
            defaultProfile.Maximum = ProfileRules.ProfileCount;
            defaultProfile.Width = 56;
            defaultProfile.Margin = new Padding(0, 7, 14, 0);
            defaultProfile.AccessibleName = defaultLabel.Text;
            defaults.Controls.Add(defaultProfile);
            ConfigureButton(saveButton, "ルールを保存", false);
            saveButton.Click += delegate { SaveEditedRules(); };
            defaults.Controls.Add(saveButton);
            root.Controls.Add(defaults, 0, 6);

            ConfigureButton(autoButton, "自動連動を開始", true);
            autoButton.Click += async delegate { await ToggleAutoAsync(); };
            root.Controls.Add(autoButton, 0, 7);
            root.Controls.Add(TextLabel("動作ログ", 9, FontStyle.Bold), 0, 8);
            logBox.Multiline = true;
            logBox.ReadOnly = true;
            logBox.ScrollBars = ScrollBars.Vertical;
            logBox.Dock = DockStyle.Fill;
            logBox.BackColor = Color.White;
            logBox.MinimumSize = new Size(0, 68);
            root.Controls.Add(logBox, 0, 9);

            FlowLayoutPanel footer = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill,
                Margin = new Padding(0, 12, 0, 0) };
            Button copyLog = new Button();
            ConfigureButton(copyLog, "ログをコピー", false);
            copyLog.Click += delegate
            {
                try { Clipboard.SetText(logBox.Text.Length == 0 ? "ログはありません。" : logBox.Text); }
                catch (Exception error) { Log("コピーできません: " + error.Message); }
            };
            Button minimize = new Button();
            ConfigureButton(minimize, "通知領域へ最小化", false);
            minimize.Click += delegate { tray.Visible = true; Hide(); };
            footer.Controls.Add(copyLog);
            footer.Controls.Add(minimize);
            root.Controls.Add(footer, 0, 10);

            tray.Icon = Icon;
            tray.Text = "Keyboard Profile Switcher · OFF";
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("画面を開く", null, delegate { ShowWindow(); });
            menu.Items.Add("停止して既定に戻す", null, async delegate
            {
                if (!busy)
                    await StopAutoAsync();
            });
            menu.Items.Add("既定に戻して終了", null, delegate { Close(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowWindow(); };
        }

        private void ConfigureRuleGrid()
        {
            ruleGrid.AccessibleName = "アプリ別の切り替えルール";
            ruleGrid.Dock = DockStyle.Fill;
            ruleGrid.Height = 153;
            ruleGrid.MinimumSize = new Size(0, 127);
            ruleGrid.Margin = new Padding(0, 0, 0, 6);
            ruleGrid.BackgroundColor = Color.White;
            ruleGrid.BorderStyle = BorderStyle.FixedSingle;
            ruleGrid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            ruleGrid.EnableHeadersVisualStyles = false;
            ruleGrid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 239, 246);
            ruleGrid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(36, 48, 69);
            ruleGrid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(224, 235, 255);
            ruleGrid.DefaultCellStyle.SelectionForeColor = Color.FromArgb(24, 46, 92);
            ruleGrid.RowHeadersVisible = false;
            ruleGrid.AllowUserToAddRows = false;
            ruleGrid.AllowUserToDeleteRows = false;
            ruleGrid.AllowUserToResizeRows = false;
            ruleGrid.MultiSelect = false;
            ruleGrid.SelectionMode = DataGridViewSelectionMode.CellSelect;
            ruleGrid.Columns.Add(new DataGridViewTextBoxColumn {
                HeaderText = "実行ファイル名", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                SortMode = DataGridViewColumnSortMode.NotSortable, MaxInputLength = 255 });
            DataGridViewComboBoxColumn number = new DataGridViewComboBoxColumn {
                HeaderText = "Profile", Width = 105, ValueType = typeof(int), SortMode = DataGridViewColumnSortMode.NotSortable };
            for (int index = 1; index <= ProfileRules.ProfileCount; index++)
                number.Items.Add(index);
            ruleGrid.Columns.Add(number);
        }

        private void AddRule(string executable, int editColumn)
        {
            if (!ruleGrid.EndEdit())
                return;
            int index = ruleGrid.Rows.Add(executable, 2);
            ruleGrid.CurrentCell = ruleGrid.Rows[index].Cells[editColumn];
            ruleGrid.Focus();
            ruleGrid.BeginEdit(true);
        }

        private void ShowWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void UpdateControls()
        {
            connectButton.Enabled = !busy && !closing && !autoEnabled;
            manualButton.Enabled = device != null && !busy && !closing && !autoEnabled;
            manualProfile.Enabled = manualButton.Enabled;
            autoButton.Enabled = device != null && !busy && !closing;
            bool editable = !autoEnabled && !busy && !closing;
            ruleGrid.ReadOnly = !editable;
            ruleActions.Enabled = editable;
            defaultProfile.Enabled = editable;
            saveButton.Enabled = editable;
            autoButton.Text = autoEnabled ? "自動連動を停止・既定に戻す" : "自動連動を開始";
            stateLabel.Text = "自動連動 " + (autoEnabled ? "ON" : "OFF");
            layerLabel.Text = "現在のプロファイル：" + (currentLayer == 0 ? "未確認" : "Profile " + currentLayer);
            tray.Text = "Keyboard Profile Switcher · " + (autoEnabled ? "ON" : "OFF");
            if (!autoEnabled)
                decisionLabel.Text = "自動判定：自動連動はOFFです。";
        }

        public void Log(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message;
            if (logBox.TextLength > 14000)
                logBox.Text = logBox.Text.Substring(logBox.TextLength - 10000);
            logBox.AppendText(line + Environment.NewLine);
            if (preview)
                return;
            try
            {
                Directory.CreateDirectory(dataDirectory);
                if (File.Exists(logPath) && new FileInfo(logPath).Length > 512 * 1024)
                    File.WriteAllText(logPath, "", EncodingForFiles);
                File.AppendAllText(logPath, DateTime.Now.ToString("yyyy-MM-dd ") + line + Environment.NewLine, EncodingForFiles);
            }
            catch { /* A log folder failure must not interrupt profile recovery. */ }
        }

        private void LogFromWorker(string message)
        {
            if (IsDisposed || Disposing || !IsHandleCreated)
                return;
            try
            {
                BeginInvoke(new Action(delegate { if (!IsDisposed) Log(message); }));
            }
            catch (InvalidOperationException) { /* The window may be closing. */ }
        }

        private static System.Text.Encoding EncodingForFiles
        {
            get { return new System.Text.UTF8Encoding(false); }
        }

        private async Task ConnectAsync()
        {
            if (busy)
                return;
            busy = true;
            device = null;
            currentLayer = 0;
            UpdateControls();
            Log("接続確認中（読み取りのみ）…");
            try
            {
                List<DeviceInfo> devices = await Task.Run(() => client.Discover());
                List<DeviceInfo> supported = devices.Where(d => d.IsSupported)
                    .GroupBy(d => d.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
                foreach (DeviceInfo found in devices)
                    Log("検出: ID=" + found.Id + " VID=" + found.Vid.ToString("X4") + " PID=" + found.Pid.ToString("X4") + (found.IsSupported ? " 対応" : " 対象外"));
                if (supported.Count != 1)
                    throw new InvalidOperationException(supported.Count == 0
                        ? "対応するShine60が見つかりません。USBケーブルと本体の接続モードを確認してください。"
                        : "Shine60が複数見つかりました。切り替える1台を接続してください。");
                DeviceInfo selected = supported[0];
                int layer = await Task.Run(() => client.ReadLayer(selected));
                device = selected;
                currentLayer = layer;
                deviceLabel.Text = "Shine60 · USB · 機器ID " + device.Id;
                Log("USB接続を確認しました。現在はProfile " + currentLayer + "です。");
            }
            catch (Exception error)
            {
                deviceLabel.Text = "接続を確認できませんでした。ログを確認してください。";
                Log("接続エラー: " + error.Message);
                Log("USBを挿し直して再接続してください。他のキーボード設定画面を開いている場合は終了してから試せます。");
            }
            finally
            {
                busy = false;
                UpdateControls();
            }
        }

        private async Task<bool> SwitchAsync(int layer, bool manual)
        {
            if (device == null || busy)
                return false;
            busy = true;
            touched = true;
            CancellationTokenSource cancellation = new CancellationTokenSource();
            CancellationToken token = cancellation.Token;
            activeSwitch = cancellation;
            activeSwitchLayer = layer;
            switchCancelReason = "前面ウインドウまたはキーの状態が変わりました";
            UpdateControls();
            try
            {
                DeviceInfo selected = device;
                int confirmed = await Task.Run(() => client.SwitchLayer(selected, layer, token));
                currentLayer = confirmed;
                Log("Profile " + confirmed + "を本体で確認" + (manual ? "（手動）" : ""));
                return true;
            }
            catch (Exception error)
            {
                if (error is OperationCanceledException && token.IsCancellationRequested)
                {
                    currentLayer = 0;
                    Log("切替を中断しました（" + switchCancelReason + "）。次の操作で本体のプロファイルを読み直します。");
                    return false;
                }
                autoEnabled = false;
                currentLayer = 0;
                Log("切替エラー: " + error.Message);
                Log("自動連動を停止しました。接続を確認し、必要なら手動で既定のプロファイルに戻してください。");
                ShowWindow();
                return false;
            }
            finally
            {
                activeSwitch = null;
                cancellation.Dispose();
                busy = false;
                UpdateControls();
            }
        }

        private async Task ToggleAutoAsync()
        {
            if (device == null || busy)
                return;
            if (autoEnabled)
            {
                await StopAutoAsync();
                return;
            }
            try
            {
                ProfileRules rules = ReadEditedRules();
                try { SaveSettings(rules); }
                catch (Exception error) { Log("ルールは今回の起動中に有効です。保存エラー  " + error.Message); }
                appliedRules = rules;
                policy = new FocusPolicy(rules, TimeSpan.FromMilliseconds(100));
                lastForegroundLog = lastDecisionLog = lastTimerError = null;
                nextDecisionLog = DateTime.MinValue;
                keyWaitSince = DateTime.MinValue;
                autoEnabled = true;
                UpdateControls();
                Log("自動連動ON  アプリ別ルール " + rules.Rules.Count + "件 ／ 既定 Profile " + rules.DefaultProfile);
            }
            catch (Exception error)
            {
                MessageBox.Show(this, error.Message, "ルールを確認", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private async Task StopAutoAsync()
        {
            if (busy)
                return;
            autoEnabled = false;
            Log("自動連動OFF。既定のProfile " + appliedRules.DefaultProfile + "へ戻します。");
            UpdateControls();
            if (device != null)
                await SwitchAsync(appliedRules.DefaultProfile, false);
        }

        private async void OnTimer(object sender, EventArgs eventArgs)
        {
            if (closing || preview)
                return;
            try
            {
                ForegroundInfo info = foreground.Read();
                foregroundLabel.Text = "操作中のアプリ：" + ForegroundDescription(info);
                if (!autoEnabled || device == null || policy == null)
                    return;
                if (busy)
                {
                    if (activeSwitch != null && !activeSwitch.IsCancellationRequested)
                    {
                        int? desired = policy.DesiredLayer(info);
                        if (!desired.HasValue || desired.Value != activeSwitchLayer)
                        {
                            switchCancelReason = "前面ウインドウが変わりました";
                            activeSwitch.Cancel();
                        }
                        else if (foreground.ReadHeldKeys().AnyHeld)
                        {
                            switchCancelReason = "キーが押されました";
                            activeSwitch.Cancel();
                        }
                    }
                    decisionLabel.Text = "自動判定：本体との通信中です。";
                    return;
                }
                DateTime now = DateTime.UtcNow;
                FocusDecision decision = policy.Decide(info, now, currentLayer, false);
                KeyboardHoldState keys = null;
                if (decision.Kind == FocusDecisionKind.SwitchRequired)
                {
                    keys = foreground.ReadHeldKeys();
                    if (keys.AnyHeld)
                        decision = policy.Decide(info, now, currentLayer, true);
                }
                ReportDecision(info, decision, keys, now);
                if (decision.Kind == FocusDecisionKind.SwitchRequired)
                {
                    Log("自動切替要求  " + ForegroundDescription(info) + " → Profile " + decision.DesiredLayer);
                    await SwitchAsync(decision.DesiredLayer, false);
                }
            }
            catch (Exception error)
            {
                // A missing/failed Windows API must not silently stop every tick.
                string details = error.ToString();
                if (lastTimerError != details)
                {
                    Log("自動判定エラー: " + details);
                    lastTimerError = details;
                }
                autoEnabled = false;
                if (activeSwitch != null)
                    activeSwitch.Cancel();
                UpdateControls();
                decisionLabel.Text = "自動判定：エラーで停止しました。ログをコピーしてください。";
            }
        }

        private static string ForegroundDescription(ForegroundInfo info)
        {
            return (info.IsKnown ? info.ProcessName + ".exe" : "取得できません") + " (PID " + info.ProcessId + ")";
        }

        private static string DecisionDescription(FocusDecision decision)
        {
            if (decision.Kind == FocusDecisionKind.UnknownForeground)
                return "前面アプリの取得待ち";
            string target = (decision.IsTarget ? "アプリ別ルール" : "既定") + " → Profile " + decision.DesiredLayer;
            switch (decision.Kind)
            {
                case FocusDecisionKind.Settling: return target + " ／ ウインドウの安定待ち";
                case FocusDecisionKind.AlreadySelected: return target + " ／ 選択済み";
                case FocusDecisionKind.KeyHeld: return target + " ／ キーを離すまで待機";
                default: return target + " ／ 切替を要求";
            }
        }

        private void ReportDecision(ForegroundInfo info, FocusDecision decision, KeyboardHoldState keys, DateTime now)
        {
            string description = DecisionDescription(decision);
            decisionLabel.Text = "自動判定：" + description +
                (decision.Kind == FocusDecisionKind.KeyHeld && keys != null ? "（" + keys.Summary + "）" : "");
            string focus = ForegroundDescription(info) + (info.IsKnown ? "" : " ／ " + info.Error);
            if (focus != lastForegroundLog)
            {
                Log("前面アプリ: " + focus);
                lastForegroundLog = focus;
            }
            if (decision.Kind == FocusDecisionKind.KeyHeld)
            {
                if (keyWaitSince == DateTime.MinValue)
                    keyWaitSince = now;
                // Short Alt+Tab holds are normal. Do not log individual key
                // states or character identities; report a persistent wait only.
                if (now - keyWaitSince < TimeSpan.FromSeconds(2))
                    return;
            }
            else
                keyWaitSince = DateTime.MinValue;
            if (decision.Kind == FocusDecisionKind.Settling)
                return;
            string status = description + " ／ 現在=" + currentLayer;
            if (status != lastDecisionLog || now >= nextDecisionLog)
            {
                Log("自動判定: " + status);
                lastDecisionLog = status;
                nextDecisionLog = now.AddSeconds(10);
            }
        }

        private void SelectProcess()
        {
            List<string> names = new List<string>();
            int ownProcessId;
            using (Process ownProcess = Process.GetCurrentProcess())
                ownProcessId = ownProcess.Id;
            foreach (Process process in Process.GetProcesses())
            {
                using (process)
                {
                    try
                    {
                        if (process.MainWindowHandle != IntPtr.Zero && process.Id != ownProcessId)
                            names.Add(process.ProcessName + ".exe");
                    }
                    catch { }
                }
            }
            using (Form picker = new Form())
            {
                picker.Text = "起動中のアプリから選ぶ";
                picker.Font = Font;
                picker.Size = new Size(440, 420);
                picker.StartPosition = FormStartPosition.CenterParent;
                ListBox list = new ListBox { Dock = DockStyle.Fill };
                list.Items.AddRange(names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).Cast<object>().ToArray());
                Button choose = new Button { Text = "このアプリを使う", Dock = DockStyle.Bottom, Height = 42 };
                choose.Click += delegate
                {
                    if (list.SelectedItem == null)
                        return;
                    picker.DialogResult = DialogResult.OK;
                };
                picker.Controls.Add(list);
                picker.Controls.Add(choose);
                if (picker.ShowDialog(this) == DialogResult.OK)
                    AddRule(list.SelectedItem.ToString(), 1);
            }
        }

        private void LoadSettings()
        {
            if (!preview)
            {
                try { appliedRules = ProfileSettings.Load(settingsPath, previousSettingsPath); }
                catch (Exception error) { Log("保存済みのルールを読み取れず、初期値を表示しています。" + error.Message); }
            }
            defaultProfile.Value = appliedRules.DefaultProfile;
            foreach (ProfileRule rule in appliedRules.Rules)
                ruleGrid.Rows.Add(rule.Executable, rule.Profile);
        }

        private ProfileRules ReadEditedRules()
        {
            if (!ruleGrid.EndEdit())
                throw new InvalidOperationException("編集中のルールを確定してください。");
            var rules = new List<ProfileRule>();
            foreach (DataGridViewRow row in ruleGrid.Rows)
            {
                try
                {
                    if (!(row.Cells[1].Value is int))
                        throw new ArgumentException("プロファイル番号を選んでください。");
                    rules.Add(new ProfileRule(row.Cells[0].Value as string, (int)row.Cells[1].Value));
                }
                catch (ArgumentException error)
                {
                    ruleGrid.CurrentCell = row.Cells[0];
                    throw new ArgumentException((row.Index + 1) + "行目  " + error.Message, error);
                }
            }
            return new ProfileRules((int)defaultProfile.Value, rules);
        }

        private void SaveSettings(ProfileRules rules)
        {
            if (!preview)
                ProfileSettings.Save(settingsPath, rules);
        }

        private void SaveEditedRules()
        {
            try
            {
                ProfileRules rules = ReadEditedRules();
                SaveSettings(rules);
                appliedRules = rules;
                Log("ルールを保存しました。" + rules.Rules.Count + "件 ／ 既定 Profile " + rules.DefaultProfile);
            }
            catch (Exception error)
            {
                MessageBox.Show(this, error.Message, "ルールを保存できません", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private async void OnClosing(object sender, FormClosingEventArgs eventArgs)
        {
            if (canClose || preview)
            {
                timer.Stop();
                tray.Dispose();
                return;
            }
            eventArgs.Cancel = true;
            if (closing)
                return;
            closing = true;
            autoEnabled = false;
            if (activeSwitch != null)
            {
                switchCancelReason = "終了処理に入りました";
                activeSwitch.Cancel();
            }
            timer.Stop();
            UpdateControls();
            Stopwatch stopWatch = Stopwatch.StartNew();
            while (busy && stopWatch.ElapsedMilliseconds < 3500)
                await Task.Delay(50);
            bool restored = !touched || device == null;
            if (!restored && !busy)
            {
                Task<bool> restore = SwitchAsync(appliedRules.DefaultProfile, false);
                if (await Task.WhenAny(restore, Task.Delay(3500)) == restore)
                    restored = await restore;
                else if (activeSwitch != null)
                    activeSwitch.Cancel();
            }
            if (!restored)
                MessageBox.Show(this, "既定に戻すには、sharkfinのKeysでProfile " + appliedRules.DefaultProfile + "を選んでください。",
                    "プロファイルを確認", MessageBoxButtons.OK, MessageBoxIcon.Information);
            canClose = true;
            Close();
        }
    }
}
