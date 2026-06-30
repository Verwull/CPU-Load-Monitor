#include "pch.h" // Обов'язково залиште це, якщо VS створила проєкт з precompiled headers
#include "MonitoringCore.h"
#include <tlhelp32.h> // Для роботи зі знімками процесів
#include <psapi.h> // ДЛЯ GetProcessMemoryInfo
#include <cstdlib>
#include <map>

// Глобальна мапа для збереження часу з попереднього виклику функції
// Формат: PID -> {Час роботи процесу, Загальний час системи}
std::map<unsigned long, std::pair<ULONGLONG, ULONGLONG>> prevProcTimes;

// Допоміжна функція для отримання загального часу системи
ULONGLONG GetSysTimeTotal() {
    FILETIME idle, kernel, user;
    GetSystemTimes(&idle, &kernel, &user);
    ULARGE_INTEGER k, u;
    k.LowPart = kernel.dwLowDateTime; k.HighPart = kernel.dwHighDateTime;
    u.LowPart = user.dwLowDateTime; u.HighPart = user.dwHighDateTime;
    return k.QuadPart + u.QuadPart;
}
// Змінні для збереження попереднього стану процесора (потрібні для обчислення навантаження)
ULARGE_INTEGER lastIdleTime;
ULARGE_INTEGER lastKernelTime;
ULARGE_INTEGER lastUserTime;

void InitializeMonitor() {
    FILETIME fIdle, fKernel, fUser;
    GetSystemTimes(&fIdle, &fKernel, &fUser);

    lastIdleTime.LowPart = fIdle.dwLowDateTime;
    lastIdleTime.HighPart = fIdle.dwHighDateTime;

    lastKernelTime.LowPart = fKernel.dwLowDateTime;
    lastKernelTime.HighPart = fKernel.dwHighDateTime;

    lastUserTime.LowPart = fUser.dwLowDateTime;
    lastUserTime.HighPart = fUser.dwHighDateTime;
}

double GetTotalCpuUsage() {
    FILETIME fIdle, fKernel, fUser;
    // Отримуємо час простою, час роботи ядра та час роботи користувача
    if (!GetSystemTimes(&fIdle, &fKernel, &fUser)) return -1.0;

    ULARGE_INTEGER idleTime, kernelTime, userTime;
    idleTime.LowPart = fIdle.dwLowDateTime;
    idleTime.HighPart = fIdle.dwHighDateTime;

    kernelTime.LowPart = fKernel.dwLowDateTime;
    kernelTime.HighPart = fKernel.dwHighDateTime;

    userTime.LowPart = fUser.dwLowDateTime;
    userTime.HighPart = fUser.dwHighDateTime;

    // Обчислюємо різницю між поточним і попереднім вимірюванням
    ULONGLONG idleDiff = idleTime.QuadPart - lastIdleTime.QuadPart;
    ULONGLONG kernelDiff = kernelTime.QuadPart - lastKernelTime.QuadPart;
    ULONGLONG userDiff = userTime.QuadPart - lastUserTime.QuadPart;

    // Загальний час системи
    ULONGLONG sysDiff = kernelDiff + userDiff;

    // Зберігаємо поточні значення для наступного виклику
    lastIdleTime = idleTime;
    lastKernelTime = kernelTime;
    lastUserTime = userTime;

    if (sysDiff == 0) return 0.0;

    // Формула: ((Загальний час - Час простою) / Загальний час) * 100
    return (double)(sysDiff - idleDiff) * 100.0 / (double)sysDiff;
}

unsigned long long GetTotalRam() {
    MEMORYSTATUSEX memInfo;
    memInfo.dwLength = sizeof(MEMORYSTATUSEX);
    GlobalMemoryStatusEx(&memInfo);

    // Ділимо на 1024 * 1024, щоб перевести байти в мегабайти
    return memInfo.ullTotalPhys / (1024 * 1024);
}

unsigned long long GetUsedRam() {
    MEMORYSTATUSEX memInfo;
    memInfo.dwLength = sizeof(MEMORYSTATUSEX);
    GlobalMemoryStatusEx(&memInfo);

    unsigned long long physMemUsed = memInfo.ullTotalPhys - memInfo.ullAvailPhys;
    return physMemUsed / (1024 * 1024);
}

int GetProcessCount() {
    int count = 0;
    // Робимо "знімок" (snapshot) усіх процесів у системі
    HANDLE hProcessSnap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (hProcessSnap == INVALID_HANDLE_VALUE) return 0;

    PROCESSENTRY32 pe32;
    pe32.dwSize = sizeof(PROCESSENTRY32);

    // Проходимося по списку і рахуємо
    if (Process32First(hProcessSnap, &pe32)) {
        do {
            count++;
        } while (Process32Next(hProcessSnap, &pe32));
    }

    CloseHandle(hProcessSnap);
    return count;
}


int GetProcessesList(ProcessInfo* outArray, int maxArraySize) {
    HANDLE hProcessSnap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (hProcessSnap == INVALID_HANDLE_VALUE) return 0;

    PROCESSENTRY32 pe32;
    pe32.dwSize = sizeof(PROCESSENTRY32);
    int count = 0;

    // 1. Отримуємо загальний час системи для всього знімку
    ULONGLONG currentSysTime = GetSysTimeTotal();

    // 2. Створюємо нову мапу для поточного кроку
    std::map<unsigned long, std::pair<ULONGLONG, ULONGLONG>> currentProcTimes;

    if (Process32First(hProcessSnap, &pe32)) {
        do {
            if (count >= maxArraySize) break;

            outArray[count].processId = pe32.th32ProcessID;
            wcscpy_s(outArray[count].processName, pe32.szExeFile);
            outArray[count].ramUsageMB = 0;
            outArray[count].threadCount = pe32.cntThreads;
            outArray[count].priorityClass = 0;
            outArray[count].cpuUsage = 0.0; // За замовчуванням 0%

            HANDLE hProcess = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, FALSE, pe32.th32ProcessID);
            if (hProcess) {
                PROCESS_MEMORY_COUNTERS pmc;
                if (GetProcessMemoryInfo(hProcess, &pmc, sizeof(pmc))) {
                    outArray[count].ramUsageMB = pmc.WorkingSetSize / (1024 * 1024);
                }
                outArray[count].priorityClass = GetPriorityClass(hProcess);

                // 3. АЛГОРИТМ CPU: Зчитуємо час процесора для цього процесу
                FILETIME cTime, eTime, kTime, uTime;
                if (GetProcessTimes(hProcess, &cTime, &eTime, &kTime, &uTime)) {
                    ULARGE_INTEGER k, u;
                    k.LowPart = kTime.dwLowDateTime; k.HighPart = kTime.dwHighDateTime;
                    u.LowPart = uTime.dwLowDateTime; u.HighPart = uTime.dwHighDateTime;
                    ULONGLONG currentProcTime = k.QuadPart + u.QuadPart;

                    // Зберігаємо поточний стан у нову мапу
                    currentProcTimes[pe32.th32ProcessID] = { currentProcTime, currentSysTime };

                    // 4. Обчислюємо дельту, якщо процес існував минулої секунди
                    if (prevProcTimes.count(pe32.th32ProcessID)) {
                        ULONGLONG prevProcTime = prevProcTimes[pe32.th32ProcessID].first;
                        ULONGLONG prevSysTime = prevProcTimes[pe32.th32ProcessID].second;

                        ULONGLONG procDiff = currentProcTime - prevProcTime;
                        ULONGLONG sysDiff = currentSysTime - prevSysTime;

                        if (sysDiff > 0) {
                            outArray[count].cpuUsage = ((double)procDiff / (double)sysDiff) * 100.0;
                        }
                    }
                }
                CloseHandle(hProcess);
            }
            count++;
        } while (Process32Next(hProcessSnap, &pe32));
    }
    CloseHandle(hProcessSnap);

    // 5. Оновлюємо глобальну мапу для наступного виклику функції (старі/мертві процеси зітруться)
    prevProcTimes = currentProcTimes;

    return count;
}

bool TerminateProcessById(unsigned long processId) {
    // Відкриваємо процес із правом на його завершення
    HANDLE hProcess = OpenProcess(PROCESS_TERMINATE, FALSE, processId);
    if (hProcess == NULL) return false; // Якщо бракує прав доступу

    
    bool result = TerminateProcess(hProcess, 0);
    CloseHandle(hProcess);
    return result;
}