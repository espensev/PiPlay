// Stands in for the browser's exe: starts the real one with the same arguments on the desktop named by the probe.
#define UNICODE
#include <windows.h>
#include <wchar.h>
#include <stdlib.h>
static wchar_t base[1024];
static void at(wchar_t *out, const wchar_t *name) { wcscpy(out, base); wcscat(out, name); }
static void note(const wchar_t *s) {
  wchar_t f[1100]; at(f, L"shim.txt");
  HANDLE h = CreateFileW(f, FILE_APPEND_DATA, 3, 0, OPEN_ALWAYS, 0, 0); if (h == INVALID_HANDLE_VALUE) return;
  int n = WideCharToMultiByte(CP_UTF8, 0, s, -1, 0, 0, 0, 0); char *b = malloc(n + 2); WideCharToMultiByte(CP_UTF8, 0, s, -1, b, n, 0, 0); b[n - 1] = '\n'; DWORD w; WriteFile(h, b, n, &w, 0); CloseHandle(h);
}
static void get(const wchar_t *name, wchar_t *out, int max) {
  wchar_t f[1100]; at(f, name); out[0] = 0; char b[1024]; DWORD n = 0;
  HANDLE h = CreateFileW(f, GENERIC_READ, 3, 0, OPEN_EXISTING, 0, 0); if (h == INVALID_HANDLE_VALUE) return;
  ReadFile(h, b, sizeof b - 1, &n, 0); CloseHandle(h); while (n && (b[n - 1] == '\r' || b[n - 1] == '\n' || b[n - 1] == ' ')) n--; b[n] = 0; MultiByteToWideChar(CP_UTF8, 0, b, -1, out, max);
}
int WINAPI wWinMain(HINSTANCE a, HINSTANCE b, PWSTR c, int d) {
  wchar_t real[1100], desk[256], full[300]; wchar_t *line = GetCommandLineW();
  GetModuleFileNameW(0, base, 1000); *wcsrchr(base, L'\\') = 0; *(wcsrchr(base, L'\\') + 1) = 0; note(line);
  get(L"runtime.txt", real, 900); wcscat(real, L"\\msedgewebview2.exe"); get(L"desktop.txt", desk, 256); wcscpy(full, L"WinSta0\\"); wcscat(full, desk);
  wchar_t *rest = line; if (*rest == L'"') { rest = wcschr(rest + 1, L'"'); rest = rest ? rest + 1 : L""; } else { rest = wcschr(rest, L' '); if (!rest) rest = L""; }
  size_t n = wcslen(real) + wcslen(rest) + 8; wchar_t *cmd = malloc(n * sizeof(wchar_t)); wcscpy(cmd, L"\""); wcscat(cmd, real); wcscat(cmd, L"\""); wcscat(cmd, rest);
  SetEnvironmentVariableW(L"WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", 0);
  STARTUPINFOW si = { sizeof si }; si.lpDesktop = full; PROCESS_INFORMATION pi;
  if (!CreateProcessW(real, cmd, 0, 0, TRUE, 0, 0, 0, &si, &pi)) { wchar_t e[64]; swprintf(e, 64, L"start failed %lu", GetLastError()); note(e); return 3; }
  WaitForSingleObject(pi.hProcess, INFINITE); DWORD code; GetExitCodeProcess(pi.hProcess, &code); wchar_t e[64]; swprintf(e, 64, L"browser ended %lx", code); note(e); return (int)code;
}
