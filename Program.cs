
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using NAudio.CoreAudioApi;
using System.Management;

namespace AppSpecificVACManager
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var main = new MainForm();
            Application.Run();
            // Note: we intentionally don't call Application.Run(main) so form runs with tray-only behavior.
        }
    }

    public class AppMapping
    {
        public string Name { get; set; }
        public string ExePath { get; set; }
        public string AssignedDeviceId { get; set; }
    }

    public class ConfigData
    {
        public List<AppMapping> Mappings { get; set; } = new List<AppMapping>();
        public bool StartMinimized { get; set; } = true;
    }

    public class MainForm : Form
    {
        private NotifyIcon tray;
        private ContextMenuStrip trayMenu;
        private Form visibleForm;
        private ConfigData config;
        private string configPath;
        private TextBox txtLog;
        private ListBox lstMappings;
        private Button btnAddExe, btnRemove, btnAssign, btnRefreshDevices;
        private ComboBox cmbDevices;
        private MMDeviceEnumerator devEnum;
        private List<MMDevice> outputDevices = new List<MMDevice>();
        private BindingList<AppMapping> mappingsBinding;
        private ManagementEventWatcher startWatch;
        private bool shuttingDown = false;

        public MainForm()
        {
            // Setup paths and config
            var appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppSpecificVACManager");
            Directory.CreateDirectory(appDir);
            configPath = Path.Combine(appDir, "config.json");
            LoadConfig();

            // Start visible form (main window)
            visibleForm = new Form()
            {
                Text = "App-Specific VAC Manager (Advanced)",
                Width = 900,
                Height = 600
            };

            lstMappings = new ListBox() { Left = 10, Top = 10, Width = 520, Height = 380 };
            mappingsBinding = new BindingList<AppMapping>(config.Mappings);
            lstMappings.DisplayMember = "Name";
            lstMappings.DataSource = mappingsBinding;

            btnAddExe = new Button() { Left = 540, Top = 10, Width = 320, Text = "Add .exe..." }; btnAddExe.Click += BtnAddExe_Click;
            btnRemove = new Button() { Left = 540, Top = 50, Width = 320, Text = "Remove Selected" }; btnRemove.Click += BtnRemove_Click;

            cmbDevices = new ComboBox() { Left = 540, Top = 120, Width = 320, DropDownStyle = ComboBoxStyle.DropDownList };
            btnRefreshDevices = new Button() { Left = 540, Top = 160, Width = 320, Text = "Refresh Devices" }; btnRefreshDevices.Click += BtnRefreshDevices_Click;
            btnAssign = new Button() { Left = 540, Top = 200, Width = 320, Text = "Assign Selected Device to App" }; btnAssign.Click += BtnAssign_Click;

            txtLog = new TextBox() { Left = 10, Top = 400, Width = 850, Height = 150, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };

            visibleForm.Controls.Add(lstMappings);
            visibleForm.Controls.Add(btnAddExe);
            visibleForm.Controls.Add(btnRemove);
            visibleForm.Controls.Add(cmbDevices);
            visibleForm.Controls.Add(btnRefreshDevices);
            visibleForm.Controls.Add(btnAssign);
            visibleForm.Controls.Add(txtLog);

            // Tray icon & menu
            tray = new NotifyIcon();
            tray.Icon = System.Drawing.SystemIcons.Application;
            tray.Text = "App-Specific VAC Manager";
            tray.Visible = true;

            trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("Open", null, (s,e)=> ShowWindow());
            trayMenu.Items.Add("Exit", null, (s,e)=> ExitApp());
            tray.ContextMenuStrip = trayMenu;
            tray.DoubleClick += (s,e) => ShowWindow();

            devEnum = new MMDeviceEnumerator();
            RefreshDeviceList();

            // Process start watcher
            try
            {
                WqlEventQuery startQuery = new WqlEventQuery("SELECT * FROM Win32_ProcessStartTrace");
                startWatch = new ManagementEventWatcher(startQuery);
                startWatch.EventArrived += StartWatch_EventArrived;
                startWatch.Start();
            }
            catch (Exception ex)
            {
                Log("Could not start process watcher: " + ex.Message + " (Try running as Administrator)");
            }

            // Apply mappings to running processes on startup
            Task.Run(() => { Thread.Sleep(1000); ApplyMappingsToRunningProcesses(); });

            if (config.StartMinimized)
            {
                Log("Starting minimized to tray.");
                // don't show window
            }
            else
            {
                visibleForm.Show();
            }

            // Ensure app doesn't exit; hook Application.Idle to keep message loop alive
            Application.ApplicationExit += (s,e)=> { shuttingDown = true; CleanUp(); };
        }

        private void LoadConfig()
        {
            if (File.Exists(configPath))
            {
                try
                {
                    var txt = File.ReadAllText(configPath);
                    config = JsonSerializer.Deserialize<ConfigData>(txt) ?? new ConfigData();
                }
                catch { config = new ConfigData(); }
            }
            else config = new ConfigData();
        }

        private void SaveConfig()
        {
            try
            {
                var txt = JsonSerializer.Serialize(config, new JsonSerializerOptions(){WriteIndented=true});
                File.WriteAllText(configPath, txt);
            }
            catch (Exception ex) { Log("Error saving config: " + ex.Message); }
        }

        private void ShowWindow()
        {
            if (visibleForm.InvokeRequired) visibleForm.Invoke(new Action(ShowWindow));
            else visibleForm.Show();
        }

        private void ExitApp()
        {
            shuttingDown = true;
            CleanUp();
            tray.Visible = false;
            Application.Exit();
        }

        private void CleanUp()
        {
            try { startWatch?.Stop(); startWatch?.Dispose(); } catch { }
            SaveConfig();
            Log("Shutting down.");
        }

        private void BtnAddExe_Click(object sender, EventArgs e)
        {
            OpenFileDialog ofd = new OpenFileDialog(); ofd.Filter = "Executables|*.exe|All files|*.*";
            if (ofd.ShowDialog() == DialogResult.OK)
            {
                var mapping = new AppMapping() { Name = Path.GetFileName(ofd.FileName), ExePath = ofd.FileName, AssignedDeviceId = null };
                mappingsBinding.Add(mapping);
                config.Mappings.Add(mapping);
                SaveConfig();
            }
        }

        private void BtnRemove_Click(object sender, EventArgs e)
        {
            var sel = lstMappings.SelectedItem as AppMapping;
            if (sel != null)
            {
                mappingsBinding.Remove(sel);
                config.Mappings.Remove(sel);
                SaveConfig();
            }
        }

        private void BtnRefreshDevices_Click(object sender, EventArgs e) => RefreshDeviceList();

        private void RefreshDeviceList()
        {
            if (cmbDevices.InvokeRequired) { cmbDevices.Invoke(new Action(RefreshDeviceList)); return; }
            cmbDevices.Items.Clear();
            outputDevices.Clear();
            try
            {
                var devices = devEnum.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                foreach (var d in devices)
                {
                    outputDevices.Add(d);
                    cmbDevices.Items.Add(d.FriendlyName);
                }
                if (cmbDevices.Items.Count > 0) cmbDevices.SelectedIndex = 0;
            }
            catch (Exception ex) { Log("Error enumerating devices: " + ex.Message); }
        }

        private void BtnAssign_Click(object sender, EventArgs e)
        {
            var sel = lstMappings.SelectedItem as AppMapping;
            if (sel == null) { MessageBox.Show("Select a mapping first."); return; }
            if (cmbDevices.SelectedIndex < 0) { MessageBox.Show("Select a target device."); return; }

            var device = outputDevices[cmbDevices.SelectedIndex];
            sel.AssignedDeviceId = device.ID;
            SaveConfig();
            Log($"Assigned device '{device.FriendlyName}' to {sel.Name}.");
            TryApplyMappingToRunningProcesses(sel);
        }

        private void TryApplyMappingToRunningProcesses(AppMapping mapping)
        {
            try
            {
                var procs = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(mapping.ExePath));
                foreach (var p in procs)
                {
                    Task.Delay(300).ContinueWith(_ => ApplyDeviceToProcess(p.Id, mapping.AssignedDeviceId));
                }
            }
            catch (Exception ex) { Log("Error applying mapping: " + ex.Message); }
        }

        private void ApplyMappingsToRunningProcesses()
        {
            foreach (var m in config.Mappings)
            {
                TryApplyMappingToRunningProcesses(m);
            }
        }

        private void StartWatch_EventArrived(object sender, EventArrivedEventArgs e)
        {
            try
            {
                var procName = e.NewEvent.Properties["ProcessName"].Value as string;
                var pid = Convert.ToInt32(e.NewEvent.Properties["ProcessID"].Value);
                foreach (var m in config.Mappings)
                {
                    if (String.Equals(Path.GetFileName(m.ExePath), procName, StringComparison.OrdinalIgnoreCase))
                    {
                        Task.Delay(600).ContinueWith(_ => ApplyDeviceToProcess(pid, m.AssignedDeviceId));
                    }
                }
            }
            catch (Exception ex) { Log("StartWatch error: " + ex.Message); }
        }

        private void ApplyDeviceToProcess(int processId, string targetDeviceId)
        {
            if (string.IsNullOrEmpty(targetDeviceId)) return;
            try
            {
                bool ok = PolicyConfigClient.SetProcessPreferredAudioEndpoint(processId, targetDeviceId);
                Log($"SetProcessPreferredAudioEndpoint -> pid={processId} device={targetDeviceId} result={ok}");
            }
            catch (Exception ex) { Log("ApplyDeviceToProcess error: " + ex.Message); }
        }

        private void Log(string s)
        {
            try
            {
                var line = $"[{DateTime.Now:HH:mm:ss}] {s}{Environment.NewLine}";
                if (txtLog.InvokeRequired) txtLog.Invoke(new Action(()=> txtLog.AppendText(line)));
                else txtLog.AppendText(line);
                // also write to file
                var appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppSpecificVACManager");
                File.AppendAllText(Path.Combine(appDir, "app.log"), line);
            }
            catch { }
        }
    }

    public static class PolicyConfigClient
    {
        [ComImport]
        [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfigVista
        {
            [PreserveSig]
            int SetProcessPreferredAudioEndpoint([In] Int32 processId, [MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        }

        [ComImport]
        [Guid("294935CE-F637-4E7C-A41B-AB255460B862")]
        class PolicyConfigVistaClient { }

        public static bool SetProcessPreferredAudioEndpoint(int pid, string deviceId)
        {
            try
            {
                var obj = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("294935CE-F637-4E7C-A41B-AB255460B862")));
                var policy = (IPolicyConfigVista)obj;
                int hr = policy.SetProcessPreferredAudioEndpoint(pid, deviceId);
                Marshal.ReleaseComObject(policy);
                return hr == 0;
            }
            catch (COMException cex)
            {
                Debug.WriteLine("COMException in SetProcessPreferredAudioEndpoint: " + cex.Message + " HR=" + cex.ErrorCode);
                return false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Exception in SetProcessPreferredAudioEndpoint: " + ex.Message);
                return false;
            }
        }
    }
}
