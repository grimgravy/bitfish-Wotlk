using System;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Bitfish
{
    public partial class BitfishForm : Form
    {
        public static BitfishForm instance; 

        private readonly MemoryReader memoryReader;
        private readonly ConfigHandler configHandler;
        private readonly Bot bot;

        private List<Process> processList;
        private List<Process> wowList;

        private int savedChecksum;

        private bool processFound;

        // --- 1.1.0: log, tray, hotkey, stats ---
        private readonly NotifyIcon trayIcon;
        private readonly string logFilePath =
            AppDomain.CurrentDomain.BaseDirectory + "bitfish.log";
        private int stopCount;
        private DateTime lastCatchTime;
        private bool hasCaught;
        private bool running;

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        private const int HOTKEY_ID = 1;
        private const int WM_HOTKEY = 0x0312;

        public BitfishForm()
        {
            if (instance == null)
                instance = this;

            InitializeComponent();
            memoryReader = new MemoryReader();
            configHandler = new ConfigHandler();
            bot = new Bot(memoryReader);

            savedChecksum = configHandler.GetChecksum();
            Console.WriteLine($"Got checksum: {savedChecksum:X}");
            UpdateOptions(configHandler.GetConfig());

            // Language selector (English / Português), next to Show log.
            languageSelector = new ComboBox
            {
                Location = new System.Drawing.Point(340, 314),
                Size = new System.Drawing.Size(110, 21),
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            languageSelector.Items.AddRange(new object[] { "English", "Português" });
            languageSelector.SelectedIndex =
                configHandler.GetConfig().Language == "pt" ? 1 : 0;
            languageSelector.SelectedIndexChanged += (s, e) =>
            {
                ApplyLanguage(languageSelector.SelectedIndex == 1);
                CompareChecksum();
            };
            Controls.Add(languageSelector);
            ApplyLanguage(languageSelector.SelectedIndex == 1);

            WowIDList.Visible = false;
            ConfirmProcessButton.Visible = false;
            processFound = false;

            // Seasonal icon by calendar event (Santa hat at Christmas, etc.).
            ApplySeasonalIcon();
            var seasonTimer = new Timer { Interval = 60 * 60 * 1000 };
            seasonTimer.Tick += (s, e) => ApplySeasonalIcon();
            seasonTimer.Start();

            // Tray icon: minimize hides to tray, double-click restores.
            trayIcon = new NotifyIcon
            {
                Icon = Icon,
                Text = "Bitfish",
                Visible = true
            };
            var trayMenu = new ContextMenuStrip();
            trayShowItem = trayMenu.Items.Add("Show", null, (s, e) => RestoreFromTray());
            trayStartItem = trayMenu.Items.Add("Start fishing", null, (s, e) => { if (!running) StartButton_Click(s, e); });
            trayStopItem = trayMenu.Items.Add("Stop", null, (s, e) => { if (running) StopButton_Click(s, e); });
            trayUpdateItem = trayMenu.Items.Add("Check for updates", null, (s, e) => CheckForUpdates(true));
            trayExitItem = trayMenu.Items.Add("Exit", null, (s, e) => Close());
            ApplyLanguage(portuguese);
            trayIcon.ContextMenuStrip = trayMenu;
            trayIcon.DoubleClick += (s, e) => RestoreFromTray();

            // Global hotkey Ctrl+F9 toggles fishing.
            RegisterHotKey(Handle, HOTKEY_ID, 0x0002 /* MOD_CONTROL */, 0x78 /* F9 */);

            Log("Bitfish 1.1.0 started. Ctrl+F9 starts/stops fishing.");
            CheckForUpdates(false);
        }

        private string currentSeasonalEvent;

        private void ApplySeasonalIcon()
        {
            Icon seasonal = SeasonalIcon.GetIcon(DateTime.Now, out string eventName);
            if (seasonal == null)
                return;
            Icon = seasonal;
            if (trayIcon != null)
                trayIcon.Icon = seasonal;
            if (eventName != currentSeasonalEvent)
            {
                currentSeasonalEvent = eventName;
                if (eventName != null)
                    Log("Seasonal icon: " + eventName);
            }
        }

        /// <summary>
        /// Checks GitHub for a newer release. On startup it only speaks
        /// up when there is an update; from the tray menu it always
        /// reports the result.
        /// </summary>
        private async void CheckForUpdates(bool manual)
        {
            if (manual)
                Log("Checking for updates...");
            UpdateChecker.UpdateInfo update = await UpdateChecker.CheckAsync();
            if (update == null)
            {
                if (manual)
                    Log($"You are up to date (version {UpdateChecker.CurrentVersion}).");
                return;
            }

            Log($"Update available: {update.Tag} (you have {UpdateChecker.CurrentVersion}).");
            trayIcon.ShowBalloonTip(5000, "Bitfish update available",
                $"Version {update.Tag} is available on GitHub.", ToolTipIcon.Info);
            DialogResult answer = MessageBox.Show(
                $"A new Bitfish version is available: {update.Tag}\n" +
                $"You are running {UpdateChecker.CurrentVersion}.\n\n" +
                "Open the download page now?",
                "Bitfish update", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer == DialogResult.Yes)
            {
                try { Process.Start(update.DownloadUrl); }
                catch (Exception ex) { Log("Could not open download page: " + ex.Message); }
            }
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized)
            {
                Hide();
                trayIcon.ShowBalloonTip(1500, "Bitfish",
                    "Minimized to tray. Double-click to restore.", ToolTipIcon.Info);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            UnregisterHotKey(Handle, HOTKEY_ID);
            trayIcon.Visible = false;
            trayIcon.Dispose();
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID)
            {
                if (running)
                    StopButton_Click(this, EventArgs.Empty);
                else if (StartButton.Enabled)
                    StartButton_Click(this, EventArgs.Empty);
            }
            base.WndProc(ref m);
        }

        /// <summary>
        /// Thread-safe log line: shows in the window log box and appends
        /// to bitfish.log next to the executable.
        /// </summary>
        internal void Log(string message)
        {
            string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
            Console.WriteLine(line);
            try { File.AppendAllText(logFilePath, line + Environment.NewLine); }
            catch { /* log file is best effort */ }

            if (LogBox.InvokeRequired)
            {
                LogBox.BeginInvoke(new Action(() => AddLogLine(line)));
                return;
            }
            AddLogLine(line);
        }

        private void AddLogLine(string line)
        {
            LogBox.Items.Add(line);
            while (LogBox.Items.Count > 200)
                LogBox.Items.RemoveAt(0);
            LogBox.TopIndex = LogBox.Items.Count - 1;
        }

        private void OpenLogButton_Click(object sender, EventArgs e)
        {
            try
            {
                if (!File.Exists(logFilePath))
                    File.WriteAllText(logFilePath, "");
                Process.Start("notepad.exe", logFilePath);
            }
            catch (Exception ex)
            {
                Log("Could not open log file: " + ex.Message);
            }
        }

        /// <summary>Sound alert, honoring the Sound alerts option.</summary>
        internal void PlayAlert(bool urgent = false)
        {
            if (!SoundAlertsCheckBox.Checked)
                return;
            if (urgent)
                SystemSounds.Hand.Play();
            else
                SystemSounds.Asterisk.Play();
        }

        internal void RegisterStop(string reason)
        {
            stopCount++;
            if (StopsLabel.InvokeRequired)
            {
                StopsLabel.BeginInvoke(new Action(() => RegisterStop(reason)));
                return;
            }
            StopsLabel.Text = T($"Stops: {stopCount}", $"Paradas: {stopCount}");
            Log("Stopped: " + reason);
            if (reason == "lost connection to Wow")
            {
                // Offer reconnecting right away instead of leaving
                // the window looking ready with no game behind it.
                RetryButton.Text = T("Reconnect", "Reconectar");
                RetryButton.Visible = true;
                StatusLabel.Text = T("Wow not found", "Wow não encontrado");
                StatusLabel.ForeColor = Color.Red;
            }
        }


        private void BitfishOnLoad(object sender, EventArgs e)
        {
            FindWowProcess();
        }

        /// <summary>
        /// Searches the process list for a process named Wow. If multiple is found
        /// we allow user to select one with GUI. If no process was found the retry
        /// button appears.
        /// </summary>
        private void FindWowProcess()
        {
            // Search for processes.
            processList = new List<Process>(Process.GetProcessesByName("Wow"));
            wowList = new List<Process>();
            int id = 0;
            RetryButton.Visible = false;
            foreach (Process p in processList)
            {
                Console.WriteLine("Found Wow process! pid={0}", p.Id);
                id = p.Id;
                wowList.Add(p);
                processFound = true;
            }

            if (wowList.Count > 1)
            {
                Console.WriteLine("Multiple process was found"); ;
                for (int i = 0; i < wowList.Count; i++)
                    WowIDList.Items.Add(wowList[i].Id);
                WowIDList.SelectedIndex = 0;
                WowIDList.Visible = true;
                ConfirmProcessButton.Visible = true;
                StatusLabel.Text = T("Please choose a specific process >", "Escolha um processo >");
                Log($"Found {wowList.Count} Wow processes, choose one.");
                StatusLabel.ForeColor = Color.Orange;
            }
            else if (wowList.Count <= 0)
            {
                Console.WriteLine("No processes was found.");
                StatusLabel.Text = T("No process was found", "Nenhum processo encontrado");
                Log("No Wow process found. Open the game and hit Retry.");
                StatusLabel.ForeColor = Color.Red;
                RetryButton.Visible = true;
            }
            else
                OpenProcess(id);
        }

        /// <summary>
        /// Attepmts to open process with specified id.
        /// </summary>
        /// <param name="id"></param>
        private void OpenProcess(int id)
        {
            // Open process
            bool open = memoryReader.OpenProcess(id);
            bool hooked = false;
            if (open)
                hooked = memoryReader.Init();

            if (open && hooked)
                SetReady();
            else
            {
                Console.WriteLine("Initialization failed!");
                StatusLabel.Text = T("Please enter world and hit retry", "Entre no mundo e tente de novo");
                Log("Wow found but not in world yet. Enter world and hit Retry.");
                StatusLabel.ForeColor = Color.Red;
                RetryButton.Visible = true;
                StartButton.Enabled = false;
                StopButton.Enabled = false;
            }
        }

        /// <summary>
        /// Tries to search for Wow process again or init the memory reader
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void RetryButton_Click(object sender, EventArgs e)
        {
            if (!processFound)
                FindWowProcess();
            else
            {
                // Reconnect(), not Init(): after Wow was closed the
                // old PID/handle are dead, so a fresh Wow process
                // has to be found and opened. Init() alone kept
                // failing on the closed process.
                bool status = memoryReader.Reconnect();
                if (status)
                    SetReady();
                else
                    Log("Wow not found yet. Open the game, enter the world and hit Reconnect again.");
            }
        }

        private void ConfirmProcessButton_Click(object sender, EventArgs e)
        {
            int index = WowIDList.SelectedIndex;
            if (index == -1)
                index = 0;
            int procId = wowList[index].Id;
            OpenProcess(procId);
        }

        private void SetReady()
        {
            StatusLabel.Text = T("Ready", "Pronto");
            StatusLabel.ForeColor = Color.Green;
            Console.WriteLine("Bot is ready");
            WowIDList.Visible = false;
            ConfirmProcessButton.Visible = false;
            ProcIdLabel.Text = $"Process ID: {memoryReader.GetProcessId()}";
            ProcIdLabel.Visible = true;
            Log($"Connected to Wow (PID {memoryReader.GetProcessId()}). Ready.");
            RetryButton.Visible = false;
            StartButton.Enabled = true;
        }

        /// <summary>Shows the waiting-to-reconnect state in the status label.</summary>
        internal void SetWaitingReconnect(bool waiting)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SetWaitingReconnect(waiting)));
                return;
            }
            if (waiting)
            {
                StatusLabel.Text = T("Waiting for Wow...", "Aguardando o Wow...");
                StatusLabel.ForeColor = Color.DarkOrange;
                RetryButton.Text = T("Reconnect", "Reconectar");
                RetryButton.Visible = true;
            }
            else
            {
                RetryButton.Visible = false;
                if (running)
                {
                    StatusLabel.Text = T("Fishing ...", "Pescando ...");
                    StatusLabel.ForeColor = Color.Green;
                }
            }
        }

        private bool starting;

        private async void StartButton_Click(object sender, EventArgs e)
        {
            if (starting || running)
                return;
            starting = true;
            StartButton.Enabled = false;
            StatusLabel.Text = T("Connecting...", "Conectando...");
            StatusLabel.ForeColor = Color.DarkOrange;
            Log("Starting fishing...");
            // Bot.Start may wait up to 2 minutes for the player to
            // enter the world; run it off the UI thread so the
            // window does not freeze ("not responding") meanwhile.
            bool started = await Task.Run(() =>
            {
                bot.Start(out bool ok);
                return ok;
            });
            starting = false;
            if (started)
            {
                UpdateStatus(true);
                CurrentSessionBox.Visible = true;
                Log("Fishing started.");
            }
            else
            {
                StartButton.Enabled = true;
                Log("Could not start: enter the world first.");
            }
        }

        private void StopButton_Click(object sender, EventArgs e)
        {
            bot.Stop();
            UpdateStatus(false);
        }

        /// <summary>
        /// Updates the Start, Stop button and the status label.
        /// </summary>
        /// <param name="status"></param>
        internal void UpdateStatus(bool running, bool memoryError = false)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => UpdateStatus(running, memoryError)));
                return;
            }
            if (memoryError)
            {
                StatusLabel.Text = T("Please enter world before starting", "Entre no mundo antes de começar");
                StatusLabel.ForeColor = Color.Red;
                StopButton.Enabled = false;
                return;
            }

            this.running = running;
            if (running)
            {
                StatusLabel.Text = T("Fishing ...", "Pescando ...");
                StatusLabel.ForeColor = Color.Green;
                StartButton.Enabled = false;
                StopButton.Enabled = true;
            }
            else
            {
                StatusLabel.Text = T("Stopped.", "Parado.");
                StatusLabel.ForeColor = Color.Green;
                StartButton.Enabled = true;
                StopButton.Enabled = false;
            }
        }

        /// <summary>
        /// Updates the Fish Caught label with specifed value
        /// </summary>
        /// <param name="v"></param>
        internal void UpdateFishCaught(int fishCaught)
        {
            lastFishCaught = fishCaught;
            FishCaughtLabel.Text = T($"Fish Caught: {fishCaught}", $"Peixes: {fishCaught}");
            lastCatchTime = DateTime.Now;
            hasCaught = true;
            LastCatchLabel.Text = T("Last catch: just now", "Último peixe: agora");
            // The catch line (with loot time) is logged by Bot.cs.
        }

        /// <summary>
        /// Updates the current session timer value
        /// </summary>
        internal void UpdateTimer(int seconds)
        {
            // transform seconds to MM:SS
            int sec = seconds % 60;
            int min = seconds / 60;
            TimerLabel.Text = T($"Time: {min}m {sec}s", $"Tempo: {min}m {sec}s");

            // Fish per hour, from the session clock.
            int caught = 0;
            caught = lastFishCaught;
            double perHour = seconds > 0 ? caught * 3600.0 / seconds : 0;
            FishPerHourLabel.Text = T($"Fish/hour: {perHour:0}", $"Peixes/hora: {perHour:0}");

            if (hasCaught)
            {
                int ago = (int)(DateTime.Now - lastCatchTime).TotalSeconds;
                LastCatchLabel.Text = ago < 5
                    ? T("Last catch: just now", "Último peixe: agora")
                    : T($"Last catch: {ago}s ago", $"Último peixe: há {ago}s");
            }
        }

        internal string GetFishingPole()
        {
            return FishingPoleSelector.GetItemText(FishingPoleSelector.SelectedItem);
        }

        #region OPTIONS

        /// <summary>
        /// Sets values for each option alternative
        /// </summary>
        /// <param name="config"></param>
        internal void UpdateOptions(Config cfg)
        {
            EnableTimerCheckBox.Checked = cfg.EnableTimer;
            TimerDuration.Value = cfg.TimerDuration;
            LogoutWhenDoneCheckBox.Checked = cfg.LogoutWhenDone;
            LogoutWhenDeadCheckBox.Checked = cfg.LogoutWhenDead;
            HearthstoneCheckBox.Checked = cfg.HearthstoneWhenDone;
            InventoryFullCheckbox.Checked = cfg.StopIfInventoryFull;
            NearybyPlayerCheckbox.Checked = cfg.NearbyPlayer;
            AutoEquipCheckbox.Checked = cfg.AutoEquip;
            FishingPoleSelector.SelectedIndex = cfg.FishingPole;
            WintergraspCheckbox.Checked = cfg.Wintergrasp;
            PreventAfkCheckBox.Checked = cfg.PreventAfk;
            SoundAlertsCheckBox.Checked = cfg.SoundAlerts;
            ShowLogCheckBox.Checked = cfg.ShowLog;
            ApplyShowLog();
        }

        private int GetCurrentOptionChecksum()
        {
            return (EnableTimerCheckBox.Checked ? 1 : 0) << 0 |
                (LogoutWhenDoneCheckBox.Checked ? 1 : 0) << 1 |
                (LogoutWhenDeadCheckBox.Checked ? 1 : 0) << 2 |
                (HearthstoneCheckBox.Checked ? 1 : 0) << 3 |
                (InventoryFullCheckbox.Checked ? 1 : 0) << 4 |
                (AutoEquipCheckbox.Checked ? 1 : 0) << 5 |
                (FishingPoleSelector.SelectedIndex & 0xF) << 6 |
                (NearybyPlayerCheckbox.Checked ? 1 : 0) << 10 |
                (WintergraspCheckbox.Checked ? 1 : 0) << 11 |
                (PreventAfkCheckBox.Checked ? 1 : 0) << 12 |
                (SoundAlertsCheckBox.Checked ? 1 : 0) << 13 |
                (ShowLogCheckBox.Checked ? 1 : 0) << 14 |
                (int)TimerDuration.Value << 15 |
                (languageSelector != null && languageSelector.SelectedIndex == 1 ? 1 : 0) << 30;
        }

        /// <summary>
        /// Compares the saved checksum which comes from config file to the current state of options
        /// If they are not the same we enable the Save Button so user can overwrite the config file.
        /// </summary>
        private void CompareChecksum()
        {
            // Console.WriteLine($"Compaing {GetCurrentOptionChecksum():X} with {savedChecksum:X}");
            if (GetCurrentOptionChecksum() != savedChecksum)
                SaveOptions.Enabled = true;
            else
                SaveOptions.Enabled = false;
        }

        private void EnableTimerCheckBox_CheckedChanged(object sender, EventArgs e) { CompareChecksum(); }
        private void TimerDuration_ValueChanged(object sender, EventArgs e) { CompareChecksum(); }
        private void LogoutWhenDoneCheckBox_CheckedChanged(object sender, EventArgs e) { CompareChecksum(); }
        private void LogoutWhenDeadCheckBox_CheckedChanged(object sender, EventArgs e) { CompareChecksum(); }
        private void HearthstoneCheckBox_CheckedChanged(object sender, EventArgs e) { CompareChecksum(); }
        private void InventoryFullCheckbox_CheckedChanged(object sender, EventArgs e) { CompareChecksum(); }
        private void FishingPoleSelector_SelectedIndexChanged(object sender, EventArgs e) { CompareChecksum(); }
        private void NearybyPlayerCheckbox_CheckedChanged(object sender, EventArgs e) { CompareChecksum(); }
        private void WintergraspCheckbox_CheckedChanged(object sender, EventArgs e) { CompareChecksum(); }

        private void AutoEquipCheckbox_CheckedChanged(object sender, EventArgs e) 
        {
            CompareChecksum();

            // Toggle the fishing pole selector
            if(AutoEquipCheckbox.Checked)
            {
                FishingPoleSelector.Enabled = true;
                FishingPoleSelector.SelectedIndex = 0;
            }
            else
                FishingPoleSelector.Enabled = false;
        }

        /// <summary>
        /// Saves current option values to config file and sets current config to it.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void SaveOptions_Click(object sender, EventArgs e)
        {
            Config config = ReadOptionValues();
            configHandler.SaveConfig(config);
            savedChecksum = configHandler.GetChecksum();
            CompareChecksum();
            Log("Options saved.");
            SaveOptions.Text = "Saved \u2713";
            var revert = new Timer { Interval = 2000 };
            revert.Tick += (s, ev) => { SaveOptions.Text = "Save"; revert.Stop(); revert.Dispose(); };
            revert.Start();
        }

        private void PreventAfkCheckBox_CheckedChanged(object sender, EventArgs e)
        {
            CompareChecksum();
        }

        private void SoundAlertsCheckBox_CheckedChanged(object sender, EventArgs e)
        {
            CompareChecksum();
        }

        private void ShowLogCheckBox_CheckedChanged(object sender, EventArgs e)
        {
            CompareChecksum();
            ApplyShowLog();
        }

        /// <summary>Shows/hides the log box and shrinks the window with it.</summary>
        private void ApplyShowLog()
        {
            bool show = ShowLogCheckBox.Checked;
            LogBox.Visible = show;
            ClientSize = new System.Drawing.Size(ClientSize.Width, show ? 440 : 345);
        }

        /// <summary>
        /// Reads current option values and creates a config out of it
        /// </summary>
        /// <returns>Config with current option values</returns>
        internal Config ReadOptionValues()
        {
            return new Config
            {
                EnableTimer = EnableTimerCheckBox.Checked,
                TimerDuration = (int)TimerDuration.Value,
                LogoutWhenDone = LogoutWhenDoneCheckBox.Checked,
                LogoutWhenDead = LogoutWhenDeadCheckBox.Checked,
                HearthstoneWhenDone = HearthstoneCheckBox.Checked,
                StopIfInventoryFull = InventoryFullCheckbox.Checked,
                NearbyPlayer = NearybyPlayerCheckbox.Checked,
                AutoEquip = AutoEquipCheckbox.Checked,
                FishingPole = FishingPoleSelector.SelectedIndex,
                Wintergrasp = WintergraspCheckbox.Checked,
                PreventAfk = PreventAfkCheckBox.Checked,
                SoundAlerts = SoundAlertsCheckBox.Checked,
                ShowLog = ShowLogCheckBox.Checked,
                Language = languageSelector != null && languageSelector.SelectedIndex == 1 ? "pt" : "en"
            };
        }

        #endregion

        private ComboBox languageSelector;
        private bool portuguese;
        private int lastFishCaught;
        private ToolStripItem trayShowItem, trayStartItem, trayStopItem,
            trayUpdateItem, trayExitItem;

        private string T(string english, string portugues)
        {
            return portuguese ? portugues : english;
        }

        /// <summary>Switches the whole interface between English and Português.</summary>
        private void ApplyLanguage(bool pt)
        {
            portuguese = pt;
            StartButton.Text = T("Start fishing", "Começar a pescar");
            StopButton.Text = T("Stop", "Parar");
            label1.Text = T("Status:", "Status:");
            if (StatusLabel.Text == "Ready" || StatusLabel.Text == "Pronto")
                StatusLabel.Text = T("Ready", "Pronto");
            groupBox1.Text = T("Options", "Opções");
            WintergraspCheckbox.Text = T("Stop if Wintergrasp", "Parar se Wintergrasp");
            NearybyPlayerCheckbox.Text = T("Stop if player close for too long", "Parar se jogador perto por muito tempo");
            AutoEquipCheckbox.Text = T("Auto equip fishing pole:", "Equipar vara automaticamente:");
            InventoryFullCheckbox.Text = T("Stop when inventory full", "Parar com inventário cheio");
            SaveOptions.Text = T("Save", "Salvar");
            LogoutWhenDeadCheckBox.Text = T("Logout if dead", "Deslogar se morrer");
            HearthstoneCheckBox.Text = T("Hearthstone when done", "Pedra de regresso ao terminar");
            LogoutWhenDoneCheckBox.Text = T("Logout when done", "Deslogar ao terminar");
            label3.Text = T("Minutes", "Minutos");
            EnableTimerCheckBox.Text = T("Enable Timer", "Ativar temporizador");
            PreventAfkCheckBox.Text = T("Stop AFK", "Evitar AFK");
            SoundAlertsCheckBox.Text = T("Sound alerts", "Alertas sonoros");
            CurrentSessionBox.Text = T("Current Session", "Sessão atual");
            OpenLogButton.Text = T("Open Log", "Abrir log");
            ShowLogCheckBox.Text = T("Show log", "Mostrar log");
            ConfirmProcessButton.Text = T("Confirm", "Confirmar");
            RetryButton.Text = RetryButton.Visible ? T("Reconnect", "Reconectar") : T("Retry", "Tentar de novo");
            FishCaughtLabel.Text = T($"Fish Caught: {lastFishCaught}", $"Peixes: {lastFishCaught}");
            if (TimerLabel.Text.StartsWith("Time:") || TimerLabel.Text.StartsWith("Tempo:"))
                TimerLabel.Text = T("Time: 0m 0s", "Tempo: 0m 0s");
            if (FishPerHourLabel.Text.Contains(": 0"))
                FishPerHourLabel.Text = T("Fish/hour: 0", "Peixes/hora: 0");
            if (LastCatchLabel.Text.EndsWith("-"))
                LastCatchLabel.Text = T("Last catch: -", "Último peixe: -");
            if (StopsLabel.Text.EndsWith(": 0"))
                StopsLabel.Text = T("Stops: 0", "Paradas: 0");
            if (trayShowItem != null)
            {
                trayShowItem.Text = T("Show", "Mostrar");
                trayStartItem.Text = T("Start fishing", "Começar a pescar");
                trayStopItem.Text = T("Stop", "Parar");
                trayUpdateItem.Text = T("Check for updates", "Verificar atualizações");
                trayExitItem.Text = T("Exit", "Sair");
            }
        }

        private void label4_Click(object sender, EventArgs e)
        {

        }
    }
}
