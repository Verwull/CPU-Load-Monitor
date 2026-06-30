#pragma once
#include <windows.h>


extern "C" {
    // ≤н≥ц≥ал≥зац≥€ зм≥нних (необх≥дно викликати один раз при старт≥)
    __declspec(dllexport) void InitializeMonitor();

    // ќтриманн€ загального навантаженн€ на процесор (у в≥дсотках 0-100)
    __declspec(dllexport) double GetTotalCpuUsage();

    // ќтриманн€ загального обс€гу RAM (у мегабайтах)
    __declspec(dllexport) unsigned long long GetTotalRam();

    // ќтриманн€ використаного обс€гу RAM (у мегабайтах)
    __declspec(dllexport) unsigned long long GetUsedRam();

    // ќтриманн€ к≥лькост≥ активних процес≥в у систем≥
    __declspec(dllexport) int GetProcessCount();
}


struct ProcessInfo {
    unsigned long processId;
    unsigned long long ramUsageMB;
    wchar_t processName[256];
    unsigned long threadCount;
    unsigned long priorityClass;
    double cpuUsage;
};

extern "C" {
    __declspec(dllexport) void InitializeMonitor();
    __declspec(dllexport) double GetTotalCpuUsage();
    __declspec(dllexport) unsigned long long GetTotalRam();
    __declspec(dllexport) unsigned long long GetUsedRam();
    __declspec(dllexport) int GetProcessCount();

    // ќтриманн€ детального списку процес≥в
    __declspec(dllexport) int GetProcessesList(ProcessInfo* outArray, int maxArraySize);
    __declspec(dllexport) bool TerminateProcessById(unsigned long processId);
}