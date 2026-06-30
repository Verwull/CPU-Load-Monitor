using System;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
// Використовуємо псевдонім для WinForms, щоб не було конфліктів з WPF
using Forms = System.Windows.Forms;
using System.Collections.Generic;
using MessageBox = System.Windows.MessageBox;
using Application = System.Windows.Application;

namespace SystemMonitorUI
{
    public partial class MainWindow : Window
    {
        private DispatcherTimer _timer;
        private ulong _totalRam;

        private Forms.NotifyIcon _notifyIcon;
        private HashSet<uint> _warnedProcesses = new HashSet<uint>(); // Щоб не спамити сповіщеннями щосекунди

        public MainWindow()
        {
            InitializeComponent();

            // Ініціалізація іконки в треї
            _notifyIcon = new Forms.NotifyIcon();
            _notifyIcon.Icon = System.Drawing.SystemIcons.Shield; // Стандартна системна іконка
            _notifyIcon.Visible = true;
            _notifyIcon.Text = "Системний Монітор (Працює у фоні)";
            _notifyIcon.DoubleClick += NotifyIcon_DoubleClick;

            // Контекстне меню для іконки в треї (правий клік)
            var contextMenu = new Forms.ContextMenuStrip();
            contextMenu.Items.Add("Розгорнути", null, (s, e) => RestoreWindow());
            contextMenu.Items.Add("Вийти", null, (s, e) => ExitApplication());
            _notifyIcon.ContextMenuStrip = contextMenu;

            // Ініціалізуємо змінні у C++ бібліотеці
            MonitoringCore.InitializeMonitor();
            _totalRam = MonitoringCore.GetTotalRam();

            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += Timer_Tick;
            _timer.Start();
        }

        // --- ЛОГІКА ТРЕЯ ТА ЗГОРТАННЯ ---

        // Згортання в трей замість панелі завдань
        protected override void OnStateChanged(EventArgs e)
        {
            if (WindowState == WindowState.Minimized)
            {
                this.Hide(); // Ховаємо вікно з панелі завдань
                _notifyIcon.ShowBalloonTip(2000, "Системний монітор", "Програма працює у фоновому режимі.", Forms.ToolTipIcon.Info);
            }
            base.OnStateChanged(e);
        }

        private void NotifyIcon_DoubleClick(object? sender, EventArgs e)
        {
            RestoreWindow();
        }

        private void RestoreWindow()
        {
            this.Show();
            this.WindowState = WindowState.Normal;
            this.Activate();
        }

        private void ExitApplication()
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            Application.Current.Shutdown();
        }

        // Щоб програма ховалася в трей навіть при натисканні на хрестик (опціонально, але зручно)
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = true;
            this.WindowState = WindowState.Minimized;
        }

        // --- ТАЙМЕР ТА СПОВІЩЕННЯ ---

        private void Timer_Tick(object? sender, EventArgs e)
        {
            try
            {
                double cpuUsage = MonitoringCore.GetTotalCpuUsage();
                ulong usedRam = MonitoringCore.GetUsedRam();
                int processCount = MonitoringCore.GetProcessCount();

                txtCpu.Text = $"{cpuUsage:F1} %";
                pbCpu.Value = cpuUsage;
                txtRam.Text = $"{usedRam} MB / {_totalRam} MB";
                pbRam.Maximum = _totalRam;
                pbRam.Value = usedRam;
                txtProcesses.Text = processCount.ToString();

                int maxProcesses = 1024;
                ProcessInfo[] processes = new ProcessInfo[maxProcesses];
                int actualCount = MonitoringCore.GetProcessesList(processes, maxProcesses);

                string searchText = txtSearch.Text.ToLower();

                var activeProcesses = processes.Take(actualCount)
                    .Where(p => p.ProcessId != 0 && (string.IsNullOrEmpty(searchText) || p.ProcessName.ToLower().Contains(searchText)))
                    .OrderByDescending(p => p.RamUsageMB)
                    .ToList();

                dgProcesses.ItemsSource = activeProcesses;

                // Перевірка на проблемні процеси для виклику системного сповіщення
                CheckForAnomalies(activeProcesses);
            }
            catch (Exception ex)
            {
                _timer.Stop();
                MessageBox.Show($"Помилка зв'язку з ядром: {ex.Message}", "Помилка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CheckForAnomalies(List<ProcessInfo> activeProcesses)
        {
            foreach (var p in activeProcesses)
            {
                if (p.Status == "⚠️ Перевантаження")
                {
                    // Якщо ми ще не надсилали сповіщення про цей конкретний процес
                    if (!_warnedProcesses.Contains(p.ProcessId))
                    {
                        _notifyIcon.ShowBalloonTip(3000,
                            "Увага: Перевантаження ресурсів!",
                            $"Процес {p.ProcessName} (PID: {p.ProcessId}) споживає занадто багато ресурсів.\nRAM: {p.RamUsageMB} MB | CPU: {p.CpuUsageDisplay}",
                            Forms.ToolTipIcon.Warning);

                        _warnedProcesses.Add(p.ProcessId); // Записуємо, щоб не спамити
                    }
                }
                else
                {
                    // Якщо процес повернувся в норму, прибираємо його зі списку "попереджених"
                    if (_warnedProcesses.Contains(p.ProcessId))
                    {
                        _warnedProcesses.Remove(p.ProcessId);
                    }
                }
            }
        }

        // --- ІНШІ ФУНКЦІЇ ЗБЕРІГАЮТЬСЯ ---
        private void MenuKillProcess_Click(object sender, RoutedEventArgs e)
        {
            if (dgProcesses.SelectedItem is ProcessInfo selectedProcess)
            {
                var result = MessageBox.Show($"Ви дійсно хочете примусово завершити процес {selectedProcess.ProcessName}?",
                    "Підтвердження", MessageBoxButton.YesNo, MessageBoxImage.Warning);

                if (result == MessageBoxResult.Yes)
                {
                    bool success = MonitoringCore.TerminateProcessById(selectedProcess.ProcessId);
                    if (!success)
                    {
                        MessageBox.Show("Не вдалося завершити процес.", "Помилка", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        private void BtnSaveLog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var currentProcesses = dgProcesses.ItemsSource as List<ProcessInfo>;
                if (currentProcesses == null) return;

                // Ініціалізуємо системний діалог збереження файлу
                Microsoft.Win32.SaveFileDialog saveFileDialog = new Microsoft.Win32.SaveFileDialog();
                saveFileDialog.Filter = "Текстові файли (*.txt)|*.txt|Усі файли (*.*)|*.*";
                saveFileDialog.FileName = $"SystemReport_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.txt";
                saveFileDialog.Title = "Виберіть місце для збереження звіту моніторингу";

                // Якщо користувач обрав шлях і натиснув "Зберегти"
                if (saveFileDialog.ShowDialog() == true)
                {
                    string filePath = saveFileDialog.FileName;

                    using (System.IO.StreamWriter writer = new System.IO.StreamWriter(filePath))
                    {
                        writer.WriteLine($"=== ЗВІТ СИСТЕМНОГО МОНІТОРУ ===");
                        writer.WriteLine($"Дата та час створення: {DateTime.Now}");
                        writer.WriteLine($"Загальне навантаження CPU: {txtCpu.Text}");
                        writer.WriteLine($"Використання RAM системи: {txtRam.Text}");
                        writer.WriteLine("==========================================================================================");
                        writer.WriteLine($"{"PID",-7} | {"Процес",-30} | {"CPU (%)",-8} | {"Потоки",-7} | {"Пріоритет",-15} | {"Пам'ять (МБ)",-12}");
                        writer.WriteLine("==========================================================================================");

                        foreach (var p in currentProcesses)
                        {
                            writer.WriteLine($"{p.ProcessId,-7} | {p.ProcessName,-30} | {p.CpuUsageDisplay,-8} | {p.ThreadCount,-7} | {p.Priority,-15} | {p.RamUsageMB,-12}");
                        }
                    }

                    MessageBox.Show($"Звіт успішно збережено за шляхом:\n{filePath}", "Успіх", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Помилка при збереженні файлу: {ex.Message}", "Помилка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private void BtnAbout_Click(object sender, RoutedEventArgs e)
        {
            AboutWindow aboutWin = new AboutWindow();
            aboutWin.Owner = this; // Встановлюємо головне вікно власником
            aboutWin.ShowDialog(); // Відкриваємо модально
        }
    }
}