// the dll that lets arma talk to the larpSync app over tcp
// everything is one sqf array per line, and the app has to log in before anything else
// commands are start, poll, send, status and stop
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <bcrypt.h>
#include <atomic>
#include <cstdio>
#include <cstring>
#include <deque>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

namespace {

const size_t kMaxQueued = 5000; // drop the oldest lines after this many

std::mutex g_inMx, g_outMx;
std::deque<std::string> g_in; // from the apps
std::deque<std::string> g_out; // from arma
std::atomic<bool> g_running{false};
std::atomic<int> g_apps{0}; // how many apps are logged in
std::thread g_thread;
const size_t kMaxClients = 16;
const size_t kMaxBehind = 4u << 20; // 4 mb behind? its stuck, kick it

void pushIn(std::string&& s) {
    std::lock_guard<std::mutex> l(g_inMx);
    if (g_in.size() >= kMaxQueued) g_in.pop_front();
    g_in.push_back(std::move(s));
}

std::string hex(const unsigned char* b, size_t n) {
    const char* d = "0123456789abcdef";
    std::string s;
    for (size_t i = 0; i < n; ++i) { s += d[b[i] >> 4]; s += d[b[i] & 15]; }
    return s;
}

std::string makeSalt() {
    unsigned char b[16];
    if (BCryptGenRandom(nullptr, b, sizeof(b), BCRYPT_USE_SYSTEM_PREFERRED_RNG) != 0) return "";
    return hex(b, sizeof(b));
}

// hmac sha256, so the key itself never gets sent
std::string hmac(const std::string& key, const std::string& text) {
    BCRYPT_ALG_HANDLE alg = nullptr;
    BCRYPT_HASH_HANDLE h = nullptr;
    unsigned char out[32];
    bool ok = BCryptOpenAlgorithmProvider(&alg, BCRYPT_SHA256_ALGORITHM, nullptr, BCRYPT_ALG_HANDLE_HMAC_FLAG) == 0 &&
              BCryptCreateHash(alg, &h, nullptr, 0, (PUCHAR)key.data(), (ULONG)key.size(), 0) == 0 &&
              BCryptHashData(h, (PUCHAR)text.data(), (ULONG)text.size(), 0) == 0 &&
              BCryptFinishHash(h, out, sizeof(out), 0) == 0;
    if (h) BCryptDestroyHash(h);
    if (alg) BCryptCloseAlgorithmProvider(alg, 0);
    return ok ? hex(out, sizeof(out)) : "";
}

struct Client {
    SOCKET s;
    int id;
    bool authed;
    ULONGLONG since;
    std::string want; // the login line we expect
    std::string buf;
    std::string out; // waiting to be sent
};

// sends what it can without waiting, false if the app is gone or stuck
bool flush(Client& c) {
    while (!c.out.empty()) {
        int n = ::send(c.s, c.out.data(), (int)c.out.size(), 0);
        if (n == SOCKET_ERROR) {
            if (WSAGetLastError() != WSAEWOULDBLOCK) return false;
            break;
        }
        c.out.erase(0, (size_t)n);
    }
    return c.out.size() <= kMaxBehind;
}

SOCKET openPort(int port, const std::string& bind) {
    WSADATA wsa;
    if (WSAStartup(MAKEWORD(2, 2), &wsa) != 0) return INVALID_SOCKET;
    SOCKET ls = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    sockaddr_in addr{};
    addr.sin_family = AF_INET;
    addr.sin_port = htons((u_short)port);
    if (inet_pton(AF_INET, bind.c_str(), &addr.sin_addr) != 1) addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    if (::bind(ls, (sockaddr*)&addr, sizeof(addr)) == SOCKET_ERROR || listen(ls, 8) == SOCKET_ERROR) {
        closesocket(ls); WSACleanup();
        return INVALID_SOCKET;
    }
    return ls;
}

void netLoop(SOCKET ls, std::string key) {
    std::vector<Client> clients;
    int nextId = 1;
    char tmp[65536];

    auto drop = [&](size_t i) {
        if (clients[i].authed) { pushIn(std::to_string(clients[i].id) + "|[\"bye\"]"); --g_apps; }
        closesocket(clients[i].s);
        clients.erase(clients.begin() + (long)i);
    };

    while (g_running) {
        fd_set rd, wr; FD_ZERO(&rd); FD_ZERO(&wr); FD_SET(ls, &rd);
        for (auto& c : clients) { FD_SET(c.s, &rd); if (!c.out.empty()) FD_SET(c.s, &wr); }
        timeval tv{0, 20000}; // 20 ms
        int r = select(0, &rd, &wr, nullptr, &tv);
        if (r > 0 && FD_ISSET(ls, &rd)) {
            SOCKET n = accept(ls, nullptr, nullptr);
            if (n != INVALID_SOCKET) {
                std::string salt = makeSalt();
                if (clients.size() >= kMaxClients || salt.empty()) closesocket(n);
                else {
                    u_long nb = 1; ioctlsocket(n, FIONBIO, &nb);
                    BOOL nd = TRUE; setsockopt(n, IPPROTO_TCP, TCP_NODELAY, (const char*)&nd, sizeof(nd));
                    std::string want = "[\"auth\",\"" + hmac(key, salt) + "\"";
                    clients.push_back(Client{n, nextId++, false, GetTickCount64(), want, {}, "[\"salt\",\"" + salt + "\"]\n"});
                }
            }
        }
        for (size_t i = 0; i < clients.size();) {
            Client& c = clients[i];
            bool dead = false;
            if (r > 0 && FD_ISSET(c.s, &rd)) {
                int n = recv(c.s, tmp, sizeof(tmp), 0);
                if (n == 0 || (n < 0 && WSAGetLastError() != WSAEWOULDBLOCK)) dead = true;
                else if (n > 0) {
                    c.buf.append(tmp, (size_t)n);
                    if (c.buf.size() > (1u << 20)) dead = true; // over 1 MB? thats not one of ours
                    size_t p;
                    while (!dead && (p = c.buf.find('\n')) != std::string::npos) {
                        std::string line = c.buf.substr(0, p);
                        c.buf.erase(0, p + 1);
                        if (!line.empty() && line.back() == '\r') line.pop_back();
                        if (line.empty()) continue;
                        if (!c.authed) {
                            bool ok = line.compare(0, c.want.size(), c.want) == 0 &&
                                      line.size() > c.want.size() &&
                                      (line[c.want.size()] == ',' || line[c.want.size()] == ']');
                            if (!ok) { c.out += "[\"auth\",\"bad\"]\n"; flush(c); dead = true; break; }
                            c.authed = true; ++g_apps;
                            c.out += "[\"auth\",\"ok\"," + std::to_string(c.id) + "]\n";
                            pushIn(std::to_string(c.id) + "|[\"join\"]");
                        } else {
                            pushIn(std::to_string(c.id) + "|" + line);
                        }
                    }
                }
            }
            if (!dead && !c.authed && GetTickCount64() - c.since > 5000) dead = true; // took too long to log in
            if (dead) drop(i); else ++i;
        }
        std::deque<std::string> out; // send arma's lines to every app
        { std::lock_guard<std::mutex> l(g_outMx); out.swap(g_out); }
        if (!out.empty()) {
            std::string data;
            for (auto& s : out) { data += s; data += '\n'; }
            for (auto& c : clients) if (c.authed) c.out += data;
        }
        for (size_t i = 0; i < clients.size();) {
            if (!flush(clients[i])) drop(i); else ++i;
        }
    }
    for (auto& c : clients) closesocket(c.s);
    clients.clear();
    g_apps = 0;
    closesocket(ls);
    WSACleanup();
}

void stopNet() {
    g_running = false;
    if (g_thread.joinable()) g_thread.join();
}

void put(char* output, unsigned int outputSize, const std::string& s) {
    if (outputSize == 0) return;
    size_t n = s.size() < outputSize - 1 ? s.size() : outputSize - 1;
    memcpy(output, s.data(), n);
    output[n] = 0;
}

std::string unquote(const char* a) { // arma puts quotes round strings, take them off
    std::string s(a ? a : "");
    if (s.size() >= 2 && s.front() == '"' && s.back() == '"') {
        std::string o;
        for (size_t i = 1; i + 1 < s.size(); ++i) {
            o += s[i];
            if (s[i] == '"' && i + 2 < s.size() && s[i + 1] == '"') ++i;
        }
        return o;
    }
    return s;
}

}  // namespace

extern "C" {

__declspec(dllexport) void __stdcall RVExtensionVersion(char* output, unsigned int outputSize) {
    put(output, outputSize, "larpSync 0.2.0");
}

__declspec(dllexport) void __stdcall RVExtension(char* output, unsigned int outputSize, const char*) {
    put(output, outputSize, "use callExtension with arguments");
}

__declspec(dllexport) int __stdcall RVExtensionArgs(char* output, unsigned int outputSize, const char* function,
                                                    const char** argv, unsigned int argc) {
    std::string f(function ? function : "");
    if (f == "poll") {
        std::lock_guard<std::mutex> l(g_inMx);
        if (g_in.empty()) { put(output, outputSize, ""); return 0; }
        if (g_in.front().size() >= outputSize) { // too long for arma, so skip it
            g_in.pop_front();
            put(output, outputSize, "[\"err\",\"line too long\"]");
            return (int)g_in.size();
        }
        put(output, outputSize, g_in.front());
        g_in.pop_front();
        return (int)g_in.size();
    }
    if (f == "send") {
        if (argc < 1) { put(output, outputSize, "no data"); return -1; }
        std::string line = argv[0] ? argv[0] : "";
        if (!line.empty() && line.front() == '"') line = unquote(argv[0]);
        for (auto& c : line) if (c == '\n' || c == '\r') c = ' ';
        std::lock_guard<std::mutex> l(g_outMx);
        if (g_out.size() >= kMaxQueued) g_out.pop_front();
        g_out.push_back(std::move(line));
        put(output, outputSize, "ok");
        return 0;
    }
    if (f == "start") {
        if (g_running) { put(output, outputSize, "already running"); return 1; }
        int port = argc >= 1 ? atoi(unquote(argv[0]).c_str()) : 50150;
        if (port <= 0 || port > 65535) port = 50150;
        std::string bind = argc >= 2 ? unquote(argv[1]) : "127.0.0.1";
        std::string key = argc >= 3 ? unquote(argv[2]) : "";
        if (key.empty()) { put(output, outputSize, "error: no key set"); return -1; }
        SOCKET ls = openPort(port, bind);
        if (ls == INVALID_SOCKET) { put(output, outputSize, "error: couldnt open port " + std::to_string(port)); return -1; }
        g_running = true;
        g_thread = std::thread(netLoop, ls, key);
        put(output, outputSize, "listening on " + bind + ":" + std::to_string(port));
        return 0;
    }
    if (f == "status") {
        size_t ni, no;
        { std::lock_guard<std::mutex> l(g_inMx); ni = g_in.size(); }
        { std::lock_guard<std::mutex> l(g_outMx); no = g_out.size(); }
        const char* st = !g_running ? "stopped" : "listening";
        put(output, outputSize, std::string("[\"") + st + "\"," + std::to_string(g_apps.load()) + "," +
                                std::to_string(ni) + "," + std::to_string(no) + "]");
        return 0;
    }
    if (f == "stop") {
        stopNet();
        { std::lock_guard<std::mutex> l(g_inMx); g_in.clear(); }
        { std::lock_guard<std::mutex> l(g_outMx); g_out.clear(); }
        put(output, outputSize, "stopped");
        return 0;
    }
    put(output, outputSize, "unknown command");
    return -1;
}

}  // extern "C"

BOOL WINAPI DllMain(HINSTANCE, DWORD reason, LPVOID reserved) {
    if (reason == DLL_PROCESS_DETACH && reserved == nullptr) { // only if the dll is unloaded, not when the game closes
        g_running = false;
        if (g_thread.joinable()) g_thread.detach();
    }
    return TRUE;
}
