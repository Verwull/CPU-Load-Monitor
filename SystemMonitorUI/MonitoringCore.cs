using System;
using System.Runtime.InteropServices;

namespace SystemMonitorUI
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct ProcessInfo
    {
        // Приховані поля з C++
        public uint _processId;
        public ulong _ramUsageMB;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string _processName;

        public uint _threadCount;
        public uint _priorityClass;

        public double _cpuUsage; 

        // Властивості для WPF
        public uint ProcessId => _processId;
        public ulong RamUsageMB => _ramUsageMB;
        public string ProcessName => _processName;
        public uint ThreadCount => _threadCount;

        public string CpuUsageDisplay => $"{_cpuUsage:F1} %";

        public string Priority
        {
            get
            {
                return _priorityClass switch
                {
                    0x00000100 => "Реального часу",
                    0x00000080 => "Високий",
                    0x00008000 => "Вище середнього",
                    0x00000020 => "Нормальний",
                    0x00004000 => "Нижче середнього",
                    0x00000040 => "Низький",
                    _ => "Невідомо"
                };
            }
        }

        public string Status => _ramUsageMB > 500 || _cpuUsage > 80.0 ? "⚠️ Перевантаження" : "Нормально";
    }

    public static class MonitoringCore
    {
        private const string DllName = "MonitoringCore.dll";

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void InitializeMonitor();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern double GetTotalCpuUsage();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong GetTotalRam();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern ulong GetUsedRam();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int GetProcessCount();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int GetProcessesList([Out] ProcessInfo[] outArray, int maxArraySize);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern bool TerminateProcessById(uint processId);
    }
}